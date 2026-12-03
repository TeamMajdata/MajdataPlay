package net.majdata.majdataplay.androidcontroller;

import android.app.Activity;
import android.graphics.Point;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;

import net.majdata.majdataplay.MajdataPlayActivity;

/**
 * The static façade Unity calls through the generated Java wrappers. Every method is safe to call while the feature
 * is off: it then returns a neutral value and acquires no USB, display or dashboard resource. Settings, dashboard text
 * and layout are kept for the process so that a recreated Activity's session replays them.
 */
public final class AndroidControllerBridge {
    /** The artwork slot of the song cover. */
    public static final int ARTWORK_COVER = 0;
    /** The artwork slot of the density graph. */
    public static final int ARTWORK_GRAPH = 1;
    /** External output may bind on this device. */
    public static final int DISPLAY_AVAILABLE = 0;
    /** External output is unavailable with Vulkan on this device. */
    public static final int DISPLAY_VULKAN_UNAVAILABLE = 1;
    /** External output is unavailable with the active graphics backend. */
    public static final int DISPLAY_BACKEND_UNAVAILABLE = 2;
    /** Unity's own secondary display window is active, so the external display has an ambiguous owner. */
    public static final int DISPLAY_SECONDARY_ACTIVE = 3;

    /** The log tag. */
    private static final String TAG = "AndroidController";
    /** The UI thread handler. */
    private static final Handler main = new Handler(Looper.getMainLooper());
    /** Whether Unity enabled the feature in this process. */
    private static volatile boolean enabled;
    /** Whether external display output is enabled. */
    private static volatile boolean externalOutput;
    /** The external display rotation in degrees: 90 or 270. */
    private static volatile int externalRotation = 90;
    /** The game frame rate applied to the external window while it owns the output. */
    private static volatile int externalFrameRate = 60;
    /** The renderer availability of external output, one of the {@code DISPLAY_*} constants. */
    private static volatile int displayAvailability = DISPLAY_AVAILABLE;
    /** The latest dashboard text catalog. */
    private static volatile DashboardTextCatalog text = DashboardTextCatalog.EMPTY;
    /** The latest saved dashboard layout document, or null. */
    private static volatile String dashboardLayout;
    /** The latest dashboard artwork, replayed into the session of a recreated Activity. */
    private static final DashboardArtwork artwork = new DashboardArtwork();
    /** Whether a Unity text field has focus. */
    private static volatile boolean textInputFocused;
    /** The candidate rules Unity installed, replayed into every later host. */
    private static volatile UsbCandidateRules candidateRules = UsbCandidateRules.NONE;
    /** Orders the master switch transitions queued for the UI thread. */
    private static final SwitchTransitions transitions = new SwitchTransitions();

    private AndroidControllerBridge() {
    }

    /**
     * Switches the Android USB controller feature on or off. On installs the candidate rules first, then starts the
     * session of the current Activity, registers the USB receiver and enables the USB attach shortcut; off stops
     * everything, runs the prearmed terminal steps of every open output, and restores the stock Activity. The rules
     * are kept for the process, so a replacement Activity's host enumerates with them too. Every call queues its own
     * transition with the value it was called with, and the UI thread applies them in call order: an off and an on
     * queued before the UI thread ran stop the old session and start a new one, whose host binds and announces its
     * handles again for the new managed consumer.
     *
     * @param value Whether the feature is enabled.
     * @param candidateRulesJson The candidate rules of every registered controller profile, or null to keep the
     *                           installed ones; devices no rule accepts are never enumerated, opened or asked for the
     *                           USB permission.
     */
    public static void setEnabled(boolean value, String candidateRulesJson) {
        if (candidateRulesJson != null) {
            try {
                candidateRules = UsbCandidateRules.parse(candidateRulesJson);
            }
            catch (IllegalArgumentException malformed) {
                Log.w(TAG, "Rejected USB candidate rules: " + malformed.getMessage());
                candidateRules = UsbCandidateRules.NONE;
            }
        }
        enabled = value;
        SwitchTransitions.Transition transition = transitions.queue(value);
        main.post(() -> transitions.apply(transition, new SwitchTransitions.Target() {
            @Override
            public void session(boolean on) {
                AndroidControllerActivityDelegate.apply(on);
            }

            @Override
            public void attachAlias(boolean on) {
                Activity activity = MajdataPlayActivity.getCurrentActivity();
                if (activity != null) {
                    UsbAttachAlias.apply(activity, on);
                }
            }
        }));
    }

