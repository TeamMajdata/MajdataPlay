package net.majdata.majdataplay.androidcontroller;

import android.app.Activity;
import android.app.Application;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;
import android.view.KeyEvent;
import android.view.Surface;
import android.view.SurfaceView;
import android.view.View;
import android.widget.FrameLayout;

import com.unity3d.player.UnityPlayer;
import com.unity3d.player.UnityPlayerForActivityOrService;

import java.util.function.Consumer;

import net.majdata.majdataplay.MajdataPlayActivity;

/**
 * The Android USB controller session owned by one {@link MajdataPlayActivity}. The Activity holds no session while
 * the feature is off and then behaves exactly like the stock Activity. A session exists only after Unity enabled the
 * feature through {@link AndroidControllerBridge#setEnabled(boolean, String)}.
 */
public final class AndroidControllerActivityDelegate {
    /** The log tag of the session lifecycle. */
    private static final String TAG = "AndroidController";
    /**
     * The live session and the detached sessions whose retired external surfaces still wait. A session stopped while
     * its Activity keeps running leaves once its player acknowledged the detach; a session of a destroyed Activity
     * leaves after that Activity's {@code super.onDestroy()} shut its engine down. Changed on the UI thread; Unity
     * reads their display state.
     */
    private static final ControllerSessions<AndroidControllerActivityDelegate> sessions = new ControllerSessions<>();
    /** Removes the preserved phone content of a Unity player; resolved once for the bundled Unity player class. */
    private static final PhoneContentReveal PHONE_CONTENT = new PhoneContentReveal(UnityPlayerForActivityOrService.class);
    /** Submits and commits an external surface in two phases; resolved once for the bundled Unity player class. */
    private static final PlayerDisplayAccess DISPLAY_ACCESS =
        new PlayerDisplayAccess(UnityPlayerForActivityOrService.class, Surface.class);

    /** The owning Activity. */
    final MajdataPlayActivity activity;
    /** The UI thread handler. */
    final Handler main = new Handler(Looper.getMainLooper());
    /** The USB controller host. */
    final UsbControllerHost usb;
    /** The external display and phone dashboard owner. */
    final ExternalDisplayController display;
    /** Claims a Back press for the dashboard editor until its release. */
    private final DashboardBackKey back = new DashboardBackKey();
    /** Whether the owning Activity is resumed. */
    private boolean resumed;
    /** Whether {@link #detach()} or {@link #stop()} ran. */
    private boolean detached;
    /** Forwards the owning Activity's resume and pause after {@link #stop()}, or null. */
    private RetiredLifecycle retiredLifecycle;

    /**
     * Creates the session for an Activity. UI thread.
     *
     * @param activity The owning Activity.
     */
    private AndroidControllerActivityDelegate(MajdataPlayActivity activity) {
        this.activity = activity;
        usb = new UsbControllerHost(activity, main);
        // The player this Activity created; it never changes for the Activity's lifetime.
        UnityPlayerForActivityOrService player = activity.getUnityPlayerConnection();
        display = new ExternalDisplayController(activity, main, new DisplayRoute() {
            @Override
            public boolean displaySurface(Surface surface) {
                return activity.displaySurface(surface);
            }

            @Override
            public boolean canHandOff() {
                return player != null && DISPLAY_ACCESS.available();
            }

            @Override
            public boolean submitSurface(Surface surface) {
                return DISPLAY_ACCESS.submit(ownedPlayer(), surface);
            }

            @Override
            public String commitSurface() {
                if (player == null || activity.getUnityPlayerConnection() != player) {
                    return "the owning Unity player was replaced";
                }
                // The same hierarchy change as Unity's own K0, on the owning player's frame layout and phone root.
                FrameLayout frame = ((UnityPlayer) player).getFrameLayout();
                View phoneRoot = ((UnityPlayer) player).getView();
                if (phoneRoot == null) {
                    return "the player has no phone view";
                }
                return DISPLAY_ACCESS.commit(player, new PlayerDisplayAccess.PhoneRoot() {
                    @Override
                    public Object frame() {
                        return frame;
                    }

                    @Override
                    public Object parent() {
                        return phoneRoot.getParent();
                    }

                    @Override
                    public void detach() {
                        frame.removeView(phoneRoot);
                    }
                });
            }

            @Override
            public boolean rebindPhone(Surface phoneSurface) {
                return DISPLAY_ACCESS.submit(ownedPlayer(), phoneSurface);
            }

            /**
             * Returns the player this Activity created while it still owns the Activity.
             *
             * @return The player.
             * @throws IllegalStateException The Activity has no player or replaced it.
             */
            private UnityPlayerForActivityOrService ownedPlayer() {
                if (player == null || activity.getUnityPlayerConnection() != player) {
                    throw new IllegalStateException("the owning Unity player was replaced");
                }
                return player;
            }

            @Override
            public void confirmRoute(Runnable onConfirmed) {
                activity.confirmDisplayRoute(onConfirmed);
            }

            @Override
            public void routeApplied(long epoch) {
                for (AndroidControllerActivityDelegate stopped : sessions.retiringOf(activity)) {
                    if (stopped != AndroidControllerActivityDelegate.this) {
                        stopped.display.routeConfirmedElsewhere(epoch);
                    }
                }
            }

            @Override
            public SurfaceView phoneSurfaceView() {
                return player == null ? null : ((UnityPlayer) player).getSurfaceView();
            }

            @Override
            public boolean canRevealPhoneContent() {
                return player != null && PHONE_CONTENT.available();
            }

            @Override
            public String revealPhoneContent() {
                if (player == null || activity.getUnityPlayerConnection() != player) {
                    return "the owning Unity player was replaced";
                }
                return PHONE_CONTENT.reveal(player);
            }
        }, usb.diagnostics());
        if (!PHONE_CONTENT.available()) {
            Log.w(TAG, "External display output unavailable: " + PHONE_CONTENT.unavailableReason());
        }
        if (!DISPLAY_ACCESS.available()) {
            Log.w(TAG, "External display output unavailable: " + DISPLAY_ACCESS.unavailableReason());
        }
        AndroidControllerBridge.replay(this);
    }

