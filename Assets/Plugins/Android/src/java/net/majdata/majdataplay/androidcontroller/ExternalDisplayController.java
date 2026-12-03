package net.majdata.majdataplay.androidcontroller;

import android.app.Activity;
import android.app.Presentation;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.SurfaceTexture;
import android.hardware.display.DisplayManager;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.SystemClock;
import android.util.Log;
import android.graphics.Insets;
import android.text.TextUtils;
import android.view.Display;
import android.view.DisplayCutout;
import android.view.Gravity;
import android.view.PixelCopy;
import android.view.Surface;
import android.view.SurfaceControl;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.TextureView;
import android.view.View;
import android.view.ViewGroup;
import android.view.ViewTreeObserver;
import android.view.Window;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.widget.FrameLayout;
import android.widget.TextView;

import java.lang.reflect.Method;
import java.util.function.BooleanSupplier;

import net.majdata.majdataplay.SurfaceRefreshRate;
import net.majdata.majdataplay.androidcontroller.dashboard.R;

/**
 * Routes Unity's primary output (display 0) to an attached presentation display and shows the phone dashboard while
 * the external display owns the game. No per-frame copy, projection or Vulkan hooks: the external window hands its own
 * portrait 1080×1920 surface to the owning player, through a direct {@link SurfaceControl} child layer where available
 * or a {@link TextureView} otherwise, and only one-pixel copies before the hand-off's commit check for Unity's first
 * buffer ({@link FirstFrameProbe}). A former surface stays valid until the owning player acknowledges the route
 * change through its {@link PlayerFence}, or until the owning Activity's engine shut down.
 *
 * <p>A detected presentation display is only offered to Unity ({@link #pendingCandidate()}); the window opens after
 * Unity suspended phone scaling and authorized it ({@link #authorize(long)}), see {@link DisplayHandshake}. A live stop
 * ({@link #stop}) keeps processing the owning player's acknowledgements until the retired surfaces are released, while
 * {@link #destroy()} leaves them to {@link #finishDestroy()} after the engine shut down, see {@link RouteLifecycle}.
 *
 * <p>An accepted detach is issued exactly once ({@link SurfaceRetirement}). The render session then reads
 * {@link RenderSession#RETURNING} until {@link PhoneSurfaceReturn} confirmed that the owning player renders into its
 * phone surface again and the player's preserved picture of the old phone frame was removed
 * ({@link PhoneContentReveal}), and only then {@link RenderSession#NONE}. Logcat tag {@value #TAG} traces every step.
 *
 * <p>The window that receives the game plays one short {@link TransitionFade}. While the user keeps the game on the
 * phone with an external display attached, the phone shows a compact button that moves it back to that display.
 */
final class ExternalDisplayController implements DisplayManager.DisplayListener, DashboardView.Source {
    /** The log tag. */
    private static final String TAG = "ExternalDisplay";
    /** The interval between attempts to hand a surface to a player that is still starting. */
    private static final long BIND_RETRY_MS = 500;
    /** The attempts made before giving up on a player that never becomes ready (30 s). */
    private static final int BIND_ATTEMPTS = 60;
    /** Statistics older than this are shown as stale. */
    private static final long STALE_STATS_MS = 2500;
    /** The largest accepted artwork, in bytes. */
    private static final int MAX_ARTWORK_BYTES = 2_000_000;
    /** The largest accepted render dimension. */
    private static final int MAX_RENDER_SIDE = 16384;
    /** The delay before checking that a requested display mode was applied. */
    private static final long MODE_CHECK_MS = 5000;
    /** The confirmations of one phone return whose preserved-content removal may fail before the return gives up. */
    private static final int REVEAL_ATTEMPTS = 3;
    /** The margin of the switch-to-external button inside the system bars, cutout and gesture insets, in dp. */
    private static final int SWITCH_BUTTON_MARGIN_DP = 12;
    /** The smallest touch target of the switch-to-external button, in dp. */
    private static final int SWITCH_BUTTON_MIN_DP = 48;
    /** The localization key suffix of the switch-to-external button. */
    private static final String SWITCH_TO_EXTERNAL = "SWITCH_TO_EXTERNAL";
    /** The consecutive hand-offs a phone holder change may invalidate before the route fails. */
    private static final int HANDOFF_INVALIDATIONS = 3;
    /** {@link #restore()}: Unity never referenced the external surface. */
    private static final int UNREFERENCED = 0;
    /** {@link #restore()}: Unity may reference the external surface until it acknowledges the change just queued. */
    private static final int REFERENCED = 1;
    /** {@link #restore()}: Unity refused the change away from the surface; it is retried, see {@link #rebindPhone()}. */
    private static final int REFERENCED_UNTIL_NEXT_ROUTE = 2;

    /** The owning Activity. */
    private final Activity activity;
    /** The UI thread handler. */
    private final Handler main;
    /** Moves the owning player's output. */
    private final DisplayRoute route;
    /** The observed controller. */
    private final DashboardInputSource input;
    /** The display service. */
    private final DisplayManager displays;
    /** The saved dashboard layout and draft. */
    private final DashboardLayoutStore layoutStore = new DashboardLayoutStore();
    /** Former external surfaces that wait until Unity provably stopped rendering into them. */
    private final SurfaceRetirement retirement;
    /** Retries refused detaches and polls for outstanding acknowledgements. */
    private final Runnable retirementTick = this::tickRetirement;
    /** Separates a live stop from the engine shutdown. */
    private final RouteLifecycle lifecycle;
    /** Confirms the phone surface after an accepted detach, before the render session reads zero. */
    private final PhoneSurfaceReturn<SurfaceHolder> phoneReturn;
    /** Starts one more phone confirmation while one stays unanswered, also after a live stop. */
    private final PhoneReturnRetry phoneRetry;
    /** The owning Activity's phone surface. */
    private final PhoneSurfaces phoneSurfaces = new PhoneSurfaces();
    /** Hands an external surface over in two phases: submitted while the phone view stays attached, then committed. */
    private final ExternalHandoff handoff;
    /** Reports every callback of the phone holder while a hand-off is outstanding. */
    private final SurfaceHolder.Callback phoneWatch = new SurfaceHolder.Callback() {
        @Override
        public void surfaceCreated(SurfaceHolder holder) {
            handoff.phoneHolderChanged();
        }

        @Override
        public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) {
            handoff.phoneHolderChanged();
        }

