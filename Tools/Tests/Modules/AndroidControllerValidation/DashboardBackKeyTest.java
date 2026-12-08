package net.majdata.majdataplay.androidcontroller;

/**
 * Checks the dashboard Back routing with the key sequences Unity 6000.3 produces: its predictive Back runnable sends
 * KEYCODE_BACK down and up with repeatCount = 1.
 */
public final class DashboardBackKeyTest {
    private static int checks;
    private static int fired;
    private static void check(boolean ok, String message) { checks++; if (!ok) throw new AssertionError(message + " (#" + checks + ")"); }

    /** Replays one down/up pair. The repeat count is ignored by design; it is kept to document Unity's events. */
    private static boolean[] pair(DashboardBackKey key, boolean owns, int repeatCount, boolean cancelled) {
        boolean down = key.down(() -> owns);
        boolean up = key.up(cancelled, () -> fired++);
        return new boolean[]{down, up};
    }

    public static void main(String[] args) {
        DashboardBackKey key = new DashboardBackKey();

        fired = 0; boolean[] consumed = pair(key, true, 1, false);
        check(fired == 1 && consumed[0] && consumed[1], "Unity's repeatCount=1 pair fires once and consumes both events");

        fired = 0; consumed = pair(key, true, 0, false);
        check(fired == 1 && consumed[0] && consumed[1], "a conventional repeatCount=0 pair fires once");

        fired = 0; consumed = pair(key, true, 1, true);
        check(fired == 0 && consumed[0] && consumed[1], "a cancelled pair fires nothing but stays consumed");

        // Held key: repeats 0, 1, 2, 3, then the release.
        fired = 0;
        for (int repeat = 0; repeat < 4; repeat++) check(key.down(() -> true), "held repeat " + repeat + " is consumed");
        check(key.up(false, () -> fired++) && fired == 1, "a held key fires once on release");

        // The dashboard is asked only for a new press: closing the editor mid-gesture still completes it once.
        fired = 0; int asked[] = {0};
        key.down(() -> { asked[0]++; return true; }); key.down(() -> { asked[0]++; return false; });
        check(asked[0] == 1 && key.up(false, () -> fired++) && fired == 1, "duplicate downs never re-query or double-fire");

        // Without the dashboard editor, Back reaches the game untouched.
        fired = 0; consumed = pair(key, false, 1, false);
        check(fired == 0 && !consumed[0] && !consumed[1], "Back belongs to the game while the editor is closed");
        check(!key.up(false, () -> fired++) && fired == 0, "a stray release is not consumed");

        // Pause or destroy before the release: the next gesture starts clean.
        key.down(() -> true); key.reset();
        check(!key.pending() && !key.up(false, () -> fired++) && fired == 0, "reset forgets the claimed press");
        System.out.println("DashboardBackKey: " + checks + " checks passed");
    }
}