    /**
     * Creates the session of a new Activity when Unity enabled the feature earlier in this process, for example
     * before the Activity was recreated. UI thread.
     *
     * @param activity The Activity being created.
     * @return The new session, or null while the feature is off.
     */
    public static AndroidControllerActivityDelegate attachIfEnabled(MajdataPlayActivity activity) {
        if (!AndroidControllerBridge.enabled()) {
            return null;
        }
        return attach(activity);
    }

    /**
     * Creates and publishes the session of an Activity, replacing the session of any other Activity. UI thread.
     *
     * @param activity The owning Activity.
     * @return The new session.
     */
    static AndroidControllerActivityDelegate attach(MajdataPlayActivity activity) {
        AndroidControllerActivityDelegate previous = sessions.live();
        if (previous != null && previous.activity != activity) {
            previous.activity.setAndroidController(null);
            previous.detach();
        }
        else if (previous != null) {
            return previous;
        }
        AndroidControllerActivityDelegate session = new AndroidControllerActivityDelegate(activity);
        sessions.publish(session);
        Log.i(TAG, "Android USB controller session started");
        return session;
    }

    /**
     * Applies the master switch on the UI thread: creates the session of the current Activity, or detaches it and
     * restores the stock Activity behavior.
     *
     * @param enabled Whether the feature is enabled.
     */
    static void apply(boolean enabled) {
        Activity foreground = MajdataPlayActivity.getCurrentActivity();
        if (!(foreground instanceof MajdataPlayActivity)) {
            return;
        }
        MajdataPlayActivity activity = (MajdataPlayActivity) foreground;
        AndroidControllerActivityDelegate session = sessions.live();
        if (enabled) {
            if (session != null && session.activity == activity) {
                return;
            }
            session = attach(activity);
            activity.setAndroidController(session);
            // Unity only runs, and so only enables the feature, while its Activity is resumed.
            session.onResumeIfStarted();
            return;
        }
        if (session != null) {
            session.activity.setAndroidController(null);
            session.stop();
            Log.i(TAG, "Android USB controller session stopped");
        }
    }

    /**
     * Returns the live session.
     *
     * @return The session, or null while the feature is off.
     */
    static AndroidControllerActivityDelegate current() {
        return sessions.live();
    }

    /**
     * Returns the external display session that owns, or may still own, Unity's output. A stopped session whose
     * detach Unity refused keeps it while the feature is off or a newer session holds no external surface. Any thread.
     *
     * @return The render session, or zero while the phone owns the output.
     */
    static long displaySession() {
        return sessions.displaySession(session -> session.display.renderSession());
    }

    /**
     * Returns the latest route epoch of the live session and of the stopped sessions that still retire surfaces. Any
     * thread.
     *
     * @return The route epoch, or zero before the first change.
     */
    static long displayEpoch() {
        return sessions.displayEpoch(session -> session.display.routeEpoch());
    }

