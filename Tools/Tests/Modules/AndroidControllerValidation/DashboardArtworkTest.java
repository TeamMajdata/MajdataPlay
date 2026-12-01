package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.List;

/**
 * Checks that the latest dashboard artwork is kept for the process and replayed into the session of a recreated
 * Activity, so a cover or graph accepted just before the Activity died is never lost; that an older image never
 * overwrites a newer one while an Activity is replaced; and that nothing is decoded while external output is off, also
 * by a delivery that was queued before output was switched off.
 */
public final class DashboardArtworkTest {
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

    /** A dashboard owner that records the artwork it receives, as the display controller decodes it. */
    private static final class Session implements DashboardArtwork.Sink {
        /** The images this owner shows. */
        final DashboardArtwork.Cursor cursor = new DashboardArtwork.Cursor();
        /** The received slots. */
        final List<Integer> kinds = new ArrayList<>();
        /** The received images. */
        final List<byte[]> images = new ArrayList<>();
        /** Runs once during the next delivery, or null. */
        Runnable duringDelivery;

        @Override
        public void artwork(int kind, byte[] png) {
            kinds.add(kind);
            images.add(png);
            Runnable interleaved = duringDelivery;
            duringDelivery = null;
            if (interleaved != null) {
                interleaved.run();
            }
        }

        /**
         * Returns the image this owner shows last in a slot.
         *
         * @param kind The slot.
         * @return The image, or null when the slot never received one.
         */
        byte[] shown(int kind) {
            for (int i = kinds.size() - 1; i >= 0; i--) {
                if (kinds.get(i) == kind) {
                    return images.get(i);
                }
            }
            return null;
        }
    }

    /**
     * A dashboard owner that posts each delivery to the UI thread and decodes it there, as
     * {@code ExternalDisplayController.artwork} does.
     */
    private static final class Display implements DashboardArtwork.Sink {
        /** The images this owner shows. */
        final DashboardArtwork.Cursor cursor = new DashboardArtwork.Cursor();
        /** The UI thread queue. */
        final ArrayDeque<Runnable> ui;
        /** The live external output setting, which Unity switches from its own thread. */
        final boolean[] output;
        /** The decoded images, in decode order. */
        final List<byte[]> decoded = new ArrayList<>();

        /**
         * Creates the owner.
         *
         * @param ui The UI thread queue.
         * @param output The live external output setting.
         */
        Display(ArrayDeque<Runnable> ui, boolean[] output) {
            this.ui = ui;
            this.output = output;
        }

        @Override
        public void artwork(int kind, byte[] png) {
            ui.add(() -> {
                if (DashboardArtwork.decodes(cursor, kind, output[0])) {
                    decoded.add(png);
                }
            });
        }

        /**
         * Runs the replay of {@code AndroidControllerBridge.syncArtwork}, reading the live setting.
         *
         * @param cache The artwork cache.
         * @return The number of sent slots.
         */
        int sync(DashboardArtwork cache) {
            return cache.sync(cursor, output[0], this);
        }
    }

