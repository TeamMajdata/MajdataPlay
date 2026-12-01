package net.majdata.majdataplay.androidcontroller;

/**
 * The latest song cover and density graph Unity sent, kept for the process like the dashboard text and layout, so that
 * the session of a recreated Activity shows them again. No Android dependencies; thread-safe.
 */
final class DashboardArtwork {
    /** The artwork slot of the song cover. */
    static final int COVER = 0;
    /** The artwork slot of the density graph. */
    static final int GRAPH = 1;

    /** Receives one artwork slot. */
    interface Sink {
        /**
         * Shows one artwork slot.
         *
         * @param kind {@link #COVER} or {@link #GRAPH}.
         * @param png The encoded PNG.
         */
        void artwork(int kind, byte[] png);
    }

    /** The encoded PNG of each slot, or null while the slot is empty. */
    private final byte[][] slots = new byte[2][];

    /**
     * Keeps the latest artwork of a slot.
     *
     * @param kind {@link #COVER} or {@link #GRAPH}.
     * @param png The encoded PNG, or null or an empty array to clear the slot.
     * @return True when the slot exists.
     */
    synchronized boolean retain(int kind, byte[] png) {
        if (kind != COVER && kind != GRAPH) {
            return false;
        }
        slots[kind] = png == null || png.length == 0 ? null : png;
        return true;
    }

    /**
     * Sends every retained slot to a new dashboard owner.
     *
     * @param sink The new owner.
     * @return The number of replayed slots.
     */
    int replay(Sink sink) {
        byte[] cover;
        byte[] graph;
        synchronized (this) {
            cover = slots[COVER];
            graph = slots[GRAPH];
        }
        int replayed = 0;
        if (cover != null) {
            sink.artwork(COVER, cover);
            replayed++;
        }
        if (graph != null) {
            sink.artwork(GRAPH, graph);
            replayed++;
        }
        return replayed;
    }
}