    /** Resumes a session created while its Activity was already resumed. */
    private void onResumeIfStarted() {
        if (!activity.isFinishing() && !activity.isDestroyed()) {
            onResume();
            onWindowFocusChanged(activity.hasWindowFocus());
        }
    }

    /** Resumes USB input, lighting and the external route. Called from {@code onResume()} after {@code super}. */
    public void onResume() {
        if (detached) {
            return;
        }
        resumed = true;
        usb.resume(true);
        display.resume(true);
    }

    /**
     * Releases input, lighting and the external route while the player still exists. Retired external surfaces stay
     * alive: Unity may defer its pause, so only its acknowledgement or the Activity's destruction frees them. Called
     * from {@code onPause()} before {@code super}.
     */
    public void onPause() {
        if (detached) {
            return;
        }
        resumed = false;
        back.reset();
        usb.resume(false);
        display.resume(false);
    }

    /**
     * Forwards a window focus change.
     *
     * @param hasFocus Whether the Activity window has focus.
     */
    public void onWindowFocusChanged(boolean hasFocus) {
        if (detached) {
            return;
        }
        usb.focus(hasFocus);
    }

    /** Re-applies dashboard text and dimensions after a configuration change. */
    public void onConfigurationChanged() {
        if (detached) {
            return;
        }
        display.configurationChanged();
    }

    /**
     * Routes a key event: controller keyboard keys become game buttons, and Back belongs to the dashboard editor while
     * it is open. Unity turns predictive Back into {@code KEYCODE_BACK} events, so {@code onBackPressed} alone would
     * let them reach the game.
     *
     * @param event The key event.
     * @return True when the session consumed the event.
     */
    public boolean dispatchKeyEvent(KeyEvent event) {
        if (detached) {
            return false;
        }
        if (usb.handleKey(event)) {
            return true;
        }
        if (event.getKeyCode() != KeyEvent.KEYCODE_BACK) {
            return false;
        }
        if (event.getAction() == KeyEvent.ACTION_DOWN) {
            return back.down(display::dashboardEditing);
        }
        if (event.getAction() == KeyEvent.ACTION_UP) {
            boolean cancelled = event.isCanceled() || (event.getFlags() & KeyEvent.FLAG_CANCELED) != 0;
            return back.up(cancelled, display::dashboardBack);
        }
        return false;
    }

    /**
     * Gives a direct Back invocation to the dashboard editor while it is open.
     *
     * @return True when the dashboard consumed Back.
     */
    public boolean onBackPressed() {
        return !detached && display.dashboardBack();
    }

    /**
     * Stops input, USB, lighting and the external route because the owning Activity is being destroyed or replaced,
     * while its engine still runs. Retired external surfaces are released by {@link #finishDestroy(Activity)} once
     * {@code super.onDestroy()} shut the engine down. UI thread.
     */
    public void detach() {
        if (!detached) {
            stopSession();
        }
        followRetiredActivity(false);
        // Also ends a live stop still waiting for its acknowledgement: the engine shuts down instead.
        display.destroy();
        sessions.retire(this, activity);
    }

    /**
     * Stops input, USB, lighting and the external route when the user switches the feature off while the Activity keeps
     * running. The owning player's acknowledgement of the detach then releases the retired external surfaces and
     * removes this session from {@link #sessions}; a session that never held a surface leaves at once. UI thread.
     */
    void stop() {
        if (detached) {
            return;
        }
        stopSession();
        // The Activity no longer forwards its callbacks to this session, but a refused detach and an unanswered phone
        // confirmation only retry while the player runs, so the stopped session follows its resumed state itself.
        followRetiredActivity(true);
        // A newer session of this Activity that claims the player's route must not lose it to this one's detach.
        display.stop(this::routeFree, () -> {
            followRetiredActivity(false);
            sessions.remove(this);
        });
    }

    /**
     * Starts or stops forwarding the owning Activity's resume and pause to the display of this stopped session.
     * Repeated calls with the same value do nothing. UI thread.
     *
     * @param follow Whether the Activity's lifecycle is followed.
     */
    private void followRetiredActivity(boolean follow) {
        if (follow == (retiredLifecycle != null)) {
            return;
        }
        Application application = activity.getApplication();
        if (follow) {
            if (application == null) {
                return;
            }
            retiredLifecycle = new RetiredLifecycle();
            application.registerActivityLifecycleCallbacks(retiredLifecycle);
            return;
        }
        if (application != null) {
            application.unregisterActivityLifecycleCallbacks(retiredLifecycle);
        }
        retiredLifecycle = null;
    }

