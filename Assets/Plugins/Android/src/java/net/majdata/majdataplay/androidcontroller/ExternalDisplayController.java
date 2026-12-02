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
import android.view.Display;
import android.view.Gravity;
import android.view.Surface;
import android.view.SurfaceControl;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.TextureView;
import android.view.View;
import android.view.ViewGroup;
import android.view.ViewTreeObserver;
import android.view.Window;
import android.view.WindowManager;
import android.widget.FrameLayout;
import android.widget.TextView;

import java.lang.reflect.Method;
import java.util.function.BooleanSupplier;

import net.majdata.majdataplay.SurfaceRefreshRate;
import net.majdata.majdataplay.androidcontroller.dashboard.R;

/**
 * Routes Unity's primary output (display 0) to an attached presentation display and shows the phone dashboard while
 * the external display owns the game. No PixelCopy, projection or Vulkan hooks: the external window hands its own
 * portrait 1080×1920 surface to the owning player, through a direct {@link SurfaceControl} child layer where available
 * or a {@link TextureView} otherwise. A former surface stays valid until the owning player acknowledges the route
 * change through its {@link PlayerFence}, or until the owning Activity's engine shut down.
 *
 * <p>A detected presentation display is only offered to Unity ({@link #pendingCandidate()}); the window opens after
 * Unity suspended phone scaling and authorized it ({@link #authorize(long)}), see {@link DisplayHandshake}. A live stop
 * ({@link #stop}) keeps processing the owning player's acknowledgements until the retired surfaces are released, while
 * {@link #destroy()} leaves them to {@link #finishDestroy()} after the engine shut down, see {@link RouteLifecycle}.
 *
 * <p>An accepted detach is issued exactly once ({@link SurfaceRetirement}). The render session then reads
 * {@link RenderSession#RETURNING} until {@link PhoneSurfaceReturn} confirmed that the owning player renders into its
 * phone surface again, and only then {@link RenderSession#NONE}. Logcat tag {@value #TAG} traces every step.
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
    /** Starts one more phone confirmation while one stays unanswered. */
    private final Runnable phoneReturnRetry = this::retryPhoneReturn;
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
    /** Whether the user returned the game to the phone until the display or settings change. */
    private boolean phoneRequested;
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
        retirement = new SurfaceRetirement(this::detachSurface, this::confirmRoute,
            error -> Log.e(TAG, "External surface retirement failed", error));
        lifecycle = new RouteLifecycle(retirement);
        phoneReturn = new PhoneSurfaceReturn<>(new PhoneSurfaces(), this::confirmPhone, new PhoneReturnLog());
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
            phoneRequested = false;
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
     * Follows the owning Activity's resumed state. UI thread.
     *
     * @param value Whether the Activity is resumed.
     */
    void resume(boolean value) {
        resumed = value;
        reconcile();
        if (value && phoneReturn.waiting()) {
            // A fence started while the player was paused may only run now; a destroyed surface reports its return.
            phoneReturn.retry();
        }
    }

    /** Re-applies text and dimensions after a configuration change. UI thread. */
    void configurationChanged() {
        if (dashboard != null) {
            removeDashboard();
            theme = null;
            showDashboard();
        }
        refreshBanner();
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
     * @return True from the surface request until the detach of that surface was issued.
     */
    boolean routeClaimed() {
        return overrideRequested || bound;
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
     * Releases the surfaces Unity stopped using once the owning player applied {@code epoch}. UI thread.
     *
     * @param epoch The acknowledged route epoch.
     */
    private void routeApplied(long epoch) {
        int released = lifecycle.acknowledge(epoch, SystemClock.uptimeMillis());
        Log.i(TAG, "Route fence acknowledged (epoch " + epoch + "); released " + released + " surface(s)");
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
        lifecycle.settle(SystemClock.uptimeMillis());
    }

    /** Stops following displays, withdraws Unity's candidate, closes the window and removes the phone UI. */
    private void shutDownRoute() {
        displays.unregisterDisplayListener(this);
        handshake.clear();
        closeMonitor();
        removeDashboard();
        removeBanner();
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
        boolean wanted = output && resumed && blocked == 0 && !phoneRequested && display != null;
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
        refreshBanner();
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
     * Hands an external surface to Unity's primary window.
     *
     * @param surface The external surface.
     * @return False while Unity's native player is not initialized yet; the caller retries.
     */
    private boolean bind(Surface surface) {
        // A new surface request supersedes a detach Unity refused earlier.
        retirement.replacementRequested();
        // Unity records the override even when it cannot apply it yet; restore() must clear it.
        overrideRequested = true;
        if (!route.displaySurface(surface)) {
            return false;
        }
        retirement.routeChanged(SystemClock.uptimeMillis());
        bound = true;
        if (phoneReturn.waiting()) {
            // The new external surface owns the output; the phone surface is no longer awaited.
            Log.i(TAG, "External surface bound while returning to the phone; phone confirmation cancelled");
            endPhoneReturn();
        }
        renderSession.bound();
        active = true;
        // The render session now tells Unity about the route; publish it before the candidate disappears.
        handshake.bound();
        showDashboard();
        updateStatus(presentationDisplay());
        return true;
    }

    /**
     * Moves Unity's output back to the phone.
     *
     * @return True when Unity may still render into the external surface until it acknowledges the detach.
     */
    private boolean restore() {
        boolean referenced = bound;
        bound = false;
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
            Log.i(TAG, "Display session -> " + RenderSession.RETURNING + " (returning to the phone)");
            phoneReturn.begin();
        }
        return queued;
    }

    /**
     * Confirms the phone surface on the owning player, through the same fence as a route change, and schedules a retry
     * in case the confirmation stays unanswered. UI thread.
     *
     * @param onConfirmed Runs on the UI thread after the owning player's Looper ran every queued message.
     */
    private void confirmPhone(Runnable onConfirmed) {
        main.removeCallbacks(phoneReturnRetry);
        main.postDelayed(phoneReturnRetry, SurfaceRetirement.ACK_TIMEOUT_MS);
        route.confirmRoute(() -> {
            if (lifecycle.retiring()) {
                onConfirmed.run();
            }
        });
    }

    /** Starts one more phone confirmation while the last one stays unanswered and the player runs. UI thread. */
    private void retryPhoneReturn() {
        if (!phoneReturn.waiting() || !lifecycle.retiring() || activity.isFinishing() || activity.isDestroyed()) {
            return;
        }
        if (!resumed) {
            // The paused player runs no fence; resume(true) retries.
            return;
        }
        Log.i(TAG, "Phone surface confirmation unanswered after " + SurfaceRetirement.ACK_TIMEOUT_MS + " ms; retrying");
        phoneReturn.retry();
    }

    /**
     * Hands the output to the phone once the owning player confirmed its phone surface: the render session moves from
     * {@link RenderSession#RETURNING} to zero. UI thread.
     *
     * @param generation The confirmed generation, for diagnostics.
     */
    private void phoneReturned(long generation) {
        main.removeCallbacks(phoneReturnRetry);
        if (renderSession.phoneReady()) {
            Log.i(TAG, "Display session " + RenderSession.RETURNING + " -> 0: phone surface confirmed (generation "
                + generation + ")");
        }
        finishStopIfReturned();
    }

    /** Ends a phone return without confirming it, removing its callbacks and its retry. UI thread. */
    private void endPhoneReturn() {
        main.removeCallbacks(phoneReturnRetry);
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
        // A bind still in progress is abandoned, so Unity stops waiting for it.
        handshake.closed();
        // Detach Unity's producer before releasing either consumer route.
        boolean referenced = restore();
        if (old == null) {
            return;
        }
        // Keep the window and its surface until Unity provably stopped rendering into them. During destruction the
        // engine still runs, so finishDestroy() releases them after it has shut down.
        if (referenced) {
            old.retain();
            retire(old::finishRetirement);
        }
        else {
            old.finishRetirement();
        }
    }

    /**
     * Keeps a former surface until Unity acknowledges a later route of this display, or the engine shuts down.
     *
     * @param release Releases the surface.
     */
    private void retire(Runnable release) {
        retirement.retire(release);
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
        long delay = lifecycle.tick(SystemClock.uptimeMillis(), resumed && !bound && !overrideRequested);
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

    /** Returns the game to the phone until the presentation display or the output setting changes. */
    private void switchToPhone() {
        Log.i(TAG, "Show game on phone requested: bound=" + bound + " session=" + renderSession.current()
            + " epoch=" + retirement.epoch());
        phoneRequested = true;
        reconcile();
    }

    @Override
    public void onDisplayAdded(int displayId) {
        phoneRequested = false;
        reconcile();
    }

    @Override
    public void onDisplayRemoved(int displayId) {
        if (rejectedRateDisplay == displayId) {
            rejectedRateDisplay = -1;
            rejectedRate = 0;
        }
        phoneRequested = false;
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
            SurfaceView view = window == null ? null : findSurfaceView(window.getDecorView());
            return view == null || !view.isAttachedToWindow() ? null : view.getHolder();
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
        /** Whether the first frame was logged. */
        private boolean firstFrame;
        /** True after this window was retired while Unity may still reference its surface. */
        private boolean retained;
        /** A texture buffer kept past its view's destruction until Unity detaches. */
        private SurfaceTexture heldTexture;
        /** The bind attempts made so far. */
        private int bindAttempts;
        /** Retries handing the surface to a starting player. */
        private final Runnable bindRetry = this::attachUnity;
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
                    boolean referenced = restore();
                    direct = false;
                    anchor.getHolder().removeCallback(this);
                    if (referenced) {
                        // Unity may still draw into the direct layer; keep it until the detach is confirmed.
                        Surface former = unitySurface;
                        SurfaceControl layer = gameLayer;
                        unitySurface = null;
                        gameLayer = null;
                        retire(() -> releaseLayer(former, layer));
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
         * Hands this window's surface to Unity. A cold-booted player may not be initialized while the monitor is already
         * attached, so this keeps retrying while this window stays current.
         */
        private void attachUnity() {
            main.removeCallbacks(bindRetry);
            if (monitor != this || !lifecycle.live() || !resumed || bound || (direct && fallbackPending)
                || unitySurface == null || !unitySurface.isValid()) {
                return;
            }
            try {
                if (bind(unitySurface)) {
                    bindAttempts = 0;
                    Log.i(TAG, "Unity attached to " + (direct ? "direct portrait surface" : "fallback portrait texture") + " 1080x1920");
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

        /** Marks this window as retired: its surfaces stay valid until {@link #finishRetirement()}. */
        void retain() {
            retained = true;
            main.removeCallbacks(bindRetry);
        }

        /** Releases Unity's former surface and closes this window once Unity no longer renders into it. */
        void finishRetirement() {
            retained = false;
            main.removeCallbacks(bindRetry);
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
            if (!firstFrame) {
                firstFrame = true;
                Log.i(TAG, "First external game frame presented");
            }
        }
    }
}
