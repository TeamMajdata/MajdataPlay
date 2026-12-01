package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;
import java.util.Arrays;

/**
 * Buffers every raw HID input report between two Unity polls, so a press and release that both arrive between two
 * frames still reach the shared decoder. The queue is bounded: on overflow it drops the queued reports, keeps the
 * newest one and flags a resynchronization, so Unity rebuilds its state from that report instead of replaying a gap.
 * No Android dependency.
 */
final class HidReportQueue {
    /** The default number of buffered reports. */
    static final int DEFAULT_CAPACITY = 512;
    /** The longest report kept; longer reports are truncated, which the decoders accept. */
    static final int MAX_REPORT_LENGTH = 255;
    /** The batch flag set when reports were dropped or the stream restarted. */
    static final int FLAG_RESYNC = 1;
    /** The empty batch. */
    private static final byte[] EMPTY = new byte[0];

    /** The buffered reports, oldest first. */
    private final ArrayDeque<byte[]> reports = new ArrayDeque<>();
    /** The maximum number of buffered reports. */
    private final int capacity;
    /** Whether the next batch must carry {@link #FLAG_RESYNC}. */
    private boolean resync;
    /** The total number of reports dropped by overflow. */
    private long dropped;

    /**
     * Creates a queue.
     *
     * @param capacity The maximum number of buffered reports; at least 1.
     * @throws IllegalArgumentException The capacity is not positive.
     */
    HidReportQueue(int capacity) {
        if (capacity < 1) {
            throw new IllegalArgumentException("Capacity must be positive");
        }
        this.capacity = capacity;
    }

    /**
     * Buffers one report.
     *
     * @param report The report bytes.
     * @param length The number of valid bytes; reports without bytes are ignored.
     */
    synchronized void offer(byte[] report, int length) {
        if (report == null || length <= 0) {
            return;
        }
        if (reports.size() >= capacity) {
            dropped += reports.size();
            reports.clear();
            resync = true;
        }
        reports.addLast(Arrays.copyOf(report, Math.min(length, Math.min(report.length, MAX_REPORT_LENGTH))));
    }

    /**
     * Drops every buffered report after the stream ended, and flags a resynchronization for the next batch.
     */
    synchronized void restart() {
        reports.clear();
        resync = true;
    }

    /**
     * Takes every buffered report as one batch.
     *
     * @return An empty array without reports or flags; otherwise a flags byte followed by records of one length byte
     *         and that many report bytes, oldest first.
     */
    synchronized byte[] drain() {
        if (reports.isEmpty() && !resync) {
            return EMPTY;
        }
        int size = 1;
        for (byte[] report : reports) {
            size += 1 + report.length;
        }
        byte[] batch = new byte[size];
        batch[0] = (byte) (resync ? FLAG_RESYNC : 0);
        int position = 1;
        for (byte[] report : reports) {
            batch[position++] = (byte) report.length;
            System.arraycopy(report, 0, batch, position, report.length);
            position += report.length;
        }
        reports.clear();
        resync = false;
        return batch;
    }

    /**
     * Returns the number of reports dropped by overflow.
     *
     * @return The total since creation.
     */
    synchronized long dropped() {
        return dropped;
    }
}