    /**
     * Drains a UI thread queue.
     *
     * @param ui The queue.
     */
    private static void drain(ArrayDeque<Runnable> ui) {
        while (!ui.isEmpty()) {
            ui.poll().run();
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        DashboardArtwork artwork = new DashboardArtwork();
        Session empty = new Session();
        check(artwork.sync(empty.cursor, true, empty) == 0, "nothing is replayed before Unity sent artwork");
        // AndroidControllerBridge.ARTWORK_COVER and ARTWORK_GRAPH, which Unity sends.
        check(DashboardArtwork.COVER == 0 && DashboardArtwork.GRAPH == 1, "the slots match the bridge constants");

        byte[] oldCover = {1};
        byte[] cover = {2, 3};
        byte[] graph = {4};
        check(artwork.retain(DashboardArtwork.COVER, oldCover), "the cover is kept");
        check(artwork.retain(DashboardArtwork.COVER, cover), "a newer cover replaces it");
        check(artwork.retain(DashboardArtwork.GRAPH, graph), "the graph is kept");
        check(!artwork.retain(2, graph) && !artwork.retain(-1, graph), "unknown slots are rejected");

        // The Activity is recreated: its replacement session receives both images.
        Session recreated = new Session();
        check(artwork.sync(recreated.cursor, true, recreated) == 2, "both slots are replayed into the new session");
        check(recreated.kinds.equals(List.of(DashboardArtwork.COVER, DashboardArtwork.GRAPH)), "cover, then graph");
        check(recreated.images.get(0) == cover && recreated.images.get(1) == graph, "the latest images are replayed");
        check(artwork.sync(recreated.cursor, true, recreated) == 0, "an image already shown is not decoded again");

        check(artwork.retain(DashboardArtwork.COVER, new byte[0]), "an empty image clears the cover");
        check(artwork.sync(recreated.cursor, true, recreated) == 1 && recreated.shown(DashboardArtwork.COVER).length == 0,
            "a session showing a cover receives the clear");
        Session another = new Session();
        check(artwork.sync(another.cursor, true, another) == 1 && another.kinds.equals(List.of(DashboardArtwork.GRAPH)),
            "a cleared slot is not replayed");
        artwork.retain(DashboardArtwork.GRAPH, null);
        Session none = new Session();
        check(artwork.sync(none.cursor, true, none) == 0, "null clears a slot as well");

        // Review case M8 (a): graph 2 is accepted while the replacement Activity's session replays graph 1. Unity's
        // delivery is posted to the UI thread and runs after the replay; the new dashboard ends on graph 2.
        DashboardArtwork race = new DashboardArtwork();
        byte[] graph1 = {11};
        byte[] graph2 = {12};
        race.retain(DashboardArtwork.GRAPH, graph1);
        ArrayDeque<Runnable> ui = new ArrayDeque<>();
        Session replacement = new Session();
        replacement.duringDelivery = () -> {
            // The Unity thread: setArtwork retains graph 2 and posts its delivery to the UI thread.
            race.retain(DashboardArtwork.GRAPH, graph2);
            ui.add(() -> race.sync(replacement.cursor, true, replacement));
        };
        race.sync(replacement.cursor, true, replacement);
        check(replacement.shown(DashboardArtwork.GRAPH) == graph1, "the replay delivered graph 1 first");
        while (!ui.isEmpty()) {
            ui.poll().run();
        }
        check(replacement.shown(DashboardArtwork.GRAPH) == graph2, "graph 2 is shown after the replay");
        // A delivery of the older image that runs late never overwrites graph 2.
        Session stale = new Session();
        race.sync(stale.cursor, true, stale);
        int before = replacement.kinds.size();
        race.sync(replacement.cursor, true, replacement);
        check(replacement.kinds.size() == before && replacement.shown(DashboardArtwork.GRAPH) == graph2,
            "graph 1 never overwrites graph 2");

        // Review case M8 (b): recreating the Activity with external output off decodes no artwork; switching output on
        // later delivers the cached images once.
        DashboardArtwork cached = new DashboardArtwork();
        cached.retain(DashboardArtwork.COVER, cover);
        cached.retain(DashboardArtwork.GRAPH, graph);
        Session usbOnly = new Session();
        check(cached.sync(usbOnly.cursor, false, usbOnly) == 0 && usbOnly.kinds.isEmpty(),
            "external output off: 0 artwork decode calls");
        cached.retain(DashboardArtwork.GRAPH, graph2);
        check(cached.sync(usbOnly.cursor, false, usbOnly) == 0 && usbOnly.kinds.isEmpty(),
            "a new image while output is off is not decoded either");
        check(cached.sync(usbOnly.cursor, true, usbOnly) == 2 && usbOnly.shown(DashboardArtwork.GRAPH) == graph2,
            "switching output on delivers the latest images");

        // Review case M8 (c): a replay queued before Unity switched external output off runs after the switch.
        DashboardArtwork replayed = new DashboardArtwork();
        replayed.retain(DashboardArtwork.COVER, cover);
        replayed.retain(DashboardArtwork.GRAPH, graph);
        ArrayDeque<Runnable> queue = new ArrayDeque<>();
        boolean[] output = {true};
        Display display = new Display(queue, output);
        // setArtwork or setExternalDisplay posted the replay; output is switched off before the UI thread drains.
        queue.add(() -> display.sync(replayed));
        output[0] = false;
        drain(queue);
        check(display.decoded.isEmpty(), "a replay that runs after output off: 0 PNG decodes");
        // The replay already ran and posted its decodes when output is switched off.
        output[0] = true;
        check(display.sync(replayed) == 2 && queue.size() == 2, "the replay posts both decodes");
        output[0] = false;
        drain(queue);
        check(display.decoded.isEmpty(), "decodes queued before output off: 0 PNG decodes");
        output[0] = true;
        check(display.sync(replayed) == 2, "switching output on again sends the dropped slots again");
        drain(queue);
        check(display.decoded.size() == 2 && display.decoded.get(0) == cover && display.decoded.get(1) == graph,
            "the dropped images are decoded once output is on");
        check(display.sync(replayed) == 0, "a decoded image is not sent again");
        // A slot cleared while its dropped image waits reaches the owner as a clear.
        output[0] = true;
        replayed.retain(DashboardArtwork.COVER, graph2);
        display.sync(replayed);
        output[0] = false;
        drain(queue);
        replayed.retain(DashboardArtwork.COVER, null);
        output[0] = true;
        check(display.sync(replayed) == 1, "the cleared slot is sent to the owner");
        drain(queue);
        check(display.decoded.get(display.decoded.size() - 1).length == 0, "the owner clears the cover");
        System.out.println("DashboardArtwork: " + checks + " checks passed");
    }
}