        @Override
        public void surfaceDestroyed(SurfaceHolder holder) {
            handoff.phoneHolderChanged();
        }
    };
    /** Rolls back a hand-off whose acknowledgements did not arrive in time. */
    private final Runnable handoffTimeout = this::handoffExpired;
    /** The consecutive hand-offs that a phone holder change invalidated. */
    private int handoffInvalidations;
    /** The {@code displaySurface(null)} calls of this controller, for diagnostics. */
    private int detachCalls;
    /** The drained callback of a live stop, deferred while the output still returns to the phone, or null. */
    private Runnable stopDrained;
    /** Offers presentation displays to Unity and holds its authorization. */
    private final DisplayHandshake handshake = new DisplayHandshake();
    /** The resolved dashboard theme, or null before the dashboard was first shown. */
    private DashboardTheme theme;
    /** The current text catalog. */
    private volatile DashboardTextCatalog text = DashboardTextCatalog.EMPTY;
    /** The external window, or null. */
    private Monitor monitor;
    /** The phone dashboard, or null while the phone owns the game. */
    private DashboardView dashboard;
    /** The phone status banner, or null. */
    private TextView banner;
    /** The song cover, or null. */
    private Bitmap coverArt;
    /** The density graph, or null. */
    private Bitmap graphArt;
    /** The cached artwork this controller received. UI thread. */
    private final DashboardArtwork.Cursor artworkCursor = new DashboardArtwork.Cursor();
    /** The latest statistics document. */
    private volatile String latestStats = "{}";
    /** The uptime the latest statistics arrived. */
    private volatile long statsAt;
    /** The render session that owns, or after a refused detach may still own, Unity's output. */
    private final RenderSession renderSession = new RenderSession();
    /** Whether Unity renders to the external surface. */
    private volatile boolean active;
    /** The display status code. */
    private volatile int status;
    /** Whether external output is enabled. */
    private boolean output;
    /** The external rotation in degrees: 90 or 270. */
    private int rotation = 90;
    /** The game frame rate requested for the external window, see {@link OutputMode#frameRate(int)}. */
    private int frameRate = OutputMode.DEFAULT_RATE;
    /** The renderer status that blocks binding, or 0. */
    private int blocked;
    /** The last route failure shown on the phone, or 0. */
    private int routeFailure;
    /** The user's choice to keep the game on the phone, with the display it was made for. */
    private final PhoneRequest phoneRequest = new PhoneRequest();
    /** The phone button that moves the game back to the external display, or null while hidden. */
    private TextView switchButton;
    /** Reapplies the switch button's insets after a layout pass, outside that pass. */
    private final View.OnLayoutChangeListener switchButtonLayout =
        (v, l, t, r, b, ol, ot, or, ob) -> v.post(this::placeSwitchButton);
    /**
     * Reapplies the switch button's insets after every insets dispatch, also a system bar or gesture inset change that
     * keeps its bounds and display.
     */
    private final InsetsPlacement<WindowInsets> switchButtonInsets;
    /** The display the switch button moved the game to while its bind is outstanding, or {@link PhoneRequest#NO_DISPLAY}. */
    private int switchPending = PhoneRequest.NO_DISPLAY;
    /** The confirmations of the current phone return whose preserved-content removal failed. */
    private int revealFailures;
    /** The fade of the phone window when the game returns to it. */
    private final TransitionFade phoneFade;
    /** Whether the owning Activity is resumed. */
    private boolean resumed;
    /** Whether Unity recorded a surface override that {@link #restore()} must clear. */
    private boolean overrideRequested;
    /** True while Unity accepted the current external surface and may render into it. */
    private boolean bound;
    /** The display that did not apply {@link #rejectedRate}, or -1. */
    private int rejectedRateDisplay = -1;
    /** The requested refresh rate that {@link #rejectedRateDisplay} did not apply, or 0. */
    private int rejectedRate;

    /**
     * Creates the controller and starts following presentation displays. UI thread.
     *
     * @param activity The owning Activity.
     * @param main The UI thread handler.
     * @param route Moves the owning player's output.
     * @param input The observed controller.
     */
    ExternalDisplayController(Activity activity, Handler main, DisplayRoute route, DashboardInputSource input) {
        this.activity = activity;
        this.main = main;
        this.route = route;
        this.input = input;
        retirement = new SurfaceRetirement(this::detachSurface, this::rebindPhone, this::confirmRoute,
            error -> Log.e(TAG, "External surface retirement failed", error));
        // Stopped sessions of this Activity share the player: Unity also left the surfaces they retired before.
        lifecycle = new RouteLifecycle(retirement, route::routeApplied);
        phoneReturn = new PhoneSurfaceReturn<>(phoneSurfaces, this::confirmPhone, new PhoneReturnLog());
        handoff = new ExternalHandoff(new HandoffPort(), new ExternalHandoff.Listener() {
            @Override
            public void acknowledged(long ticket) {
                // Commits outside the fence or frame callback that delivered the last acknowledgement.
                main.post(() -> commitHandoff(ticket));
            }

            @Override
            public void invalidated(long ticket) {
                // Rolls back once the holder callback returned: a destroyed phone surface is no longer valid then.
                main.post(() -> handoffInvalidated(ticket));
            }
        });
        phoneRetry = new PhoneReturnRetry(phoneReturn, new PhoneReturnRetry.Timer() {
            @Override
            public void schedule(Runnable task, long delayMs) {
                main.postDelayed(task, delayMs);
            }

            @Override
            public void cancel(Runnable task) {
                main.removeCallbacks(task);
            }
        }, () -> lifecycle.retiring() && !activity.isFinishing() && !activity.isDestroyed());
        phoneFade = new TransitionFade(TransitionEffects.animator(), TransitionEffects.timer(main));
        switchButtonInsets = new InsetsPlacement<>(new InsetsPlacement.Poster() {
            @Override
            public void post(Runnable task) {
                main.post(task);
            }

            @Override
            public void cancel(Runnable task) {
                main.removeCallbacks(task);
            }
        }, this::placeSwitchButton);
        displays = (DisplayManager) activity.getSystemService(Context.DISPLAY_SERVICE);
        displays.registerDisplayListener(this, main);
    }

    /**
     * Applies the external display settings. UI thread.
     *
     * @param enabled Whether external output is enabled.
     * @param rotationDegrees The external rotation: 90 or 270.
     * @param rate The game frame rate requested for the external window.
     * @param blockedStatus 0, or the renderer status that keeps the game on the phone.
     */
    void configure(boolean enabled, int rotationDegrees, int rate, int blockedStatus) {
        if (output != enabled) {
            phoneRequest.clear();
            switchPending = PhoneRequest.NO_DISPLAY;
        }
        output = enabled;
        rotation = rotationDegrees == 270 ? 270 : 90;
        int requested = OutputMode.frameRate(rate);
        boolean rateChanged = requested != frameRate;
        frameRate = requested;
        blocked = blockedStatus;
        if (rateChanged) {
            rejectedRateDisplay = -1;
            rejectedRate = 0;
            if (monitor != null) {
                monitor.applyMode(true);
            }
        }
        if (monitor != null) {
            monitor.rotate();
        }
        reconcile();
    }

    /**
     * Follows the owning Activity's resumed state, also after a live stop while surfaces retire or the output returns
     * to the phone. UI thread.
     *
     * @param value Whether the Activity is resumed.
     */
    void resume(boolean value) {
        resumed = value;
        if (!value) {
            // No effect waits for a paused window; the resume recomputes the route.
            phoneFade.cancel();
        }
        reconcile();
        // A fence started while the player was paused may only run now; a destroyed surface reports its return.
        phoneRetry.resume(value);
    }

    /** Re-applies text and dimensions after a configuration change. UI thread. */
    void configurationChanged() {
        phoneFade.cancel();
        if (dashboard != null) {
            removeDashboard();
            theme = null;
            showDashboard();
        }
        refreshBanner();
        refreshSwitchButton();
    }

    /**
     * Replaces the localized text. UI thread.
     *
     * @param catalog The catalog delivered by Unity.
     */
    void text(DashboardTextCatalog catalog) {
        text = catalog;
        if (dashboard != null) {
            dashboard.refreshText();
        }
        refreshBanner();
        refreshSwitchButton();
    }

    /**
     * Loads the saved dashboard document. UI thread.
     *
     * @param layoutJson The versioned layout and draft document, or null for the default layout.
     */
    void layout(String layoutJson) {
        layoutStore.load(layoutJson);
        if (dashboard != null && !dashboard.editing()) {
            dashboard.loadFromStore();
        }
    }

    /**
     * Takes the dashboard document changed by the user. Any thread.
     *
     * @return The changed document, or null.
     */
    String takeLayoutChange() {
        return layoutStore.takeChange();
    }

    /**
     * Returns whether Unity renders to the external display. Any thread.
     *
     * @return True while an external route is bound.
     */
    boolean active() {
        return active;
    }

    /**
     * Returns the render session that owns Unity's output. Any thread.
     *
     * @return The positive session while an external surface owns the output, also after a refused detach, because
     *         Unity may still render into it; {@link RenderSession#RETURNING} from the accepted detach until the phone
     *         surface is confirmed; 0 once the phone owns the output.
     */
    long renderSession() {
        return renderSession.current();
    }

    /**
     * Returns whether this controller requested or holds an external surface on its player, so a detach of another
     * session of the same Activity would move its output. UI thread.
     *
     * @return True from the surface submission until the detach of that surface, or the rollback of a submission that
     *         was not committed, was issued.
     */
    boolean routeClaimed() {
        return overrideRequested || bound || handoff.pending();
    }

    /**
     * Returns the epoch of the last surface change queued to Unity, which only lets Unity notice route changes between
     * its polls. Any thread.
     *
     * @return The route epoch.
     */
    long routeEpoch() {
        return retirement.epoch();
    }

    /**
     * Returns the presentation display that waits for Unity before it takes the output. Any thread.
     *
     * @return The candidate identifier, which is unrelated to {@link #renderSession()}; it stays visible from the offer
     *         until the window published its render session or closed, and is zero otherwise.
     */
    long pendingCandidate() {
        return handshake.pending();
    }

    /**
     * Lets a waiting presentation display take Unity's output, after Unity suspended phone scaling. A stale candidate
     * is ignored. Any thread; the window opens on the UI thread.
     *
     * @param candidate The identifier read from {@link #pendingCandidate()}.
     */
    void authorize(long candidate) {
        main.post(() -> {
            if (lifecycle.live() && handshake.authorize(candidate)) {
                reconcile();
            }
        });
    }

    /**
     * Returns the display status code. Any thread.
     *
     * @return A display code of {@link ControllerStatus}, or 0 while external output is off.
     */
    int status() {
        return status;
    }

    /**
     * Accepts the settled render size Unity reports for a session. Any thread.
     *
     * @param session The render session the size belongs to.
     * @param width The render width.
     * @param height The render height.
     */
    void renderSize(long session, int width, int height) {
        if (session <= 0 || width <= 0 || height <= 0 || width > MAX_RENDER_SIDE || height > MAX_RENDER_SIDE) {
            return;
        }
        main.post(() -> {
            // Ignore a report queued before a detach, a route switch or an Activity recreation.
            if (!lifecycle.live() || !active || session != renderSession.current() || monitor == null) {
                return;
            }
            monitor.renderSize(width, height);
        });
    }

    /**
     * Stores the latest statistics. Any thread.
     *
     * @param statsJson The statistics document.
     */
    void stats(String statsJson) {
        latestStats = statsJson == null ? "{}" : statsJson;
        statsAt = SystemClock.uptimeMillis();
    }

    /**
     * Receives the cached artwork this controller does not show yet. UI thread.
     *
     * @param cache The process-wide artwork cache.
     * @param externalOutput Returns whether external display output is enabled right now; nothing is decoded while it
     *                       is off, also by a delivery that was posted before output was switched off.
     */
    void syncArtwork(DashboardArtwork cache, BooleanSupplier externalOutput) {
        cache.sync(artworkCursor, externalOutput.getAsBoolean(), (kind, png) -> artwork(kind, png, externalOutput));
    }

    /**
     * Shows one artwork slot. Decoding runs on the UI thread, and only while external output is still enabled then.
     * UI thread.
     *
     * @param kind 0 for the cover, 1 for the density graph.
     * @param png The encoded PNG, or an empty array to clear the slot.
     * @param externalOutput Returns whether external display output is enabled right now.
     */
    private void artwork(int kind, byte[] png, BooleanSupplier externalOutput) {
        main.post(() -> {
            // Unity switches the output state before the configuration reaches this controller, so both are checked.
            if (!lifecycle.live()
                || !DashboardArtwork.decodes(artworkCursor, kind, output && externalOutput.getAsBoolean())) {
                return;
            }
            Bitmap image = null;
            if (png != null && png.length > 0 && png.length <= MAX_ARTWORK_BYTES) {
                image = BitmapFactory.decodeByteArray(png, 0, png.length);
            }
            if (kind == 0) {
                coverArt = image;
            }
            else if (kind == 1) {
                graphArt = image;
            }
            if (dashboard != null) {
                refresh(dashboard);
            }
        });
    }

    @Override
    public DashboardTextCatalog text() {
        return text;
    }

    @Override
    public DashboardInputSource input() {
        return input;
    }

    @Override
    public int displayStatus() {
        return status;
    }

    @Override
    public void refresh(DashboardView view) {
        view.update(latestStats, SystemClock.uptimeMillis() - statsAt > STALE_STATS_MS, coverArt, graphArt);
    }

    /**
     * Returns whether the dashboard editor owns Back. UI thread.
     *
     * @return True while the editor is open.
     */
    boolean dashboardEditing() {
        return dashboard != null && dashboard.editing();
    }

    /**
     * Gives Back to the dashboard editor. UI thread.
     *
     * @return True when the dashboard consumed Back.
     */
    boolean dashboardBack() {
        return dashboard != null && dashboard.back();
    }

    /**
     * Confirms a published epoch on the owning player: only after that player's UnityMain Looper ran the queued
     * surface change, behind which the {@link PlayerFence} marker waits, are the surfaces retired before it released.
     * UI thread.
     *
     * @param epoch The published route epoch.
     */
    private void confirmRoute(long epoch) {
        Log.i(TAG, "Route fence started (epoch " + epoch + ")");
        route.confirmRoute(() -> {
            // After destroy() the surfaces wait for finishDestroy(), once the engine has shut down. A live stop still
            // releases them here.
            if (lifecycle.retiring()) {
                routeApplied(epoch);
            }
        });
    }

    /**
     * Releases the surfaces Unity stopped using once the owning player applied {@code epoch}; the lifecycle passes the
     * epoch on to the stopped sessions of this Activity. UI thread.
     *
     * @param epoch The acknowledged route epoch.
     */
    private void routeApplied(long epoch) {
        int released = lifecycle.acknowledge(epoch, SystemClock.uptimeMillis());
        Log.i(TAG, "Route fence acknowledged (epoch " + epoch + "); released " + released + " surface(s)");
        scheduleRetirement();
    }

    /**
     * Accepts a route epoch that another session of the owning Activity published and their shared player confirmed.
     * A stopped controller releases the surfaces it retired before that epoch, including one whose hand-off rollback
     * Unity refused, and stops retrying a change requested before it; a live controller ignores it. UI thread.
     *
     * @param epoch The confirmed epoch of the other session.
     */
    void routeConfirmedElsewhere(long epoch) {
        int released = lifecycle.routeConfirmedElsewhere(epoch, SystemClock.uptimeMillis());
        if (released > 0) {
            Log.i(TAG, "Route of another session confirmed (epoch " + epoch + "); released " + released
                + " surface(s)");
        }
        scheduleRetirement();
    }

    /**
     * Releases every retired surface once the owning Activity's engine has shut down, after its
     * {@code super.onDestroy()}. UI thread.
     */
    void finishDestroy() {
        if (lifecycle.retiring()) {
            // A stopped route whose Activity was destroyed before it drained.
            displays.unregisterDisplayListener(this);
        }
        main.removeCallbacks(retirementTick);
        endPhoneReturn();
        phoneFade.cancel();
        int released = lifecycle.finishDestroy();
        if (released > 0) {
            Log.i(TAG, "Released " + released + " retired external surface(s) after engine shutdown");
        }
    }

    /**
     * Stops the display route before the engine shuts down. Unity is still alive here, so retired surfaces stay valid
     * until {@link #finishDestroy()} runs after {@code super.onDestroy()}. UI thread.
     */
    void destroy() {
        boolean wasLive = lifecycle.live();
        lifecycle.destroy();
        if (wasLive) {
            shutDownRoute();
        }
        main.removeCallbacks(retirementTick);
        // The engine shuts down: no phone surface of this Activity can be confirmed any more.
        endPhoneReturn();
        phoneFade.cancel();
        stopDrained = null;
    }

    /**
     * Stops the display route while the Activity and its player keep running, when the user switches the feature off.
     * The external window closes now; the owning player's acknowledgement then releases its surface, refused detaches
     * are retried, and {@code onDrained} runs once nothing waits any more. UI thread.
     *
     * @param routeFree Returns whether this controller may still issue detaches; false while a newer session of the same
     *                  Activity owns the player's route.
     * @param onDrained Runs once when no retired surface and no detach waits any more and the output no longer
     *                  returns to the phone, possibly before this returns.
     */
    void stop(BooleanSupplier routeFree, Runnable onDrained) {
        if (!lifecycle.live()) {
            return;
        }
        // The stopped session keeps reading RETURNING until the phone surface is confirmed, so it stays listed.
        lifecycle.stop(routeFree, () -> {
            stopDrained = onDrained;
            finishStopIfReturned();
        });
        shutDownRoute();
        scheduleRetirement();
        // Stopping the session cleared its posted work, including an unanswered phone confirmation's retry.
        phoneRetry.rearm();
        lifecycle.settle(SystemClock.uptimeMillis());
    }

    /** Stops following displays, withdraws Unity's candidate, closes the window and removes the phone UI. */
    private void shutDownRoute() {
        displays.unregisterDisplayListener(this);
        handshake.clear();
        closeMonitor();
        removeDashboard();
        removeBanner();
        removeSwitchButton();
        phoneFade.cancel();
        SurfaceRefreshRate.endReacquire(activity);
        status = 0;
    }

    /**
     * Returns the presentation display to use.
     *
     * @return The first non-default presentation display, or null.
     */
    private Display presentationDisplay() {
        for (Display display : displays.getDisplays(DisplayManager.DISPLAY_CATEGORY_PRESENTATION)) {
            if (display.getDisplayId() != Display.DEFAULT_DISPLAY) {
                return display;
            }
        }
        return null;
    }

    /** Opens, keeps or closes the external window for the current settings and displays. UI thread. */
    private void reconcile() {
        if (!lifecycle.live()) {
            return;
        }
        Display display = presentationDisplay();
        if (output && display != null && !routeAvailable()) {
            // Without the removal of Unity's preserved picture the phone could not show the game again on return, and
            // without the two-phase hand-off the phone view would be removed while Unity may still render into it.
            routeFailure = ControllerStatus.DISPLAY_ROUTE_FAILED;
        }
        boolean wanted = output && resumed && blocked == 0 && !phoneRequest.requested() && display != null
            && routeAvailable();
        if (!wanted) {
            handshake.clear();
            closeMonitor();
            updateStatus(display);
            return;
        }
        if (monitor != null && monitor.getDisplay().getDisplayId() == display.getDisplayId()) {
            monitor.refreshFullscreen();
            monitor.rotate();
            updateStatus(display);
            return;
        }
        closeMonitor();
        if (!handshake.take(display.getDisplayId())) {
            // Unity suspends phone scaling before it authorizes this display; authorize() reconciles again.
            long candidate = handshake.offer(display.getDisplayId());
            Log.i(TAG, "Presentation display=" + display.getDisplayId() + " offered as candidate " + candidate);
            updateStatus(display);
            return;
        }
        try {
            monitor = new Monitor(display);
            monitor.setOnDismissListener(dialog -> {
                if (monitor == dialog) {
                    closeMonitor();
                    main.post(this::reconcile);
                }
            });
            monitor.show();
            routeFailure = 0;
            Log.i(TAG, "Presentation display=" + display.getDisplayId() + " " + display.getName() + " mode=" + display.getMode());
        }
        catch (RuntimeException error) {
            // Another window, such as Unity's own secondary display, may already own the presentation display.
            closeMonitor();
            routeFailure = ControllerStatus.DISPLAY_BUSY;
            Log.e(TAG, "External window unavailable", error);
        }
        updateStatus(display);
    }

    /**
     * Derives the display status and shows the phone banner when the game stays on the phone for a reason.
     *
     * @param display The presentation display, or null.
     */
    private void updateStatus(Display display) {
        if (!output || !lifecycle.live()) {
            status = 0;
        }
        else if (active) {
            status = ControllerStatus.DISPLAY_ACTIVE;
        }
        else if (display == null) {
            status = ControllerStatus.WAITING_FOR_DISPLAY;
        }
        else if (blocked != 0) {
            status = blocked;
        }
        else if (routeFailure != 0) {
            status = routeFailure;
        }
        else {
            status = ControllerStatus.WAITING_FOR_DISPLAY;
        }
        if (switchPending != PhoneRequest.NO_DISPLAY && !active && routeFailure != 0 && display != null) {
            // The button's switch failed while its display is still attached: offer the button again.
            Log.i(TAG, "Switch to external display failed (status " + routeFailure + "); keeping the game on the phone");
            phoneRequest.request(display.getDisplayId());
            switchPending = PhoneRequest.NO_DISPLAY;
        }
        refreshBanner();
        refreshSwitchButton();
    }

    /** Shows the status banner while a renderer block or a route failure keeps the game on the phone. */
    private void refreshBanner() {
        int current = status;
        boolean visible = lifecycle.live() && resumed && !active && presentationDisplay() != null
            && (current == ControllerStatus.DISPLAY_BUSY || current == ControllerStatus.DISPLAY_ROUTE_FAILED
            || current == ControllerStatus.DISPLAY_VULKAN_UNAVAILABLE || current == ControllerStatus.DISPLAY_BACKEND_UNAVAILABLE);
        if (!visible) {
            removeBanner();
            return;
        }
        if (banner == null) {
            banner = (TextView) DashboardUi.inflate(theme(), R.layout.android_controller_dashboard_banner, null);
            FrameLayout.LayoutParams params = new FrameLayout.LayoutParams(-2, -2, Gravity.TOP | Gravity.CENTER_HORIZONTAL);
            params.topMargin = theme().tileTitleHeight;
            activity.addContentView(banner, params);
        }
        DashboardUi.setText(banner, text.status(current));
        banner.setContentDescription(banner.getText());
    }

    /** Removes the status banner. */
    private void removeBanner() {
        if (banner != null && banner.getParent() instanceof ViewGroup) {
            ((ViewGroup) banner.getParent()).removeView(banner);
        }
        banner = null;
    }

    /**
     * Shows, relabels or hides the phone's switch-to-external button for the current state, see
     * {@link PhoneRequest#showSwitchButton}. Idempotent; called after every route, display, settings, text, lifecycle
     * and configuration change. UI thread.
     */
    private void refreshSwitchButton() {
        Display display = presentationDisplay();
        boolean visible = PhoneRequest.showSwitchButton(lifecycle.live(), resumed, output, blocked,
            phoneRequest.requested(), display != null && routeAvailable(), renderSession.current(),
            routeClaimed() || monitor != null || handshake.pending() != 0, text.has(SWITCH_TO_EXTERNAL));
        if (!visible) {
            removeSwitchButton();
            return;
        }
        String label = text.get(SWITCH_TO_EXTERNAL);
        if (switchButton == null) {
            View content = activity.findViewById(android.R.id.content);
            if (!(content instanceof ViewGroup)) {
                return;
            }
            // The button joins without taking the focus from the game.
            View focused = activity.getCurrentFocus();
            switchButton = DashboardUi.action(theme(), (ViewGroup) content, true, label, this::switchToExternal);
            switchButton.setEllipsize(TextUtils.TruncateAt.END);
            switchButton.setMinWidth(dp(SWITCH_BUTTON_MIN_DP));
            switchButton.setMinHeight(dp(SWITCH_BUTTON_MIN_DP));
            switchButton.setFocusableInTouchMode(false);
            // A wrap-content child is hit-tested alone, so every touch outside it still reaches the game.
            activity.addContentView(switchButton,
                new FrameLayout.LayoutParams(-2, -2, Gravity.TOP | Gravity.END));
            switchButton.addOnLayoutChangeListener(switchButtonLayout);
            // Not consumed: the game view and the rest of the window still receive every inset.
            switchButton.setOnApplyWindowInsetsListener((v, insets) -> switchButtonInsets.dispatched(insets));
            switchButtonInsets.watch();
            switchButton.requestApplyInsets();
            if (focused != null && activity.getCurrentFocus() != focused) {
                focused.requestFocus();
            }
            Log.i(TAG, "Switch to external display button shown (display " + display.getDisplayId() + ")");
        }
        DashboardUi.setText(switchButton, label);
        switchButton.setContentDescription(label);
        placeSwitchButton();
    }

    /**
     * Places the switch button at the top end of the phone window, inside the system bars, the display cutout and the
     * mandatory gesture insets, and bounds its width so it never covers most of the playfield.
     */
    private void placeSwitchButton() {
        TextView button = switchButton;
        if (button == null || !(button.getLayoutParams() instanceof FrameLayout.LayoutParams)) {
            return;
        }
        View content = activity.findViewById(android.R.id.content);
        View decor = activity.getWindow() == null ? null : activity.getWindow().getDecorView();
        boolean rtl = decor != null && decor.getLayoutDirection() == View.LAYOUT_DIRECTION_RTL;
        int top = 0;
        int end = 0;
        WindowInsets insets = decor == null ? null : decor.getRootWindowInsets();
        if (insets != null) {
            if (Build.VERSION.SDK_INT >= 30) {
                Insets safe = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout()
                    | WindowInsets.Type.mandatorySystemGestures());
                top = safe.top;
                end = rtl ? safe.left : safe.right;
            }
            else {
                top = insets.getSystemWindowInsetTop();
                end = rtl ? insets.getSystemWindowInsetLeft() : insets.getSystemWindowInsetRight();
                if (Build.VERSION.SDK_INT >= 28 && insets.getDisplayCutout() != null) {
                    DisplayCutout cutout = insets.getDisplayCutout();
                    top = Math.max(top, cutout.getSafeInsetTop());
                    end = Math.max(end, rtl ? cutout.getSafeInsetLeft() : cutout.getSafeInsetRight());
                }
                if (Build.VERSION.SDK_INT >= 29) {
                    Insets gestures = insets.getMandatorySystemGestureInsets();
                    top = Math.max(top, gestures.top);
                    end = Math.max(end, rtl ? gestures.left : gestures.right);
                }
            }
        }
        if (content != null && decor != null && content.isLaidOut()) {
            // Insets the content view already sits inside are not applied twice.
            int[] position = new int[2];
            content.getLocationInWindow(position);
            int contentEnd = rtl ? position[0] : decor.getWidth() - position[0] - content.getWidth();
            top = Math.max(0, top - position[1]);
            end = Math.max(0, end - contentEnd);
        }
        int margin = dp(SWITCH_BUTTON_MARGIN_DP);
        FrameLayout.LayoutParams params = (FrameLayout.LayoutParams) button.getLayoutParams();
        int maxWidth = content == null || content.getWidth() <= 0
            ? Integer.MAX_VALUE : Math.max(dp(SWITCH_BUTTON_MIN_DP), content.getWidth() * 3 / 5 - end - margin);
        if (button.getMaxWidth() != maxWidth) {
            button.setMaxWidth(maxWidth);
        }
        if (params.topMargin != top + margin || params.getMarginEnd() != end + margin) {
            params.topMargin = top + margin;
            params.setMarginEnd(end + margin);
            button.setLayoutParams(params);
        }
    }

    /** Removes the switch-to-external button. */
    private void removeSwitchButton() {
        TextView button = switchButton;
        if (button == null) {
            return;
        }
        switchButton = null;
        button.removeOnLayoutChangeListener(switchButtonLayout);
        button.setOnApplyWindowInsetsListener(null);
        switchButtonInsets.stop();
        boolean focused = button.hasFocus();
        if (button.getParent() instanceof ViewGroup) {
            ((ViewGroup) button.getParent()).removeView(button);
        }
        if (focused) {
            restoreGameFocus();
        }
    }

    /**
     * Converts density-independent pixels to pixels for the phone window.
     *
     * @param value The value in dp.
     * @return The value in pixels.
     */
    private int dp(int value) {
        return Math.round(value * activity.getResources().getDisplayMetrics().density);
    }

    /**
     * Returns the dashboard theme, resolving it on first use.
     *
     * @return The theme.
     */
    private DashboardTheme theme() {
        if (theme == null) {
            theme = DashboardTheme.resolve(activity);
        }
        return theme;
    }

    /**
     * Returns whether the owning player supports an external route that can return to the phone cleanly.
     *
     * @return True when the preserved phone picture can be removed and the two-phase hand-off is available.
     */
    private boolean routeAvailable() {
        return route.canRevealPhoneContent() && route.canHandOff();
    }

    /**
     * Submits an external surface to Unity's primary window while the phone view stays attached, see
     * {@link ExternalHandoff}. The candidate stays published and the render session unchanged until
     * {@link #commitHandoff(long)}.
     *
     * @param surface The external surface.
     * @return The submission's ticket, or {@link ExternalHandoff#NONE} while Unity's native player is not initialized
     *         yet; the caller retries.
     */
    private long submit(Surface surface) {
        long ticket = handoff.submit(surface, SystemClock.uptimeMillis());
        if (ticket == ExternalHandoff.NONE) {
            return ticket;
        }
        // The submitted surface supersedes a detach Unity refused earlier: Unity moves away from that surface too, and
        // the epoch of this hand-off's commit or rollback confirms it.
        retirement.replacementRequested();
        main.removeCallbacks(handoffTimeout);
        main.postDelayed(handoffTimeout, ExternalHandoff.TIMEOUT_MS);
        return ticket;
    }

    /**
     * Commits an acknowledged hand-off once its owner still wants it: the phone view is removed, and the render
     * session is published before the candidate disappears, the dashboard shows and the arrival fade plays. UI thread.
     *
     * @param ticket The acknowledged submission.
     */
    private void commitHandoff(long ticket) {
        if (ticket != handoff.ticket() || handoff.invalidated()) {
            // Stale, or rolled back by the invalidation that is already posted.
            return;
        }
        Monitor owner = monitor;
        if (owner != null && owner.fallbackPending) {
            // The posted TextureView fallback rolls this direct submission back.
            return;
        }
        String failure = null;
        if (!lifecycle.live() || !resumed || activity.isFinishing() || activity.isDestroyed()) {
            failure = "the route is no longer wanted";
        }
        else if (owner == null || owner.unitySurface == null || owner.unitySurface != handoff.surface()
            || !owner.unitySurface.isValid()) {
            failure = "the external surface is gone";
        }
        boolean returning = phoneReturn.waiting();
        if (failure == null) {
            // The phone view's removal destroys the holder a phone return waits for; the external surface owns the
            // output from here.
            endPhoneReturn();
            failure = handoff.commit(ticket);
        }
        if (failure != null) {
            Log.e(TAG, "External surface not committed (" + handoff.describe() + "): " + failure);
            if (returning && renderSession.returning() && !phoneReturn.waiting()) {
                phoneReturn.begin();
            }
            routeFailure = ControllerStatus.DISPLAY_ROUTE_FAILED;
            closeMonitor();
            updateStatus(presentationDisplay());
            return;
        }
        main.removeCallbacks(handoffTimeout);
        handoffInvalidations = 0;
        // Unity recorded the override; restore() must clear it.
        overrideRequested = true;
        bound = true;
        // The player already confirmed this route, so stopped sessions of this Activity release their surfaces now
        // instead of waiting for the epoch's fence.
        long epoch = lifecycle.handOffCommitted(SystemClock.uptimeMillis());
        if (returning) {
            Log.i(TAG, "External surface committed while returning to the phone; phone confirmation cancelled");
        }
        phoneFade.cancel();
        long session = renderSession.bound();
        active = true;
        switchPending = PhoneRequest.NO_DISPLAY;
        // The render session now tells Unity about the route; publish it before the candidate disappears.
        handshake.bound();
        showDashboard();
        updateStatus(presentationDisplay());
        Log.i(TAG, "Unity attached to " + (owner.direct ? "direct portrait surface" : "fallback portrait texture")
            + " 1080x1920: phone view removed after route and first frame were confirmed (ticket " + ticket
            + ", session " + session + ", epoch " + epoch + ")");
        owner.committed();
    }

    /**
     * Rolls back a hand-off that a phone holder callback invalidated: Unity's own holder callback already queued the
     * phone surface again, so the external target is retired and a fresh one requested. Repeated invalidations fail
     * the route. UI thread.
     *
     * @param ticket The invalidated submission.
     */
    private void handoffInvalidated(long ticket) {
        if (ticket != handoff.ticket()) {
            return;
        }
        handoffInvalidations++;
        Log.w(TAG, "Phone holder changed during the external hand-off (" + handoff.describe() + ", "
            + handoffInvalidations + " in a row); rolling back");
        boolean failed = handoffInvalidations >= HANDOFF_INVALIDATIONS;
        if (failed) {
            handoffInvalidations = 0;
            routeFailure = ControllerStatus.DISPLAY_ROUTE_FAILED;
        }
        closeMonitor();
        updateStatus(presentationDisplay());
        if (!failed) {
            // A new candidate and a fresh external target; the former one may hold buffers of this attempt.
            main.post(this::reconcile);
        }
    }

    /**
     * Rolls back a hand-off whose acknowledgements did not arrive in time. A direct surface whose first frame could
     * not be observed falls back to the TextureView route; otherwise the route fails. UI thread.
     */
    private void handoffExpired() {
        if (!handoff.pending()) {
            return;
        }
        if (!handoff.expired(SystemClock.uptimeMillis())) {
            main.postDelayed(handoffTimeout, ExternalHandoff.TIMEOUT_MS);
            return;
        }
        Log.e(TAG, "External hand-off timed out (" + handoff.describe() + ")");
        Monitor owner = monitor;
        if (owner != null && owner.direct && !owner.fallbackPending) {
            owner.fallbackToTexture(new IllegalStateException("external hand-off timed out"));
            return;
        }
        routeFailure = ControllerStatus.DISPLAY_ROUTE_FAILED;
        closeMonitor();
        updateStatus(presentationDisplay());
    }

    /**
     * Moves Unity's output back to the phone: rolls back a hand-off that was not committed while the phone view stays
     * attached, or detaches a committed surface.
     *
     * @return {@link #UNREFERENCED}, {@link #REFERENCED} when Unity may still render into the external surface until
     *         it acknowledges the change, or {@link #REFERENCED_UNTIL_NEXT_ROUTE} when Unity refused to leave it.
     */
    private int restore() {
        int referenced = bound ? REFERENCED : UNREFERENCED;
        bound = false;
        main.removeCallbacks(handoffTimeout);
        int rollback = handoff.rollback();
        if (rollback == ExternalHandoff.ROLLBACK_QUEUED) {
            // The phone view never left: Unity renders into the queued phone holder, or into the phone holder its own
            // callback rebinds, and the route fence of this epoch proves it left the external surface.
            long epoch = retirement.routeChanged(SystemClock.uptimeMillis());
            Log.i(TAG, "External hand-off rolled back; phone view kept (epoch " + epoch + ")");
            referenced = REFERENCED;
        }
        else if (rollback == ExternalHandoff.ROLLBACK_REFUSED) {
            Log.w(TAG, "External hand-off rollback refused; retrying it, the surface waits until Unity leaves it");
            referenced = REFERENCED_UNTIL_NEXT_ROUTE;
        }
        if (overrideRequested) {
            // displayChanged only queues the detach (or times out waiting); it cannot confirm it. A refused detach
            // publishes no epoch and keeps the render session, since Unity may still render into the external
            // surface: the retirement retries it, and the owning player's route fence confirms it.
            overrideRequested = false;
            boolean queued = retirement.requestDetach(SystemClock.uptimeMillis());
            Log.i(TAG, queued ? "Unity surface restore queued" : "Unity refused the surface restore; retrying");
            // The phone's SurfaceView may be replaced on return; follow it so its frame-rate request is kept.
            SurfaceRefreshRate.reacquire(activity);
            scheduleRetirement();
        }
        active = false;
        removeDashboard();
        return referenced;
    }

    /**
     * Asks Unity to move its output back to the phone, for {@link SurfaceRetirement}. Only a queued detach ends the
     * render session Unity reads.
     *
     * @return True when Unity queued the detach.
     */
    private boolean detachSurface() {
        boolean queued = route.displaySurface(null);
        detachCalls++;
        Log.i(TAG, "displaySurface(null) call #" + detachCalls + " -> " + (queued ? "accepted" : "refused"));
        renderSession.detach(queued);
        if (queued) {
            // Unity re-adds its phone SurfaceView now; its holder must be confirmed before the session reads zero.
            Log.i(TAG, "Display session external -> " + RenderSession.RETURNING + " (returning to the phone)");
            revealFailures = 0;
            phoneReturn.begin();
        }
        return queued;
    }

    /**
     * Retries the rollback of a hand-off Unity refused, for {@link SurfaceRetirement}: queues the attached valid phone
     * holder again, or detaches the window without one, without touching the phone view, which was never removed.
     *
     * @return True when Unity queued the change.
     * @throws IllegalStateException The owning player was replaced or cannot take the change.
     */
    private boolean rebindPhone() {
        SurfaceHolder holder = phoneSurfaces.find();
        Surface phone = holder != null && phoneSurfaces.valid(holder) ? holder.getSurface() : null;
        boolean queued = route.rebindPhone(phone);
        Log.i(TAG, "Refused hand-off rollback retried (" + (phone == null ? "detach" : "phone holder") + ") -> "
            + (queued ? "accepted" : "refused"));
        return queued;
    }

    /**
     * Confirms the phone surface on the owning player, through the same fence as a route change, and schedules a retry
     * in case the confirmation stays unanswered. UI thread.
     *
     * @param onConfirmed Runs on the UI thread after the owning player's Looper ran every queued message.
     */
    private void confirmPhone(Runnable onConfirmed) {
        phoneRetry.confirming();
        route.confirmRoute(() -> {
            if (lifecycle.retiring()) {
                onConfirmed.run();
            }
        });
    }

    /**
     * Hands the output to the phone once the owning player confirmed its phone surface. The player's preserved picture
     * of the old phone frame is removed first, on the UI thread at this confirmed holder generation, since the route
     * change never resumes the Activity that would otherwise remove it; only then does the render session move from
     * {@link RenderSession#RETURNING} to zero. A failed removal confirms the current holder again, up to
     * {@link #REVEAL_ATTEMPTS} times, and then hands the output over with a route failure. UI thread.
     *
     * @param generation The confirmed generation.
     */
    private void phoneReturned(long generation) {
        phoneRetry.cancel();
        if (renderSession.current() != RenderSession.RETURNING) {
            finishStopIfReturned();
            return;
        }
        String failure = activity.isFinishing() || activity.isDestroyed()
            ? "the owning Activity is finishing" : route.revealPhoneContent();
        if (failure != null) {
            revealFailures++;
            Log.w(TAG, "Preserved phone content not removed (generation " + generation + ", epoch "
                + retirement.epoch() + ", attempt " + revealFailures + "): " + failure);
            if (revealFailures < REVEAL_ATTEMPTS && lifecycle.retiring() && !activity.isFinishing()
                && !activity.isDestroyed()) {
                // Confirms the current holder again in a new generation; a superseded one never reveals.
                phoneReturn.begin();
                return;
            }
            Log.e(TAG, "Preserved phone content could not be removed; the phone may show an old picture");
            routeFailure = ControllerStatus.DISPLAY_ROUTE_FAILED;
        }
        else {
            Log.i(TAG, "Preserved phone content removed (generation " + generation + ")");
        }
        revealFailures = 0;
        if (renderSession.phoneReady()) {
            Log.i(TAG, "Display session " + RenderSession.RETURNING + " -> 0: phone surface confirmed (generation "
                + generation + ")");
            if (lifecycle.live() && resumed) {
                View content = activity.findViewById(android.R.id.content);
                phoneFade.play(TransitionEffects.enabled(), () -> TransitionEffects.overlay(content));
            }
        }
        updateStatus(presentationDisplay());
        finishStopIfReturned();
    }

    /** Ends a phone return without confirming it, removing its callbacks and its retry. UI thread. */
    private void endPhoneReturn() {
        phoneRetry.cancel();
        phoneReturn.cancel();
    }

    /** Reports a stopped session as drained once its surfaces drained and its output returned to the phone. */
    private void finishStopIfReturned() {
        if (stopDrained == null || phoneReturn.waiting()) {
            return;
        }
        Runnable drained = stopDrained;
        stopDrained = null;
        drained.run();
    }

    /** Closes the external window, keeping a surface Unity may still render into until it is retired. */
    private void closeMonitor() {
        Monitor old = monitor;
        monitor = null;
        if (old != null) {
            // The window's effect never outlives its window or its anchor layer.
            old.fade.cancel();
        }
        // A bind still in progress is abandoned, so Unity stops waiting for it.
        handshake.closed();
        // Detach Unity's producer before releasing either consumer route.
        int referenced = restore();
        if (old == null) {
            return;
        }
        // Keep the window and its surface until Unity provably stopped rendering into them. During destruction the
        // engine still runs, so finishDestroy() releases them after it has shut down.
        if (referenced != UNREFERENCED) {
            old.retain();
            retire(old::finishRetirement, referenced);
        }
        else {
            old.finishRetirement();
        }
    }

    /**
     * Keeps a former surface until Unity acknowledges a later route of this display, or the engine shuts down.
     *
     * @param release Releases the surface.
     * @param referenced {@link #REFERENCED}, or {@link #REFERENCED_UNTIL_NEXT_ROUTE} when Unity refused to leave it.
     */
    private void retire(Runnable release, int referenced) {
        if (referenced == REFERENCED_UNTIL_NEXT_ROUTE) {
            retirement.retireRefusedRollback(release);
        }
        else {
            retirement.retire(release);
        }
        scheduleRetirement();
    }

    /**
     * Runs the retirement timer while a refused detach is retried or an acknowledgement is outstanding; never after
     * {@link #destroy()}.
     */
    private void scheduleRetirement() {
        main.removeCallbacks(retirementTick);
        long delay = lifecycle.nextDelay(SystemClock.uptimeMillis());
        if (delay >= 0) {
            main.postDelayed(retirementTick, delay);
        }
    }

    /**
     * Retries a refused detach while the phone owns Unity's output and the player runs. Once the Activity is finishing
     * or being recreated its engine shuts down, so its surfaces wait for {@link #finishDestroy()} instead.
     */
    private void tickRetirement() {
        if (!lifecycle.retiring() || activity.isFinishing() || activity.isDestroyed()
            || activity.isChangingConfigurations()) {
            return;
        }
        long delay = lifecycle.tick(SystemClock.uptimeMillis(),
            resumed && !bound && !overrideRequested && !handoff.pending());
        if (delay >= 0) {
            main.postDelayed(retirementTick, delay);
        }
    }

    /** Shows the phone dashboard while the external display owns the game. */
    private void showDashboard() {
        if (dashboard != null) {
            return;
        }
        dashboard = new DashboardView(theme(), layoutStore, this, this::switchToPhone);
        // A new token makes Unity publish a full diagnostic snapshot for this dashboard only.
        input.dashboardActive(true);
        activity.addContentView(dashboard, new ViewGroup.LayoutParams(-1, -1));
        dashboard.requestApplyInsets();
    }

    /** Removes the phone dashboard and gives the focus back to Unity's view when the window has none left. */
    private void removeDashboard() {
        if (dashboard == null) {
            return;
        }
        boolean focused = dashboard.hasFocus();
        if (dashboard.getParent() instanceof ViewGroup) {
            ((ViewGroup) dashboard.getParent()).removeView(dashboard);
        }
        input.dashboardActive(false);
        dashboard = null;
        if (focused || activity.getCurrentFocus() == null) {
            restoreGameFocus();
        }
    }

    /**
     * Requests the focus for Unity's content view, as {@code UnityPlayerActivity.onCreate} does, so keys and touches
     * reach the game once the dashboard is gone.
     */
    private void restoreGameFocus() {
        View content = activity.findViewById(android.R.id.content);
        if (!(content instanceof ViewGroup) || ((ViewGroup) content).getChildCount() == 0) {
            return;
        }
        boolean focused = ((ViewGroup) content).getChildAt(0).requestFocus();
        Log.i(TAG, "Game view focus restored: " + focused);
    }

    /** Returns the game to the phone until its presentation display is removed, the output setting changes or the user switches back. */
    private void switchToPhone() {
        Log.i(TAG, "Show game on phone requested: bound=" + bound + " session=" + renderSession.current()
            + " epoch=" + retirement.epoch());
        Display display = monitor != null ? monitor.getDisplay() : presentationDisplay();
        phoneRequest.request(display == null ? PhoneRequest.NO_DISPLAY : display.getDisplayId());
        switchPending = PhoneRequest.NO_DISPLAY;
        reconcile();
    }

    /**
     * Moves the game from the phone back to the external display, when the switch button is still eligible; a
     * repeated click of a button that is already hidden does nothing. The handshake with Unity, the bind and its
     * failure handling are the same as for an attached display. UI thread.
     */
    private void switchToExternal() {
        Display display = presentationDisplay();
        if (switchButton == null || !phoneRequest.requested() || display == null || renderSession.current() != 0
            || routeClaimed()) {
            refreshSwitchButton();
            return;
        }
        Log.i(TAG, "Switch to external display requested: display=" + display.getDisplayId() + " session="
            + renderSession.current() + " epoch=" + retirement.epoch());
        switchButton.setEnabled(false);
        removeSwitchButton();
        phoneRequest.clear();
        switchPending = display.getDisplayId();
        routeFailure = 0;
        reconcile();
    }

    @Override
    public void onDisplayAdded(int displayId) {
        // An unrelated display, such as a virtual one, keeps the user's choice; a missed removal of its own ends it.
        phoneRequest.displayGone(displays.getDisplay(phoneRequest.displayId()) != null);
        reconcile();
    }

    @Override
    public void onDisplayRemoved(int displayId) {
        if (rejectedRateDisplay == displayId) {
            rejectedRateDisplay = -1;
            rejectedRate = 0;
        }
        phoneRequest.displayRemoved(displayId);
        if (switchPending == displayId) {
            switchPending = PhoneRequest.NO_DISPLAY;
        }
        reconcile();
    }

    @Override
    public void onDisplayChanged(int displayId) {
        // Phone brightness and refresh events do not change the external surface.
        if (monitor == null || monitor.getDisplay().getDisplayId() == displayId) {
            reconcile();
        }
    }

    /**
     * Finds the first {@link SurfaceView} in a view tree.
     *
     * @param view The root of the tree.
     * @return The view, or null.
     */
    private static SurfaceView findSurfaceView(View view) {
        if (view instanceof SurfaceView) {
            return (SurfaceView) view;
        }
        if (!(view instanceof ViewGroup)) {
            return null;
        }
        ViewGroup group = (ViewGroup) view;
        for (int index = 0; index < group.getChildCount(); index++) {
            SurfaceView found = findSurfaceView(group.getChildAt(index));
            if (found != null) {
                return found;
            }
        }
        return null;
    }

    /**
     * The owning Activity's window for {@link PhoneSurfaceReturn}. Unity's phone {@link SurfaceView} is the only one in
     * that window: the external surfaces live in the presentation window, and the dashboard holds none.
     */
    private final class PhoneSurfaces implements PhoneSurfaceReturn.Surfaces<SurfaceHolder>, SurfaceHolder.Callback {
        /** Checks the window on every layout pass while observed, or null. */
        private ViewTreeObserver.OnGlobalLayoutListener layoutWatcher;
        /** The decor view whose layouts are observed, or null. */
        private View watchedDecor;

        @Override
        public SurfaceHolder find() {
            Window window = activity.getWindow();
            if (window == null) {
                return null;
            }
            // The owning player's own view; the first SurfaceView of the window only when the player has none.
            SurfaceView view = route.phoneSurfaceView();
            if (view == null) {
                view = findSurfaceView(window.getDecorView());
            }
            if (view == null || !view.isAttachedToWindow() || view.getRootView() != window.getDecorView()) {
                return null;
            }
            return view.getHolder();
        }

        @Override
        public boolean valid(SurfaceHolder holder) {
            Surface surface = holder.getSurface();
            return surface != null && surface.isValid();
        }

        @Override
        public void addCallback(SurfaceHolder holder) {
            holder.addCallback(this);
        }

        @Override
        public void removeCallback(SurfaceHolder holder) {
            holder.removeCallback(this);
        }

        @Override
        public void watchLayouts(boolean watch) {
            if (watch) {
                Window window = activity.getWindow();
                if (layoutWatcher != null || window == null) {
                    return;
                }
                watchedDecor = window.getDecorView();
                layoutWatcher = phoneReturn::layout;
                watchedDecor.getViewTreeObserver().addOnGlobalLayoutListener(layoutWatcher);
                return;
            }
            if (layoutWatcher == null) {
                return;
            }
            ViewTreeObserver observer = watchedDecor.getViewTreeObserver();
            if (observer.isAlive()) {
                observer.removeOnGlobalLayoutListener(layoutWatcher);
            }
            layoutWatcher = null;
            watchedDecor = null;
        }

        @Override
        public void surfaceCreated(SurfaceHolder holder) {
            phoneReturn.surfaceUpdated(holder);
        }

        @Override
        public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) {
            phoneReturn.surfaceUpdated(holder);
        }

        @Override
        public void surfaceDestroyed(SurfaceHolder holder) {
            phoneReturn.surfaceDestroyed(holder);
        }
    }

    /** Logs the progress of the phone return and completes it. */
    private final class PhoneReturnLog implements PhoneSurfaceReturn.Listener {
        @Override
        public void confirming(long generation, String trigger) {
            Log.i(TAG, "Phone holder ready (" + trigger + "); confirming generation " + generation);
        }

        @Override
        public void surfaceLost(long generation) {
            Log.i(TAG, "Phone surface not ready yet; waiting (generation " + generation + ")");
        }

        @Override
        public void ready(long generation) {
            phoneReturned(generation);
        }
    }

    /** The owning player's display operations for {@link ExternalHandoff}. */
    private final class HandoffPort implements ExternalHandoff.Port {
        @Override
        public boolean submit(Object surface) {
            return route.submitSurface((Surface) surface);
        }

        @Override
        public void confirmRoute(Runnable onConfirmed) {
            route.confirmRoute(onConfirmed);
        }

        @Override
        public Object phoneHolder() {
            SurfaceView view = route.phoneSurfaceView();
            return view == null ? null : view.getHolder();
        }

        @Override
        public void watchPhone(Object holder, boolean watch) {
            if (watch) {
                ((SurfaceHolder) holder).addCallback(phoneWatch);
            }
            else {
                ((SurfaceHolder) holder).removeCallback(phoneWatch);
            }
        }

        @Override
        public String commit() {
            return route.commitSurface();
        }

        @Override
        public Object validPhoneSurface() {
            SurfaceHolder holder = phoneSurfaces.find();
            return holder != null && phoneSurfaces.valid(holder) ? holder.getSurface() : null;
        }

        @Override
        public boolean rebindPhone(Object phoneSurface) {
            return route.rebindPhone((Surface) phoneSurface);
        }
    }

    /**
     * Releases a former Unity surface and its child layer.
     *
     * @param surface The surface, or null.
     * @param layer The child layer, or null.
     */
    private static void releaseLayer(Surface surface, SurfaceControl layer) {
        if (surface != null) {
            surface.release();
        }
        if (layer == null) {
            return;
        }
        try (SurfaceControl.Transaction transaction = new SurfaceControl.Transaction()) {
            if (layer.isValid()) {
                transaction.reparent(layer, null).apply();
            }
        }
        catch (RuntimeException error) {
            Log.w(TAG, "External layer already disconnected", error);
        }
        finally {
            layer.release();
        }
    }

    /** The external window that owns the portrait game surface. */
    private final class Monitor extends Presentation implements TextureView.SurfaceTextureListener, SurfaceHolder.Callback2 {
        /** The content root. */
        private FrameLayout root;
        /** The compatibility route, or null. */
        private TextureView texture;
        /** The direct route's unrotated anchor, or null. */
        private SurfaceView anchor;
        /** The direct route's child layer that receives Unity buffers, or null. */
        private SurfaceControl gameLayer;
        /** {@code SurfaceControl.Transaction.setMatrix}, resolved once per layer. */
        private Method layerMatrix;
        /** {@code SurfaceControl.Transaction.setPosition}, resolved once per layer. */
        private Method layerPosition;
        /** Whether the direct SurfaceControl route is used. */
        private boolean direct = Build.VERSION.SDK_INT >= 29;
        /** Whether a fallback to the TextureView route is pending. */
        private boolean fallbackPending;
        /** The surface handed to Unity, or null. */
        private Surface unitySurface;
        /** Whether the first texture update was logged. */
        private boolean firstTextureUpdate;
        /** True after this window was retired while Unity may still reference its surface. */
        private boolean retained;
        /** A texture buffer kept past its view's destruction until Unity detaches. */
        private SurfaceTexture heldTexture;
        /** The bind attempts made so far. */
        private int bindAttempts;
        /** Retries handing the surface to a starting player. */
        private final Runnable bindRetry = this::attachUnity;
        /** Waits for Unity's first buffer on this window's submitted surface. */
        private final FirstFrameProbe frameProbe = new FirstFrameProbe(new FrameCopies());
        /** The submission whose copy failure was logged, or {@link ExternalHandoff#NONE}. */
        private long loggedCopyFailure = ExternalHandoff.NONE;
        /** The one-pixel destination of the surface copies, or null before the first one. */
        private Bitmap probeBitmap;
        /** The applied surface width. */
        private int appliedWidth;
        /** The applied surface height. */
        private int appliedHeight;
        /** Unity's render width. */
        private int sourceWidth = DisplayGeometry.BUFFER_WIDTH;
        /** Unity's render height. */
        private int sourceHeight = DisplayGeometry.BUFFER_HEIGHT;
        /** The applied render width. */
        private int appliedSourceWidth;
        /** The applied render height. */
        private int appliedSourceHeight;
        /** The anchor surface width. */
        private int anchorWidth;
        /** The anchor surface height. */
        private int anchorHeight;
        /** Whether Unity confirmed its render size. */
        private boolean sourceMeasured;
        /** The applied rotation direction. */
        private boolean appliedReverse;
        /** The frame rate requested from the surface. */
        private float requestedRate = Float.NaN;
        /** The frame rate whose display mode was requested, or -1. */
        private int modeRequest = -1;
        /** Checks that a requested display mode was applied, or null. */
        private Runnable modeCheck;
        /** The last logged geometry. */
        private String lastGeometry = "";
        /** Keeps the window fullscreen. */
        private ExternalDisplayWindow fullscreen;
        /** The fade of this window when the game arrives on it. */
        final TransitionFade fade = new TransitionFade(TransitionEffects.animator(), TransitionEffects.timer(main));

        /**
         * Creates the window.
         *
         * @param display The presentation display.
         */
        Monitor(Display display) {
            super(activity, display, android.R.style.Theme_Material_NoActionBar_Fullscreen);
        }

        @Override
        protected void onCreate(Bundle bundle) {
            super.onCreate(bundle);
            requestWindowFeature(Window.FEATURE_NO_TITLE);
            Window window = getWindow();
            window.setBackgroundDrawableResource(android.R.color.black);
            window.setGravity(Gravity.CENTER);
            window.getDecorView().setPadding(0, 0, 0, 0);
            // Acceleration must be requested before content attaches: a TextureView draws nothing without it.
            window.addFlags(WindowManager.LayoutParams.FLAG_HARDWARE_ACCELERATED
                | WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON
                | WindowManager.LayoutParams.FLAG_FULLSCREEN
                | WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE);
            root = new FrameLayout(getContext());
            root.setBackgroundColor(Color.BLACK);
            fullscreen = new ExternalDisplayWindow(window, root);
            if (direct) {
                // Android owns the unrotated anchor. Only the child layer receives Unity buffers, bypassing
                // TextureView and the UI render thread.
                anchor = new SurfaceView(getContext());
                anchor.setZOrderOnTop(true);
                anchor.getHolder().addCallback(this);
                root.addView(anchor, new FrameLayout.LayoutParams(-1, -1));
            }
            else {
                installTexture();
            }
            root.addOnLayoutChangeListener((v, l, t, r, b, ol, ot, or, ob) -> rotate());
            setContentView(root);
            window.setLayout(-1, -1);
            applyMode(false);
            rotate();
        }

        @Override
        protected void onStart() {
            super.onStart();
            fullscreen.start();
        }

        @Override
        public void onAttachedToWindow() {
            super.onAttachedToWindow();
            refreshFullscreen();
        }

        @Override
        public void onWindowFocusChanged(boolean focused) {
            super.onWindowFocusChanged(focused);
            if (focused) {
                refreshFullscreen();
            }
        }

        @Override
        protected void onStop() {
            if (fullscreen != null) {
                fullscreen.stop();
            }
            super.onStop();
        }

        /** Re-requests the fullscreen window state. */
        void refreshFullscreen() {
            if (fullscreen != null) {
                fullscreen.schedule();
            }
        }

        /**
         * Converts a display mode.
         *
         * @param mode The Android mode.
         * @return The testable mode.
         */
        private OutputMode.Mode mode(Display.Mode mode) {
            return new OutputMode.Mode(mode.getModeId(), mode.getPhysicalWidth(), mode.getPhysicalHeight(), mode.getRefreshRate());
        }

        /**
         * Returns the modes this window's display supports.
         *
         * @return The supported modes.
         */
        private OutputMode.Mode[] supportedModes() {
            Display.Mode[] supported = getDisplay().getSupportedModes();
            OutputMode.Mode[] modes = new OutputMode.Mode[supported.length];
            for (int i = 0; i < supported.length; i++) {
                modes[i] = mode(supported[i]);
            }
            return modes;
        }

        /**
         * Finds the display mode for a refresh rate, or the closest rate the display supplies.
         *
         * @param rate The refresh rate.
         * @return The mode, or null.
         */
        private OutputMode.Mode findMode(int rate) {
            return OutputMode.select(mode(getDisplay().getMode()), supportedModes(), rate);
        }

        /**
         * Finds the display mode of another rate after the display did not apply a refresh rate.
         *
         * @param rate The refresh rate that was not applied.
         * @return The mode, or null.
         */
        private OutputMode.Mode findFallbackMode(int rate) {
            return OutputMode.fallback(mode(getDisplay().getMode()), supportedModes(), rate);
        }

        /**
         * Requests a display mode for this window.
         *
         * @param mode The mode.
         */
        private void setMode(OutputMode.Mode mode) {
            WindowManager.LayoutParams attributes = getWindow().getAttributes();
            if (attributes.preferredDisplayModeId == mode.id && Float.compare(attributes.preferredRefreshRate, mode.rate) == 0) {
                return;
            }
            attributes.preferredDisplayModeId = mode.id;
            attributes.preferredRefreshRate = mode.rate;
            getWindow().setAttributes(attributes);
            Log.i(TAG, "External mode requested: " + mode.width + "x" + mode.height + " @ " + mode.rate + " Hz");
        }

        /**
         * Requests the display mode of the game frame rate. When the display cannot supply that rate, or did not apply
         * it, the closest rate it supplies is requested instead, preferring a lower one.
         *
         * @param force Whether to request again when the frame rate did not change.
         */
        void applyMode(boolean force) {
            int requested = frameRate;
            if (!force && modeRequest == requested) {
                return;
            }
            modeRequest = requested;
            if (modeCheck != null) {
                main.removeCallbacks(modeCheck);
            }
            int displayId = getDisplay().getDisplayId();
            boolean rejected = rejectedRateDisplay == displayId && rejectedRate == requested;
            OutputMode.Mode chosen = rejected ? findFallbackMode(requested) : findMode(requested);
            if (chosen == null) {
                Log.w(TAG, "No external mode supports " + requested + " Hz");
            }
            else {
                setMode(chosen);
            }
            OutputMode.Mode asked = chosen;
            modeCheck = () -> {
                if (monitor != this || !lifecycle.live() || !resumed) {
                    return;
                }
                float actual = getDisplay().getRefreshRate();
                if (asked != null && !OutputMode.matches(actual, Math.round(asked.rate))) {
                    Log.i(TAG, "External mode not applied: requested=" + asked.rate + " actual=" + actual);
                    int id = getDisplay().getDisplayId();
                    boolean exact = OutputMode.matches(asked.rate, requested);
                    if (exact && !(rejectedRateDisplay == id && rejectedRate == requested)) {
                        rejectedRateDisplay = id;
                        rejectedRate = requested;
                        OutputMode.Mode fallback = findFallbackMode(requested);
                        if (fallback != null) {
                            setMode(fallback);
                        }
                    }
                }
                rotate();
            };
            main.postDelayed(modeCheck, MODE_CHECK_MS);
        }

        /** Installs the TextureView compatibility route. */
        private void installTexture() {
            texture = new TextureView(getContext());
            texture.setOpaque(true);
            texture.setSurfaceTextureListener(this);
            root.addView(texture, new FrameLayout.LayoutParams(-1, -1));
            texture.addOnLayoutChangeListener((v, l, t, r, b, ol, ot, or, ob) -> rotate());
        }

        /**
         * Accepts Unity's confirmed render size.
         *
         * @param width The render width.
         * @param height The render height.
         */
        void renderSize(int width, int height) {
            if (sourceMeasured && sourceWidth == width && sourceHeight == height) {
                return;
            }
            sourceWidth = width;
            sourceHeight = height;
            sourceMeasured = true;
            Log.i(TAG, "Unity render size confirmed: " + width + "x" + height + " session=" + renderSession.current());
            rotate();
        }

        /** Applies the portrait-to-landscape transform for the current rotation. */
        void rotate() {
            if (monitor != this || root == null || root.getWidth() <= 0 || root.getHeight() <= 0) {
                return;
            }
            boolean reverse = rotation == 270;
            // Child layers use the SurfaceView surface's pixels, not View pixels; these differ under Android
            // compatibility or display scaling.
            int width;
            int height;
            if (direct) {
                width = anchorWidth > 0 ? anchorWidth : root.getWidth();
                height = anchorHeight > 0 ? anchorHeight : root.getHeight();
            }
            else {
                width = texture == null ? 0 : texture.getWidth();
                height = texture == null ? 0 : texture.getHeight();
            }
            if (width <= 0 || height <= 0) {
                return;
            }
            boolean geometryChanged = appliedWidth != width || appliedHeight != height || appliedReverse != reverse
                || appliedSourceWidth != sourceWidth || appliedSourceHeight != sourceHeight;
            if (direct) {
                if (gameLayer == null || !gameLayer.isValid() || fallbackPending) {
                    return;
                }
                if (geometryChanged) {
                    float[] m = DisplayGeometry.surfaceMatrix(width, height, sourceWidth, sourceHeight, reverse);
                    try (SurfaceControl.Transaction transaction = new SurfaceControl.Transaction()) {
                        // Only changed geometry needs a compositor transaction.
                        layerMatrix.invoke(transaction, gameLayer, m[0], m[3], m[1], m[4]);
                        layerPosition.invoke(transaction, gameLayer, m[2], m[5]);
                        transaction.setLayer(gameLayer, 1).setVisibility(gameLayer, true).apply();
                    }
                    catch (ReflectiveOperationException | RuntimeException error) {
                        fallbackToTexture(error);
                        return;
                    }
                }
            }
            else if (geometryChanged) {
                Matrix matrix = new Matrix();
                matrix.setValues(DisplayGeometry.textureMatrix(width, height, reverse));
                texture.setTransform(matrix);
            }
            appliedWidth = width;
            appliedHeight = height;
            appliedReverse = reverse;
            appliedSourceWidth = sourceWidth;
            appliedSourceHeight = sourceHeight;
            requestFrameRate();
            String geometry = sourceWidth + "x" + sourceHeight + " -> " + root.getWidth() + "x" + root.getHeight()
                + " " + DisplayGeometry.angle(reverse) + " deg " + Math.round(getDisplay().getMode().getRefreshRate()) + " Hz"
                + (direct ? " SurfaceControl direct" : " TextureView compatibility")
                + " surface=" + width + "x" + height + " " + fullscreen.diagnostics();
            if (!lastGeometry.equals(geometry)) {
                lastGeometry = geometry;
                Log.i(TAG, geometry);
            }
        }

        /** Asks the external surface for the display's refresh rate on API 30 and later. */
        private void requestFrameRate() {
            if (Build.VERSION.SDK_INT < 30 || unitySurface == null || !unitySurface.isValid()) {
                return;
            }
            float rate = getDisplay().getRefreshRate();
            if (Float.compare(rate, requestedRate) == 0) {
                return;
            }
            try {
                unitySurface.setFrameRate(rate, Surface.FRAME_RATE_COMPATIBILITY_DEFAULT);
                requestedRate = rate;
            }
            catch (RuntimeException error) {
                Log.w(TAG, "Display frame-rate hint unavailable", error);
            }
        }

        @Override
        public void surfaceCreated(SurfaceHolder holder) {
            if (monitor != this || !resumed || !lifecycle.live() || !direct) {
                return;
            }
            try {
                anchorWidth = holder.getSurfaceFrame().width();
                anchorHeight = holder.getSurfaceFrame().height();
                layerMatrix = SurfaceControl.Transaction.class.getMethod("setMatrix", SurfaceControl.class,
                    float.class, float.class, float.class, float.class);
                layerPosition = SurfaceControl.Transaction.class.getMethod("setPosition", SurfaceControl.class,
                    float.class, float.class);
                SurfaceControl.Builder builder = new SurfaceControl.Builder()
                    .setName("MajdataPlay External Display")
                    .setParent(anchor.getSurfaceControl())
                    .setBufferSize(DisplayGeometry.BUFFER_WIDTH, DisplayGeometry.BUFFER_HEIGHT)
                    .setOpaque(true);
                // setHidden is API 33 and absent from compileSdk 30; below API 33 this falls back to TextureView.
                SurfaceControl.Builder.class.getMethod("setHidden", boolean.class).invoke(builder, true);
                gameLayer = builder.build();
                unitySurface = new Surface(gameLayer);
                rotate();
                if (fallbackPending) {
                    return;
                }
                attachUnity();
            }
            catch (ReflectiveOperationException | RuntimeException | LinkageError error) {
                fallbackToTexture(error);
            }
        }

        /**
         * Replaces the direct route with the TextureView route.
         *
         * @param error The failure of the direct route.
         */
        private void fallbackToTexture(Throwable error) {
            if (fallbackPending || monitor != this || !lifecycle.live()) {
                return;
            }
            fallbackPending = true;
            Log.w(TAG, "Direct surface unavailable; using TextureView", error);
            // Replace after the current SurfaceHolder or layout callback returns.
            main.post(() -> {
                if (monitor != this || !lifecycle.live()) {
                    return;
                }
                try {
                    fade.cancel();
                    stopFrameProbe();
                    // A submitted direct surface is rolled back while the phone view stays attached.
                    int referenced = restore();
                    direct = false;
                    anchor.getHolder().removeCallback(this);
                    if (referenced != UNREFERENCED) {
                        // Unity may still draw into the direct layer; keep it until the detach is confirmed.
                        Surface former = unitySurface;
                        SurfaceControl layer = gameLayer;
                        unitySurface = null;
                        gameLayer = null;
                        retire(() -> releaseLayer(former, layer), referenced);
                    }
                    releaseSurface();
                    root.removeView(anchor);
                    anchor = null;
                    installTexture();
                    applyMode(true);
                }
                catch (RuntimeException failure) {
                    Log.e(TAG, "External fallback failed", failure);
                    routeFailure = ControllerStatus.DISPLAY_ROUTE_FAILED;
                    closeMonitor();
                    updateStatus(presentationDisplay());
                }
            });
        }

        @Override
        public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) {
            anchorWidth = width;
            anchorHeight = height;
            rotate();
        }

        @Override
        public void surfaceRedrawNeeded(SurfaceHolder holder) {
            if (monitor != this || !lifecycle.live() || !holder.getSurface().isValid()) {
                return;
            }
            // A black buffer completes window relayout without a per-frame UI copy.
            Canvas canvas = null;
            try {
                canvas = holder.lockCanvas();
                if (canvas != null) {
                    canvas.drawColor(Color.BLACK);
                }
            }
            finally {
                if (canvas != null) {
                    holder.unlockCanvasAndPost(canvas);
                }
            }
        }

        @Override
        public void surfaceDestroyed(SurfaceHolder holder) {
            // The effect layer is a child of this anchor.
            fade.cancel();
            if (monitor == this) {
                closeMonitor();
                main.post(ExternalDisplayController.this::reconcile);
            }
            // The child layer outlives its anchor; a retained one is released after Unity detaches.
            if (!retained) {
                releaseSurface();
            }
        }

        /**
         * Hands a texture buffer to Unity.
         *
         * @param buffer The texture buffer.
         */
        private void attachTexture(SurfaceTexture buffer) {
            if (monitor != this || !resumed || !lifecycle.live()) {
                return;
            }
            // TextureView resets its default to landscape bounds on resize.
            buffer.setDefaultBufferSize(DisplayGeometry.BUFFER_WIDTH, DisplayGeometry.BUFFER_HEIGHT);
            rotate();
            // Geometry changes must not recreate Unity's EGL surface.
            if (unitySurface != null) {
                return;
            }
            try {
                unitySurface = new Surface(buffer);
                requestFrameRate();
            }
            catch (RuntimeException error) {
                Log.e(TAG, "Texture output failed", error);
                routeFailure = ControllerStatus.DISPLAY_ROUTE_FAILED;
                closeMonitor();
                updateStatus(presentationDisplay());
                return;
            }
            attachUnity();
        }

        /**
         * Submits this window's surface to Unity while the phone view stays attached, see {@link ExternalHandoff}. A
         * cold-booted player may not be initialized while the monitor is already attached, so this keeps retrying while
         * this window stays current. A submission that is still outstanding is not repeated.
         */
        private void attachUnity() {
            main.removeCallbacks(bindRetry);
            if (monitor != this || !lifecycle.live() || !resumed || bound || handoff.pending()
                || (direct && fallbackPending) || unitySurface == null || !unitySurface.isValid()) {
                return;
            }
            try {
                long ticket = submit(unitySurface);
                if (ticket != ExternalHandoff.NONE) {
                    bindAttempts = 0;
                    Log.i(TAG, "Unity surface submitted to " + (direct ? "direct portrait surface" : "fallback portrait texture")
                        + " 1080x1920 (ticket " + ticket + "); phone view kept until the route and first frame are confirmed");
                    awaitFirstFrame(ticket);
                    return;
                }
            }
            catch (RuntimeException error) {
                if (direct) {
                    fallbackToTexture(error);
                }
                else {
                    Log.e(TAG, "Texture output failed", error);
                    routeFailure = ControllerStatus.DISPLAY_ROUTE_FAILED;
                    closeMonitor();
                    updateStatus(presentationDisplay());
                }
                return;
            }
            if (++bindAttempts >= BIND_ATTEMPTS) {
                Log.e(TAG, "Unity never became ready for the external surface");
                routeFailure = ControllerStatus.DISPLAY_ROUTE_FAILED;
                closeMonitor();
                updateStatus(presentationDisplay());
                return;
            }
            if (bindAttempts == 1) {
                Log.i(TAG, "Unity not initialized yet; retrying the external attach");
            }
            main.postDelayed(bindRetry, BIND_RETRY_MS);
        }

        /**
         * Waits for Unity's first buffer on this window's freshly submitted surface, on either route: only a successful
         * one-pixel copy of that surface's queued buffer acknowledges the submission, see {@link FirstFrameProbe}. The
         * black anchor and the transition layer are separate surfaces, so only Unity's own buffer counts.
         *
         * @param ticket The submission.
         */
        private void awaitFirstFrame(long ticket) {
            loggedCopyFailure = ExternalHandoff.NONE;
            frameProbe.await(ticket);
        }

        /** Stops waiting for Unity's first buffer; a copy still in flight is ignored. */
        private void stopFrameProbe() {
            frameProbe.stop();
        }

        /** Copies this window's submitted surface for {@link FirstFrameProbe}. */
        private final class FrameCopies implements FirstFrameProbe.Port {
            @Override
            public boolean current(long ticket) {
                Surface surface = unitySurface;
                return ticket == handoff.ticket() && monitor == Monitor.this && !(direct && fallbackPending)
                    && surface != null && surface.isValid();
            }

            @Override
            public void copy(long ticket) {
                if (probeBitmap == null) {
                    probeBitmap = Bitmap.createBitmap(1, 1, Bitmap.Config.ARGB_8888);
                }
                PixelCopy.request(unitySurface, probeBitmap, result -> copied(ticket, result), main);
            }

            /**
             * Hands the result of a copy to the probe.
             *
             * @param ticket The submission the copy was requested for.
             * @param result The {@link PixelCopy} result.
             */
            private void copied(long ticket, int result) {
                FirstFrameProbe.Copy outcome;
                if (result == PixelCopy.SUCCESS) {
                    outcome = FirstFrameProbe.Copy.COPIED;
                }
                else if (result == PixelCopy.ERROR_SOURCE_NO_DATA) {
                    outcome = FirstFrameProbe.Copy.NO_DATA;
                }
                else {
                    outcome = FirstFrameProbe.Copy.FAILED;
                    if (loggedCopyFailure != ticket) {
                        loggedCopyFailure = ticket;
                        Log.w(TAG, "External surface copy failed: " + result + " (ticket " + ticket + ")");
                    }
                }
                frameProbe.copied(ticket, outcome);
            }

            @Override
            public void schedule(Runnable task, long delayMs) {
                main.postDelayed(task, delayMs);
            }

            @Override
            public void cancel(Runnable task) {
                main.removeCallbacks(task);
            }

            @Override
            public void presented(long ticket) {
                Log.i(TAG, "First external game frame presented (" + (direct ? "direct surface" : "fallback texture")
                    + ", ticket " + ticket + ")");
                handoff.framePresented(ticket);
            }

            @Override
            public boolean failed(long ticket, Throwable error) {
                if (direct) {
                    fallbackToTexture(error);
                    return false;
                }
                // The fallback has no other route: the phone view stays attached until a copy succeeds or the hand-off
                // times out and rolls back.
                return true;
            }
        }

        /** Follows the commit of this window's surface: the game now owns this window. */
        void committed() {
            stopFrameProbe();
            bindAttempts = 0;
            playFade();
        }

        /**
         * Plays the arrival fade over this window: a layer above the game layer on the direct route, whose anchor sits
         * above the window, otherwise a drawable in the window's overlay. Skipped when animations are off or the window
         * has no usable size.
         */
        private void playFade() {
            boolean played = fade.play(TransitionEffects.enabled(), () -> direct
                ? TransitionEffects.layer(anchor == null ? null : anchor.getSurfaceControl(), anchorWidth, anchorHeight)
                : TransitionEffects.overlay(root));
            if (played) {
                Log.i(TAG, "External display transition started");
            }
        }

        /** Marks this window as retired: its surfaces stay valid until {@link #finishRetirement()}. */
        void retain() {
            retained = true;
            main.removeCallbacks(bindRetry);
            stopFrameProbe();
        }

        /** Releases Unity's former surface and closes this window once Unity no longer renders into it. */
        void finishRetirement() {
            retained = false;
            fade.cancel();
            main.removeCallbacks(bindRetry);
            stopFrameProbe();
            releaseSurface();
            if (heldTexture != null) {
                heldTexture.release();
                heldTexture = null;
            }
            dismiss();
        }

        @Override
        public void onSurfaceTextureAvailable(SurfaceTexture buffer, int width, int height) {
            attachTexture(buffer);
        }

        @Override
        public void onSurfaceTextureSizeChanged(SurfaceTexture buffer, int width, int height) {
            attachTexture(buffer);
        }

        @Override
        public boolean onSurfaceTextureDestroyed(SurfaceTexture buffer) {
            if (monitor == this) {
                closeMonitor();
                main.post(ExternalDisplayController.this::reconcile);
            }
            // Returning false keeps the buffer valid for Unity; finishRetirement() releases it.
            if (retained) {
                heldTexture = buffer;
                return false;
            }
            releaseSurface();
            return true;
        }

        /** Releases the surface handed to Unity and resets the applied geometry. */
        void releaseSurface() {
            if (modeCheck != null) {
                main.removeCallbacks(modeCheck);
                modeCheck = null;
            }
            appliedWidth = 0;
            appliedHeight = 0;
            appliedSourceWidth = 0;
            appliedSourceHeight = 0;
            anchorWidth = 0;
            anchorHeight = 0;
            sourceMeasured = false;
            sourceWidth = DisplayGeometry.BUFFER_WIDTH;
            sourceHeight = DisplayGeometry.BUFFER_HEIGHT;
            requestedRate = Float.NaN;
            releaseLayer(unitySurface, gameLayer);
            unitySurface = null;
            gameLayer = null;
        }

        @Override
        public void onSurfaceTextureUpdated(SurfaceTexture buffer) {
            if (!firstTextureUpdate) {
                firstTextureUpdate = true;
                Log.i(TAG, "First external texture update");
            }
            // Android also calls this after a resize or a visibility change without a new producer buffer, so an
            // update only copies the submitted surface earlier; only that copy acknowledges the submission.
            if (!direct && monitor == this) {
                frameProbe.hint();
            }
        }
    }
}
