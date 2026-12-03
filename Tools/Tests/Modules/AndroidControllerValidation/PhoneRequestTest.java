package net.majdata.majdataplay.androidcontroller;

/**
 * Checks the user's choice to keep the game on the phone and the switch-to-external button rule: the choice survives
 * unrelated display events and ends with its own display, and the button is shown only in the one fully eligible state.
 */
public final class PhoneRequestTest {
    /** The number of passed checks. */
    private static int checks;

    /**
     * Records one check.
     *
     * @param ok Whether the check passed.
     * @param message The failure message.
     */
    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Ignored.
     */
    public static void main(String[] args) {
        choice();
        button();
        System.out.println("PASS: " + checks + " phone request checks");
    }

    /** The choice and the display it was made for. */
    private static void choice() {
        PhoneRequest request = new PhoneRequest();
        check(!request.requested() && request.displayId() == PhoneRequest.NO_DISPLAY, "nothing is requested at first");
        request.request(2);
        check(request.requested() && request.displayId() == 2, "the choice keeps its display");
        check(!request.displayRemoved(5) && request.requested(), "an unrelated virtual display's removal keeps the choice");
        check(!request.displayGone(true) && request.requested(), "the choice stays while its display exists");
        check(request.displayRemoved(2) && !request.requested() && request.displayId() == PhoneRequest.NO_DISPLAY,
            "removing the chosen display ends the choice");
        check(!request.displayRemoved(2), "a removal without a choice changes nothing");
        request.request(3);
        check(request.displayGone(false) && !request.requested(), "a missed removal ends the choice once seen");
        request.request(PhoneRequest.NO_DISPLAY);
        check(!request.displayGone(false) && request.requested(), "an unknown display is not judged by existence");
        check(request.displayRemoved(9) && !request.requested(), "an unknown display ends with any removal");
        request.request(4);
        request.clear();
        check(!request.requested() && request.displayId() == PhoneRequest.NO_DISPLAY, "clear ends the choice");
    }

    /** The button is shown in exactly one state of the truth table. */
    private static void button() {
        int shown = 0;
        for (int mask = 0; mask < 1 << 9; mask++) {
            boolean live = (mask & 1) != 0;
            boolean resumed = (mask & 2) != 0;
            boolean output = (mask & 4) != 0;
            int blocked = (mask & 8) != 0 ? 0 : ControllerStatus.DISPLAY_VULKAN_UNAVAILABLE;
            boolean requested = (mask & 16) != 0;
            boolean display = (mask & 32) != 0;
            long session = (mask & 64) != 0 ? 0 : ((mask & 128) != 0 ? RenderSession.RETURNING : 3);
            boolean claimed = (mask & 128) != 0 && (mask & 64) != 0;
            boolean labelled = (mask & 256) != 0;
            boolean visible = PhoneRequest.showSwitchButton(live, resumed, output, blocked, requested, display, session,
                claimed, labelled);
            if (visible) {
                shown++;
                check(live && resumed && output && blocked == 0 && requested && display && session == 0 && !claimed
                    && labelled, "the button shows only when every condition holds: mask " + mask);
            }
        }
        check(shown == 1, "exactly one state shows the button: " + shown);
        check(!PhoneRequest.showSwitchButton(true, true, true, 0, true, true, RenderSession.RETURNING, false, true),
            "no button while returning to the phone");
        check(!PhoneRequest.showSwitchButton(true, true, true, 0, true, true, 0, true, true),
            "no button while an external surface is requested or bound");
        check(!PhoneRequest.showSwitchButton(true, true, true, 0, true, true, 0, false, false),
            "no button before its label arrived");
        check(PhoneRequest.showSwitchButton(true, true, true, 0, true, true, 0, false, true), "the eligible state shows it");
    }
}
