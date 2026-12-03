package net.majdata.majdataplay.androidcontroller;

/**
 * The user's choice to keep the game on the phone while an external display is attached, together with the display
 * it was made for, and the rule that shows the phone's switch-to-external button. No Android dependency, so the rules
 * can be tested without a device. UI thread only.
 *
 * <p>The choice survives unrelated display events, such as a virtual display that appears or disappears, and ends
 * when its own display is removed, when external output is switched off or on, or when the user switches back.
 */
final class PhoneRequest {
    /** No display. */
    static final int NO_DISPLAY = -1;

    /** Whether the user keeps the game on the phone. */
    private boolean requested;
    /** The display the choice was made for, or {@link #NO_DISPLAY}. */
    private int displayId = NO_DISPLAY;

    /**
     * Returns whether the user keeps the game on the phone.
     *
     * @return True from {@link #request(int)} until the choice ended.
     */
    boolean requested() {
        return requested;
    }

    /**
     * Returns the display the choice was made for.
     *
     * @return The display ID, or {@link #NO_DISPLAY}.
     */
    int displayId() {
        return displayId;
    }

    /**
     * Records the choice to keep the game on the phone.
     *
     * @param display The external display that showed the game, or {@link #NO_DISPLAY} when unknown.
     */
    void request(int display) {
        requested = true;
        displayId = display;
    }

    /** Ends the choice, so the game may move to an external display again. */
    void clear() {
        requested = false;
        displayId = NO_DISPLAY;
    }

    /**
     * Ends the choice when its own display was removed; any other removed display keeps it.
     *
     * @param removed The removed display.
     * @return True when the choice ended.
     */
    boolean displayRemoved(int removed) {
        if (!requested || (displayId != NO_DISPLAY && displayId != removed)) {
            return false;
        }
        clear();
        return true;
    }

    /**
     * Ends the choice when its display no longer exists, for example because its removal was missed while a display
     * was added.
     *
     * @param exists Whether the chosen display still exists.
     * @return True when the choice ended.
     */
    boolean displayGone(boolean exists) {
        if (!requested || displayId == NO_DISPLAY || exists) {
            return false;
        }
        clear();
        return true;
    }

    /**
     * Returns whether the phone shows the switch-to-external button: only on a live, resumed session whose external
     * output is enabled and unblocked, while the user keeps the game on the phone, a usable external display is
     * attached, the phone settled as the owner of the game and no external surface is requested or bound, and only
     * once its localized label arrived.
     *
     * @param live Whether the session is live.
     * @param resumed Whether the owning Activity is resumed.
     * @param output Whether external output is enabled.
     * @param blocked The renderer status that blocks binding, or 0.
     * @param requested Whether the user keeps the game on the phone.
     * @param displayAvailable Whether a usable external display is attached.
     * @param renderSession The render session: 0 once the phone settled as the owner.
     * @param routeClaimed Whether an external window or surface is requested, opening or bound.
     * @param labelled Whether the button's localized label arrived.
     * @return True when the button is shown.
     */
    static boolean showSwitchButton(boolean live, boolean resumed, boolean output, int blocked, boolean requested,
                                    boolean displayAvailable, long renderSession, boolean routeClaimed,
                                    boolean labelled) {
        return live && resumed && output && blocked == 0 && requested && displayAvailable && renderSession == 0
            && !routeClaimed && labelled;
    }
}
