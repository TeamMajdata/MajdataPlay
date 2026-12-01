package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * Checks that the latest dashboard artwork is kept for the process and replayed into the session of a recreated
 * Activity, so a cover or graph accepted just before the Activity died is never lost.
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

    /** A dashboard owner that records the artwork it receives. */
    private static final class Session implements DashboardArtwork.Sink {
        /** The received slots. */
        final List<Integer> kinds = new ArrayList<>();
        /** The received images. */
        final List<byte[]> images = new ArrayList<>();

        @Override
        public void artwork(int kind, byte[] png) {
            kinds.add(kind);
            images.add(png);
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        DashboardArtwork artwork = new DashboardArtwork();
        check(artwork.replay(new Session()) == 0, "nothing is replayed before Unity sent artwork");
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
        check(artwork.replay(recreated) == 2, "both slots are replayed into the new session");
        check(recreated.kinds.equals(List.of(DashboardArtwork.COVER, DashboardArtwork.GRAPH)), "cover, then graph");
        check(recreated.images.get(0) == cover && recreated.images.get(1) == graph, "the latest images are replayed");

        check(artwork.retain(DashboardArtwork.COVER, new byte[0]), "an empty image clears the cover");
        Session another = new Session();
        check(artwork.replay(another) == 1 && another.kinds.equals(List.of(DashboardArtwork.GRAPH)),
            "a cleared slot is not replayed");
        artwork.retain(DashboardArtwork.GRAPH, null);
        check(artwork.replay(new Session()) == 0, "null clears a slot as well");
        System.out.println("DashboardArtwork: " + checks + " checks passed");
    }
}
