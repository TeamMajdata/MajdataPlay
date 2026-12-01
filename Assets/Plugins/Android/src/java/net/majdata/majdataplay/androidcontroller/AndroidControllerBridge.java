package net.majdata.majdataplay.androidcontroller;

import android.app.Activity;
import android.graphics.Point;
import android.os.Handler;
import android.os.Looper;

import net.majdata.majdataplay.MajdataPlayActivity;

/**
 * The static façade Unity calls through the generated Java wrappers. Every method is safe to call while the feature
 * is off: it then returns a neutral value and acquires no USB, display or dashboard resource. Settings, dashboard text
 * and layout are kept for the process so that a recreated Activity's session replays them.
 */
public final class AndroidControllerBridge {
    /** The number of values returned by {@link #pollInput()}. */
    public static final int INPUT_FRAME_LENGTH = 7;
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

    private AndroidControllerBridge() {
    }

    /**
     * Switches the Android USB controller feature on or off. On starts the session of the current Activity, registers
     * the USB receiver and enables the USB attach shortcut; off stops everything and restores the stock Activity.
     *
     * @param value Whether the feature is enabled.
     */
    public static void setEnabled(boolean value) {
        enabled = value;
        main.post(() -> {
            AndroidControllerActivityDelegate.apply(enabled);
            Activity activity = MajdataPlayActivity.getCurrentActivity();
            if (activity != null) {
                UsbAttachAlias.apply(activity, enabled);
            }
        });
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
     * @return True after {@link #setEnabled(boolean)} switched it on.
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
     * Reads and consumes one controller input frame.
     *
     * @return {@link #INPUT_FRAME_LENGTH} values: held-or-pulsed buttons, held-or-pulsed physical touch, button rising
     *         edges, touch rising edges, status flags, buttons held right now and physical touch held right now; all
     *         zero while the feature is off. The last two values never include a press released before this call.
     */
    public static long[] pollInput() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session == null) {
            return new long[INPUT_FRAME_LENGTH];
        }
        return session.usb.poll();
    }

    /**
     * Reads and consumes the raw HID input reports received since the previous call, for profiles whose protocol is
     * decoded in Unity.
     *
     * @return A batch of a {@link HidReportQueue#HEADER_LENGTH}-byte header followed by records. Byte 0 holds the
     *         {@code HidReportQueue.FLAG_*} flags; bytes 1 to 4 hold the big-endian connection generation, which is zero
     *         while no controller is bound and changes on every new connection, including a reconnect of the same
     *         profile. Each record is one length byte and that many report bytes, starting with the report ID (zero for
     *         an unnumbered report). Unity releases every held control when the generation changes or a reset flag is
     *         set; an empty array is returned while the feature is off.
     */
    public static byte[] pollHidReports() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session == null) {
            return new byte[0];
        }
        return session.usb.pollHidReports();
    }

    /**
     * Publishes the controller state that Unity decoded from the raw HID reports, so the dashboard diagnostics show it
     * like the input of profiles decoded in Java. Unity calls it only when the state changes.
     *
     * @param buttons The held buttons: bits 0 to 7 are A1 to A8 and bit 8 is P1.
     * @param touch The held physical touch sensors: bits 0 to 33, with C1 at bit 16 and C2 at bit 17.
     */
    public static void reportDecodedInput(long buttons, long touch) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        if (session != null) {
            session.usb.decodedInput(buttons, touch);
        }
    }

    /**
     * Sends one encoded HID output report to the bound controller, for profiles whose protocol is encoded in Unity.
     *
     * @param report The full output report, starting with its report ID (zero for an unnumbered report).
     * @return True when the report was queued for the bound controller.
     */
    public static boolean submitHidOutput(byte[] report) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session != null && session.usb.submitHidOutput(report);
    }

    /**
     * Submits one lighting frame for profiles whose lighting protocol runs in Java. Java keeps showing an accepted frame
     * only for a limited time, so Unity resubmits its current frame periodically while the session runs.
     *
     * @param rgb The packed {@code 0xRRGGBB} colors: eight ring LEDs followed by the cabinet light.
     * @return True when an open lighting channel of the bound controller accepted the frame; false without one, so
     *         Unity keeps the frame pending and retries.
     */
    public static boolean submitLights(int[] rgb) {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session != null && session.usb.lights(rgb);
    }

    /**
     * Returns the controller status code.
     *
     * @return The status of the bound or awaited controller; 0 while the feature is off.
     */
    public static int controllerStatus() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session == null ? ControllerStatus.WAITING_FOR_CONTROLLER : session.usb.status();
    }

    /**
     * Returns whether the lighting channel of the bound controller is open and has not failed.
     *
     * @return True while lights can be delivered; false while the feature is off or no lighting channel is open.
     */
    public static boolean lightsConnected() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session != null && session.usb.lightsConnected();
    }

    /**
     * Returns the identifier of the bound controller profile.
     *
     * @return The profile identifier, such as {@code oniimai} or {@code maimoller}, or an empty string.
     */
    public static String controllerProfile() {
        AndroidControllerActivityDelegate session = AndroidControllerActivityDelegate.current();
        return session == null ? "" : session.usb.profileId();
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