    /**
     * Returns whether this stopped session may still issue detaches on its Activity's player. UI thread.
     *
     * @return False while a newer session of the same Activity requested or holds an external surface.
     */
    private boolean routeFree() {
        AndroidControllerActivityDelegate live = sessions.live();
        return live == null || RouteLifecycle.routeFree(activity, live.activity, live.display.routeClaimed());
    }

    /**
     * Moves the session from live to retiring and stops input, USB and lighting. The move comes first, in one step, so
     * Unity keeps reading the display state of a refused detach while the USB host tears down. UI thread.
     */
    private void stopSession() {
        detached = true;
        sessions.retire(this, activity);
        back.reset();
        // Clears this session's posted work first; the display schedules its retirement afterwards.
        main.removeCallbacksAndMessages(null);
        usb.destroy();
    }

    /**
     * Releases the retired external surfaces of {@code owner} after {@code super.onDestroy()} destroyed its Unity
     * player, so nothing renders into them any more. UI thread.
     *
     * @param owner The Activity whose {@code super.onDestroy()} finished.
     */
    public static void finishDestroy(Activity owner) {
        for (AndroidControllerActivityDelegate session : sessions.finish(owner)) {
            session.followRetiredActivity(false);
            session.display.finishDestroy();
        }
    }

    /**
     * Confirms that an Activity's own Unity player ran the surface route change it queued. The surface change (J0) is
     * posted to the Looper of that player's UnityMain thread, while {@code invokeOnMainThread} feeds a separate job
     * queue that may drain before J0 runs. The job queue therefore only enters the player's UnityMain thread; from
     * there a completion marker is appended to that thread's Looper, behind J0, and returns to the UI thread. No other
     * player can complete it. UI thread.
     *
     * @param owner The Activity that owns the player.
     * @param invokeOnPlayerMain Schedules a job on the owning player's UnityMain thread.
     * @param onConfirmed Runs on the UI thread after the owning player's Looper ran J0; never runs once the owner is
     *                    finishing or destroyed, whose retired surfaces wait for the engine shutdown instead.
     */
    public static void confirmRoute(Activity owner, Consumer<Runnable> invokeOnPlayerMain, Runnable onConfirmed) {
        if (invokeOnPlayerMain == null || onConfirmed == null || owner.isFinishing() || owner.isDestroyed()) {
            return;
        }
        PlayerFence.confirm(new PlayerFence.Player() {
            @Override
            public void scheduleOnPlayerMain(Runnable job) {
                invokeOnPlayerMain.accept(job);
            }

            @Override
            public boolean postOnOwningMainLooper(Runnable job) {
                // Runs on the owning UnityMain thread, whose Looper received J0 before the fence started. The UI
                // thread's Looper, or none, would not order the marker behind J0.
                Looper mainLooper = Looper.myLooper();
                if (mainLooper == null || mainLooper == Looper.getMainLooper()) {
                    Log.w(TAG, "Route confirmation ran outside UnityMain; waiting for a later confirmation");
                    return false;
                }
                return new Handler(mainLooper).post(job);
            }
        }, owner::runOnUiThread, () -> !owner.isFinishing() && !owner.isDestroyed(), onConfirmed);
    }

    /**
     * Returns whether the owning Activity is resumed.
     *
     * @return True between {@link #onResume()} and {@link #onPause()}.
     */
    boolean resumed() {
        return resumed;
    }

    /**
     * Forwards the owning Activity's resume and pause to the display of a stopped session that still retires surfaces
     * or returns its output to the phone. Other Activities are ignored.
     */
    private final class RetiredLifecycle implements Application.ActivityLifecycleCallbacks {
        /** Whether the owning Activity reported its last resume and no pause since. */
        private boolean ownerResumed;

        @Override
        public void onActivityResumed(Activity resumedActivity) {
            if (resumedActivity != activity) {
                return;
            }
            ownerResumed = true;
            // Runs inside Activity.onResume(), before Unity resumes its player; the retry waits until it did.
            main.post(() -> {
                if (retiredLifecycle == this && ownerResumed) {
                    display.resume(true);
                }
            });
        }

        @Override
        public void onActivityPaused(Activity pausedActivity) {
            if (pausedActivity != activity) {
                return;
            }
            ownerResumed = false;
            display.resume(false);
        }

        @Override
        public void onActivityCreated(Activity created, Bundle savedInstanceState) {
        }

        @Override
        public void onActivityStarted(Activity started) {
        }

        @Override
        public void onActivityStopped(Activity stopped) {
        }

        @Override
        public void onActivitySaveInstanceState(Activity saved, Bundle outState) {
        }

        @Override
        public void onActivityDestroyed(Activity destroyed) {
        }
    }
}