    /**
     * Disables the USB attach alias when a previous run left it enabled, for a cold start with the feature off. It only
     * reads and, when needed, writes the alias component state: no session, receiver or worker is started.
     */
    public static void disableAttachAliasIfEnabled() {
        main.post(() -> {
            Activity activity = MajdataPlayActivity.getCurrentActivity();
            if (activity != null && !enabled) {
                UsbAttachAlias.apply(activity, false);
            }
        });
    }

    /**
     * Returns whether the feature is enabled.
     *
     * @return True after {@link #setEnabled(boolean, String)} switched it on.
     */
    public static boolean isEnabled() {
        return enabled;
    }

    /**
     * Configures external display output.
     *
     * @param output Whether the game may render to an attached external display.
     * @param rotationDegrees The external rotation: 90 or 270; other values select 90.
     * @param frameRate The game frame rate requested for the external window.
     * @param availability The renderer availability, one of the {@code DISPLAY_*} constants.
     */
    public static void setExternalDisplay(boolean output, int rotationDegrees, int frameRate, int availability) {
        externalOutput = output;
        externalRotation = rotationDegrees == 270 ? 270 : 90;
        externalFrameRate = frameRate;
        displayAvailability = availability;
        main.post(() -> {
            AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
            if (session != null) {
                configureDisplay(session);
                // Artwork cached while output was off reaches the dashboard once output is on.
                syncArtwork(session);
            }
        });
    }

