package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * Checks that the floating switch button is placed again after a window insets dispatch that changes neither its
 * bounds nor its display, such as a system bar or gesture inset change on an edge-to-edge window: the insets are never
 * consumed, dispatches coalesce into one placement after the dispatch, and the removal of the button ends the watch.
 */
public final class InsetsPlacementTest {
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

    /** A UI thread queue. */
    private static final class Ui implements InsetsPlacement.Poster {
        /** The posted tasks. */
        final List<Runnable> tasks = new ArrayList<>();

        @Override
        public void post(Runnable task) {
            tasks.add(task);
        }

        @Override
        public void cancel(Runnable task) {
            tasks.remove(task);
        }

        /** Runs the posted tasks. */
        void run() {
            List<Runnable> due = new ArrayList<>(tasks);
            tasks.clear();
            for (Runnable task : due) {
                task.run();
            }
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        Ui ui = new Ui();
        int[] placements = {0};
        InsetsPlacement<Object> placement = new InsetsPlacement<>(ui, () -> placements[0]++);
        Object early = new Object();
        check(placement.dispatched(early) == early && ui.tasks.isEmpty(), "nothing is placed before the watch starts");

        placement.watch();
        Object initial = new Object();
        check(placement.dispatched(initial) == initial, "the requested initial dispatch is returned unconsumed");
        check(ui.tasks.size() == 1 && placements[0] == 0, "the placement runs after the dispatch, not inside it");
        ui.run();
        check(placements[0] == 1 && !placement.queued(), "the initial dispatch places the button");

        // A bars-only change: the same bounds and display, new insets.
        Object barsHidden = new Object();
        Object gestures = new Object();
        check(placement.dispatched(barsHidden) == barsHidden && placement.dispatched(gestures) == gestures,
            "every later dispatch is returned unconsumed");
        check(ui.tasks.size() == 1, "dispatches before the placement runs coalesce");
        ui.run();
        check(placements[0] == 2, "an insets-only change places the button again");

        placement.dispatched(new Object());
        placement.stop();
        check(ui.tasks.isEmpty() && !placement.queued(), "the removal cancels a queued placement");
        ui.run();
        Object late = new Object();
        check(placement.dispatched(late) == late && ui.tasks.isEmpty() && placements[0] == 2,
            "a removed button is never placed again");

        placement.watch();
        placement.dispatched(new Object());
        ui.run();
        check(placements[0] == 3, "a button shown again is watched again");
        System.out.println("PASS: " + checks + " insets placement checks");
    }
}
