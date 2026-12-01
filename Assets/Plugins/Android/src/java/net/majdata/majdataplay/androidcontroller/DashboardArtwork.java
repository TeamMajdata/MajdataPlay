package net.majdata.majdataplay.androidcontroller;

/**
 * The latest song cover and density graph Unity sent, kept for the process like the dashboard text and layout, so that
 * the session of a recreated Activity shows them again. No Android dependencies; thread-safe.
 *
 * <p>Every retained image gets a new sequence number. A dashboard owner only ever receives the latest image of a slot
 * through {@link #sync}, and only when it is newer than the one it already shows, so an older image can never
 * overwrite a newer one, also while an Activity is being replaced.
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

    /** The sequence number of no image; a new owner shows nothing yet. */
    static final long NONE = 0;
    /**
     * The sequence number of a slot whose delivery was dropped because output was switched off; older than every
     * image, so the next {@link #sync} sends the slot again, and a cleared slot as an empty image.
     */
    private static final long STALE = -1;

    /** The images one dashboard owner shows. Accessed by one thread only, the Android UI thread. */
    static final class Cursor {
        /** The sequence number of the image shown in each slot, or {@link #NONE}. */
        private final long[] shown = new long[2];
    }

    /** The encoded PNG of each slot, or null while the slot is empty. */
    private final byte[][] slots = new byte[2][];
    /** The sequence number of each slot's latest change, or {@link #NONE} before the first one. */
    private final long[] sequences = new long[2];
    /** The last sequence number handed out. */
    private long sequence = NONE;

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
        sequences[kind] = ++sequence;
        return true;
    }

    /**
     * Sends each slot whose latest image is newer than the one a dashboard owner shows. A cleared slot is sent as an
     * empty image only to an owner that shows an image in it. Nothing is sent while external output is off: the
     * dashboard exists only while an external display shows the game, so no image is decoded for nothing, and a later
     * call after output was switched on sends the latest images.
     *
     * @param cursor The images the owner shows; updated with the sent images.
     * @param externalOutput Whether external display output is enabled.
     * @param sink The owner.
     * @return The number of sent slots.
     */
    int sync(Cursor cursor, boolean externalOutput, Sink sink) {
        if (!externalOutput) {
            return 0;
        }
        byte[][] images = new byte[2][];
        long[] changed = new long[2];
        synchronized (this) {
            for (int kind = COVER; kind <= GRAPH; kind++) {
                images[kind] = slots[kind];
                changed[kind] = sequences[kind];
            }
        }
        int sent = 0;
        for (int kind = COVER; kind <= GRAPH; kind++) {
            if (changed[kind] <= cursor.shown[kind]) {
                continue;
            }
            boolean showing = cursor.shown[kind] != NONE;
            cursor.shown[kind] = changed[kind];
            if (images[kind] != null) {
                sink.artwork(kind, images[kind]);
                sent++;
            }
            else if (showing) {
                sink.artwork(kind, new byte[0]);
                sent++;
            }
        }
        return sent;
    }

    /**
     * Decides, on the UI thread right before an owner decodes an image {@link #sync} sent it, whether it still does. A
     * delivery the owner posted runs later; once external output was switched off meanwhile it decodes nothing, and the
     * slot is marked stale so that the next {@link #sync} after output was switched on sends its latest image again.
     *
     * @param cursor The images the owner shows.
     * @param kind The delivered slot: {@link #COVER} or {@link #GRAPH}.
     * @param externalOutput Whether external display output is enabled right now.
     * @return True when the owner may decode the image.
     */
    static boolean decodes(Cursor cursor, int kind, boolean externalOutput) {
        if (externalOutput) {
            return true;
        }
        cursor.shown[kind] = STALE;
        return false;
    }
}