    /**
     * Drains everything the USB transport queued since the previous call: HID reports, CDC stream chunks, owned key
     * events, and lifecycle and output completion records, in arrival order, after a header with the catalogue
     * revision, the bound attachment and binding generation, the live dashboard token, the transport status and the
     * capture cutoff. Never blocks; Unity calls it once per input update.
     *
     * @return The batch in the little-endian format of {@code AndroidUsbBatchCodec}, or an empty array while the
     *         feature is off.
     */
    public static byte[] pollUsb() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session == null ? new byte[0] : session.usb.poll();
    }

    /**
     * Returns the immutable descriptor snapshot of a catalogue revision: every attached candidate with its attachment
     * token, device path, IDs, permission and denial state, the strings available so far, and its interfaces,
     * alternates, CDC unions, endpoints and HID report sizes by report ID.
     *
     * @param revision The revision Unity saw in a batch.
     * @return The snapshot JSON, or null once the revision is superseded or while the feature is off.
     */
    public static String usbDescriptors(long revision) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session == null ? null : session.usb.descriptors(revision);
    }

    /**
     * Applies Unity's selection for a catalogue revision: wait, unsupported, ambiguous, request the permission of an
     * attachment, or open it with a plan. Java rechecks the revision, attachment, permission and endpoint ownership
     * before it opens anything. Opening the attachment that is already bound replaces its binding with a new
     * generation, so a managed consumer without a driver for the bound generation receives every opened record again.
     *
     * @param revision The revision Unity selected from.
     * @param attachment The attachment token of the selected device, or zero.
     * @param action 0 wait, 1 unsupported, 2 ambiguous, 3 request the permission, 4 open.
     * @param planJson The open plan of action 4; otherwise null or a status object with the status to show.
     * @return True when accepted for the current revision.
     */
    public static boolean selectUsb(long revision, long attachment, int action, String planJson) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session != null && session.usb.select(revision, attachment, action, planJson);
    }

    /**
     * Submits one output operation to a channel of the binding. A latest-frame channel keeps only the newest payload;
     * an acknowledged channel queues commands in order. Write results arrive in a later batch or through
     * {@link #waitUsbIo(long, long, int)}. Never blocks on a device.
     *
     * @param binding The binding generation the payload was encoded for.
     * @param handle The current handle of the channel; for kind 2 its newest handle, or the one before it while the
     *               channel is closed.
     * @param operation An operation number reported with the result.
     * @param kind 1 writes the payload; 2 opens a new handle of an optional output channel; 3 renews the latest frame
     *             of a channel whose frames expire, the payload holding the game's 64-bit little-endian renewal uptime;
     *             4 records that the managed worker of an acknowledged channel received every reply it waited for.
     * @param payload The payload of kind 1 or 3.
     * @return True when accepted.
     */
    public static boolean submitUsb(long binding, long handle, long operation, int kind, byte[] payload) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session != null && session.usb.submit(binding, handle, operation, kind, payload);
    }

    /**
     * Waits for the I/O records of an acknowledged channel: reply chunks, write results, and its handles' opening,
     * closing and failure. Called by Unity's background worker, never by its main thread.
     *
     * @param binding The binding generation.
     * @param handle Any handle of the channel.
     * @param timeoutMs The longest wait in milliseconds; zero does not wait.
     * @return The records as a batch, possibly without records, or null when the binding or channel is gone.
     */
    public static byte[] waitUsbIo(long binding, long handle, int timeoutMs) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session == null ? null : session.usb.waitIo(binding, handle, timeoutMs);
    }

    /**
     * Fails a channel handle Unity found broken, such as after a malformed report or a missing reply. A required input
     * channel ends the binding and retries on Java's backoff; an optional output channel closes only that handle.
     *
     * @param binding The binding generation.
     * @param handle The handle.
     * @return True when the handle was current.
     */
    public static boolean failUsbChannel(long binding, long handle) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session != null && session.usb.failChannel(binding, handle);
    }

    /**
     * Publishes the normalized controller state Unity decoded, for the live external dashboard only. A stale token or
     * binding is ignored; Java shows the held state only until its deadline.
     *
     * @param dashboard The dashboard token of the batch.
     * @param binding The binding generation the state belongs to.
     * @param touch34 The held physical touch sensors, bits 0 to 33.
     * @param buttons12 The held buttons by managed slot, bits 0 to 11; slot 9 is P1.
     * @param flags 1 touch live, 2 buttons live, 4 input gated, 8 lights connected.
     * @param status The controller status code.
     * @param touchUntilMs The uptime until which the touch state is valid.
     * @param buttonsUntilMs The uptime until which the button state is valid.
     */
    public static void publishDiagnostics(long dashboard, long binding, long touch34, int buttons12, int flags,
                                          int status, long touchUntilMs, long buttonsUntilMs) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session != null) {
            session.usb.publishDiagnostics(dashboard, binding, touch34, buttons12, flags, status, touchUntilMs,
                    buttonsUntilMs);
        }
    }

    /**
     * Tells the session whether a Unity text field has focus, so controller keyboard keys keep reaching it.
     *
     * @param focused Whether a text field has focus.
     */
    public static void setTextInputFocused(boolean focused) {
        textInputFocused = focused;
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session != null) {
            session.usb.textInputFocused(focused);
        }
    }

    /**
     * Returns the phone's real display size, oriented like the Activity window, so that Unity never mistakes a stale
     * external buffer for the phone's size.
     *
     * @return The width and height in pixels, or zeros while the feature is off.
     */
    public static int[] phoneDisplaySize() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session == null) {
            return new int[2];
        }
        Point size = new Point();
        session.activity.getWindowManager().getDefaultDisplay().getRealSize(size);
        return new int[]{size.x, size.y};
    }

    /**
     * Returns the external display session that owns Unity's output. A session stopped by the master switch keeps it
     * while Unity refuses its detach, also after the feature was switched off or on again without external output.
     *
     * @return The session, or zero while the phone owns the output.
     */
    public static long displaySession() {
        return AndroidControllerActivityDelegate.displaySession();
    }

    /**
     * Returns the external display that waits for Unity's permission to take the output. Java detects a presentation
     * display (at hotplug or when the session starts) while external output is configured on, but binds it only after
     * Unity suspended phone scaling and called {@link #authorizeExternalDisplay(long)} with this identifier.
     *
     * @return The candidate identifier, or zero while no display waits.
     */
    public static long displayPending() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session == null ? 0 : session.display.pendingCandidate();
    }

    /**
     * Allows Java to route Unity's output to a waiting external display. A stale identifier (the display was removed,
     * replaced or output was switched off meanwhile) is ignored.
     *
     * @param candidate The identifier returned by {@link #displayPending()}.
     */
    public static void authorizeExternalDisplay(long candidate) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session != null) {
            session.display.authorize(candidate);
        }
    }

    /**
     * Returns the epoch of the last surface change the current session, or a stopped session that still retires
     * surfaces, queued to Unity. A changed epoch tells Unity that the output moved, even when a whole external session
     * started and ended between two of its polls.
     *
     * @return The route epoch, or zero before the first change.
     */
    public static long displayEpoch() {
        return AndroidControllerActivityDelegate.displayEpoch();
    }

    /**
     * Reports the settled external render size; Java validates the session again on its UI thread.
     *
     * @param displaySession The external display session the size belongs to.
     * @param width The render width in pixels.
     * @param height The render height in pixels.
     */
    public static void reportRenderSize(long displaySession, int width, int height) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session != null) {
            session.display.renderSize(displaySession, width, height);
        }
    }

    /**
     * Returns the external display status code.
     *
     * @return One of the display codes of the controller status list, or 0 while the feature is off.
     */
    public static int displayStatus() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session == null ? ControllerStatus.WAITING_FOR_CONTROLLER : session.display.status();
    }

    /**
     * Shows the latest game statistics on the dashboard.
     *
     * @param statsJson The statistics document.
     */
    public static void setStats(String statsJson) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session != null) {
            session.display.stats(statsJson);
        }
    }

    /**
     * Shows one dashboard artwork slot. The artwork is kept for the process like the dashboard text and layout, so the
     * session of a recreated Activity shows it again even when the current session ends before it was displayed. The
     * session receives it on the UI thread, which also creates and publishes sessions, and always receives the latest
     * image of the slot, so an Activity replacement never shows an older image after a newer one was accepted.
     *
     * @param kind The slot: {@link #ARTWORK_COVER} or {@link #ARTWORK_GRAPH}.
     * @param png The encoded PNG, or an empty array to clear the slot.
     * @return True when the artwork was kept for the current and every later session; false while the feature is off
     *         or for an unknown slot, so Unity keeps it for a retry.
     */
    public static boolean setArtwork(int kind, byte[] png) {
        if (!enabled || !artwork.retain(kind, png)) {
            return false;
        }
        main.post(() -> {
            AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
            if (session != null) {
                syncArtwork(session);
            }
        });
        return true;
    }

    /**
     * Replaces the localized dashboard and status text. Java shows no hardcoded user-visible text.
     *
     * @param languageTag The BCP 47 language tag used for number and date formatting.
     * @param catalogJson A JSON object mapping localization keys to resolved strings.
     */
    public static void setDashboardText(String languageTag, String catalogJson) {
        text = DashboardTextCatalog.parse(languageTag, catalogJson);
        main.post(() -> {
            AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
            if (session != null) {
                session.display.text(text);
            }
        });
    }

    /**
     * Loads the saved dashboard layout document that Unity persists.
     *
     * @param layoutJson The versioned layout and draft document, or null for the default layout.
     */
    public static void setDashboardLayout(String layoutJson) {
        dashboardLayout = layoutJson;
        main.post(() -> {
            AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
            if (session != null) {
                session.display.layout(dashboardLayout);
            }
        });
    }

    /**
     * Takes the dashboard layout document changed by the user since the previous call, for Unity to persist.
     *
     * @return The changed versioned layout and draft document, or null when nothing changed.
     */
    public static String takeDashboardLayoutChange() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session == null) {
            return null;
        }
        String changed = session.display.takeLayoutChange();
        if (changed != null) {
            dashboardLayout = changed;
        }
        return changed;
    }

    /**
     * Returns the candidate rules Unity installed, for every host's enumeration.
     *
     * @return The rules; {@link UsbCandidateRules#NONE} before Unity installed any.
     */
    static UsbCandidateRules candidateRules() {
        return candidateRules;
    }

    /**
     * Returns whether the feature is enabled, for sessions and receivers.
     *
     * @return The master switch.
     */
    static boolean enabled() {
        return enabled;
    }

    /**
     * Replays the process-wide settings, text, layout and artwork into a new session. Artwork is replayed only while
     * external output is on, since only then is it shown. UI thread.
     *
     * @param session The new session.
     */
    static void replay(AndroidControllerActivityDelegate session) {
        session.usb.textInputFocused(textInputFocused);
        session.display.text(text);
        session.display.layout(dashboardLayout);
        syncArtwork(session);
        configureDisplay(session);
    }

    /**
     * Sends the latest cached artwork that a session does not show yet, while external output is on. UI thread.
     *
     * @param session The session.
     */
    private static void syncArtwork(AndroidControllerActivityDelegate session) {
        // The live setting, read again right before each decode: a delivery may run after output was switched off.
        session.display.syncArtwork(artwork, () -> externalOutput);
    }

    /**
     * Applies the external display settings to a session. UI thread.
     *
     * @param session The session.
     */
    private static void configureDisplay(AndroidControllerActivityDelegate session) {
        int blocked = 0;
        if (displayAvailability == DISPLAY_VULKAN_UNAVAILABLE) {
            blocked = ControllerStatus.DISPLAY_VULKAN_UNAVAILABLE;
        }
        else if (displayAvailability == DISPLAY_BACKEND_UNAVAILABLE) {
            blocked = ControllerStatus.DISPLAY_BACKEND_UNAVAILABLE;
        }
        else if (displayAvailability == DISPLAY_SECONDARY_ACTIVE) {
            blocked = ControllerStatus.DISPLAY_BUSY;
        }
        session.display.configure(externalOutput, externalRotation, externalFrameRate, blocked);
    }
}
