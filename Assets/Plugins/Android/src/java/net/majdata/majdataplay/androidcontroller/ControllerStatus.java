package net.majdata.majdataplay.androidcontroller;

/**
 * Stable status codes of the Android USB controller and the external display. Java never shows exception messages or
 * hardcoded text: each code names a localized string {@code MAJTEXT_ANDROID_CONTROLLER_<NAME>} that Unity delivers
 * through {@link DashboardTextCatalog}.
 */
final class ControllerStatus {
    /** No supported controller is attached. */
    static final int WAITING_FOR_CONTROLLER = 0;
    /** A candidate controller is attached and Android's USB permission was requested. */
    static final int PERMISSION_REQUIRED = 1;
    /** The user denied the USB permission; a new attachment or re-enabling asks again. */
    static final int PERMISSION_DENIED = 2;
    /** The attached device matches no supported profile. */
    static final int UNSUPPORTED_DEVICE = 3;
    /** The attached device matches a profile ambiguously, for example with duplicate interfaces. */
    static final int AMBIGUOUS_DEVICE = 4;
    /** The controller transports are opening. */
    static final int CONNECTING = 5;
    /** The controller transports are open and input is flowing. */
    static final int CONNECTED = 6;
    /** The controller was detached. */
    static final int DISCONNECTED = 7;
    /** An input transport failed and a bounded retry is scheduled. */
    static final int RETRYING = 8;
    /** Input is gated until every button and sensor is released once. */
    static final int RELEASE_INPUTS = 9;
    /** An input transport failed to open. */
    static final int INPUT_ERROR = 10;
    /** The lighting transport failed; input keeps running. */
    static final int LED_ERROR = 11;
    /** External output is enabled and no presentation display is attached. */
    static final int WAITING_FOR_DISPLAY = 12;
    /** The game renders to the external display. */
    static final int DISPLAY_ACTIVE = 13;
    /** Another window already owns the external display. */
    static final int DISPLAY_BUSY = 14;
    /** Routing the game to the external display failed; the game stays on the phone. */
    static final int DISPLAY_ROUTE_FAILED = 15;
    /** External output is unavailable with Vulkan on this device; the game stays on the phone. */
    static final int DISPLAY_VULKAN_UNAVAILABLE = 16;
    /** External output is unavailable with the active graphics backend; the game stays on the phone. */
    static final int DISPLAY_BACKEND_UNAVAILABLE = 17;

    /** The catalog key suffixes, indexed by status code. */
    private static final String[] KEYS = {
        "WAITING_FOR_CONTROLLER", "PERMISSION_REQUIRED", "PERMISSION_DENIED", "UNSUPPORTED_DEVICE", "AMBIGUOUS_DEVICE",
        "CONNECTING", "CONNECTED", "DISCONNECTED", "RETRYING", "RELEASE_INPUTS", "INPUT_ERROR", "LED_ERROR",
        "WAITING_FOR_DISPLAY", "DISPLAY_ACTIVE", "DISPLAY_BUSY", "DISPLAY_ROUTE_FAILED", "DISPLAY_VULKAN_UNAVAILABLE",
        "DISPLAY_BACKEND_UNAVAILABLE",
    };

    private ControllerStatus() {
    }

    /**
     * Returns the localization key suffix of a status code.
     *
     * @param status The status code.
     * @return The suffix after {@code MAJTEXT_ANDROID_CONTROLLER_}, or the suffix of {@link #WAITING_FOR_CONTROLLER}
     *         for an unknown code.
     */
    static String key(int status) {
        if (status < 0 || status >= KEYS.length) {
            return KEYS[WAITING_FOR_CONTROLLER];
        }
        return KEYS[status];
    }

    /**
     * Returns whether a code describes the external display rather than the controller.
     *
     * @param status The status code.
     * @return True for {@link #WAITING_FOR_DISPLAY} through {@link #DISPLAY_BACKEND_UNAVAILABLE}.
     */
    static boolean isDisplay(int status) {
        return status >= WAITING_FOR_DISPLAY && status <= DISPLAY_BACKEND_UNAVAILABLE;
    }
}
