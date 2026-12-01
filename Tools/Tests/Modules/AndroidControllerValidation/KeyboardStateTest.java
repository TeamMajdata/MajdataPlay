package net.majdata.majdataplay.androidcontroller;

/**
 * Checks the synchronous controller keyboard router configured from Unity's open plan: ownership from press to
 * release, repeats, simultaneous keys across keyboards, P1 at managed slot 9, text-focus muting, and that an empty
 * plan routes nothing.
 */
public final class KeyboardStateTest {
    static int checks;

    static void check(boolean value, String message) {
        checks++;
        if (!value) {
            throw new AssertionError(message);
        }
    }

    /** The onii-mai keyboard routes of the C# plan: A1 to A8, then P1 (numpad multiply) at slot 9. */
    static KeyboardState oniimai() {
        return new KeyboardState(new int[]{51, 33, 32, 31, 52, 54, 29, 45, 155}, new int[]{0, 1, 2, 3, 4, 5, 6, 7, 9});
    }

    public static void main(String[] args) {
        KeyboardState k = oniimai();
        check(k.route(3, 51, true, 0, true, false) && k.mask() == 1, "initial press");
        check(k.route(3, 51, true, 1, true, false) && k.mask() == 1, "an Android repeat stays consumed");
        check(k.route(3, 33, true, 0, true, false) && k.mask() == 3, "simultaneous second press");
        k.route(4, 51, true, 0, true, false);
        k.route(3, 51, false, 0, true, false);
        check(k.mask() == 3, "another keyboard still holds the key");
        k.route(4, 51, false, 0, true, false);
        check(k.mask() == 2, "the last release clears the key");
        k.route(3, 33, false, 0, true, false);
        check(k.mask() == 0, "all released");
        check(k.route(3, 51, true, 0, true, false), "immediate re-press");
        k.clear();
        check(k.mask() == 0, "focus loss clears held state");
        check(k.route(3, 51, true, 3, true, false) && k.mask() == 0, "a repeat after focus loss does not rearm");
        k.clear();
        check(k.route(3, 155, true, 0, true, false) && k.mask() == 1 << 9, "P1 at its managed slot 9");
        k.route(3, 155, false, 0, true, false);
        check(k.mask() == 0, "P1 release");

        // Routing: only enabled, routed keys are consumed, and never into a focused Unity text field.
        k = oniimai();
        check(!k.route(3, 66, true, 0, true, false), "unrouted Enter reaches Unity");
        check(!k.route(3, 66, true, 1, true, false) && !k.route(3, 66, false, 0, true, false),
                "its repeat and release follow it");
        check(!k.route(3, 51, true, 0, false, false) && k.mask() == 0, "a routed key with input off reaches Unity");
        check(!k.route(3, 51, false, 0, true, false), "its release follows it even after input is enabled");
        check(k.route(3, 51, true, 0, true, false) && k.mask() == 1, "a routed key with input on is a game press");
        check(k.route(3, 51, true, 1, true, false) && k.route(3, 51, false, 0, false, true) && k.mask() == 0,
                "a game press keeps its repeat and release, whatever the later state");
        check(!k.route(3, 51, true, 0, true, true) && k.mask() == 0, "a press into a focused text field reaches Unity");
        check(!k.route(3, 51, false, 0, true, false) && k.mask() == 0, "and its release too, after focus is lost");
        check(k.route(3, 33, true, 0, true, false) && k.mask() == 2, "held before a text field takes focus");
        k.muteHeld();
        check(k.mask() == 0, "focus releases it for the game");
        check(k.route(3, 33, true, 1, true, false) && k.mask() == 0, "its repeats stay consumed and released");
        check(k.route(3, 33, false, 0, true, false) && k.mask() == 0, "its release stays consumed");
        check(k.route(3, 33, true, 0, true, false) && k.mask() == 2, "a fresh press works again");
        check(k.mapped(155) && !k.mapped(66) && !k.mapped(-1) && k.slot(155) == 9 && k.slot(66) == -1,
                "route lookup");

        // Review probe, as the host routes it: a routed key-down, then text focus before Unity drains. The batch
        // queue drops the undrained press, so the game sees neither a held key nor a click.
        UsbBatchQueue queue = new UsbBatchQueue();
        queue.bind(1, 1);
        queue.drain(0, 0);
        k = oniimai();
        check(k.route(3, 51, true, 0, true, false) && k.mask() == 1, "a routed key-down is a game press");
        queue.key(0, true, 1);
        int before = k.mask();
        k.muteHeld();
        if ((before & ~k.mask() & 1) != 0) {
            queue.keyMuted(0, 2);
        }
        check(k.mask() == 0 && UsbBatchTestSupport.decode(queue.drain(3, 0)).records.isEmpty(),
                "focus leaves the mask 0 and no queued edge");
        check(k.route(3, 51, false, 0, true, true), "its release stays consumed");
        check(UsbBatchTestSupport.decode(queue.drain(4, 0)).records.isEmpty(), "and produces no late click");

        // A plan without a keyboard routes nothing.
        KeyboardState none = new KeyboardState(new int[0], new int[0]);
        check(!none.route(3, 51, true, 0, true, false) && none.mask() == 0, "an empty plan routes no key");
        try {
            new KeyboardState(new int[]{1}, new int[]{40});
            throw new AssertionError("a slot beyond 31 must be rejected");
        }
        catch (IllegalArgumentException expected) {
            checks++;
        }
        System.out.println("PASS: " + checks + " keyboard-mapping checks");
    }
}
