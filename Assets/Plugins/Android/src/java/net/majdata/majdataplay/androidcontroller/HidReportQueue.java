package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;
import java.util.Arrays;

/**
 * Buffers every raw HID input report between two Unity polls, so a press and release that both arrive between two
 * frames still reach the shared decoder. The queue is bounded: on overflow it drops the queued reports, keeps the
 * newest one and flags it, so Unity rebuilds its state from that report instead of replaying a gap. Every batch carries
 * the connection generation, and the queue flags every moment the held state must be released: a disconnect, a reader
 * failure, a new connection and a return to the foreground. Reports that arrive while the Activity is in the
 * background are discarded. No Android dependency.
 */
final class HidReportQueue {
    /** The default number of buffered reports. */
    static final int DEFAULT_CAPACITY = 512;
    /** The longest report kept; longer reports are truncated, which the decoders accept. */
    static final int MAX_REPORT_LENGTH = 255;
    /** The batch header length: one flags byte and the big-endian 32-bit connection generation. */
    static final int HEADER_LENGTH = 5;
    /** The batch flag set when reports were dropped; the newest report is still in the batch. */
    static final int FLAG_DROPPED = 1;
    /** The batch flag set when Unity must release every held control before applying the records. */
    static final int FLAG_RESET = 2;
    /** The batch flag set when Unity must see a neutral report before it accepts presses again. */
    static final int FLAG_AWAIT_NEUTRAL = 4;
    /** The generation of a queue without a bound controller. */
    static final int NO_CONNECTION = 0;

    /** The buffered reports, oldest first. */
    private final ArrayDeque<byte[]> reports = new ArrayDeque<>();
    /** The maximum number of buffered reports. */
    private final int capacity;
    /** The flags of the next batch. */
    private int flags;
    /** The generation of the current connection, or {@link #NO_CONNECTION}. */
    private int generation = NO_CONNECTION;
    /** The last generation handed out; never reused, so a reconnect of the same profile changes it. */
    private int lastGeneration;
    /** Whether the Activity is in the foreground, so reports are accepted. */
    private boolean foreground = true;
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
     * Buffers one report of the current connection. Reports are discarded while no controller is bound or the
     * Activity is in the background.
     *
     * @param report The report bytes.
     * @param length The number of valid bytes; reports without bytes are ignored.
     */
    synchronized void offer(byte[] report, int length) {
        if (report == null || length <= 0 || generation == NO_CONNECTION || !foreground) {
            return;
        }
        if (reports.size() >= capacity) {
            dropped += reports.size();
            reports.clear();
            flags |= FLAG_DROPPED;
        }
        reports.addLast(Arrays.copyOf(report, Math.min(length, Math.min(report.length, MAX_REPORT_LENGTH))));
    }

    /**
     * Starts a new connection: drops the reports of the previous one and flags the release of every held control.
     *
     * @return The new connection generation; never {@link #NO_CONNECTION} and never a previous value.
     */
    synchronized int connect() {
        reports.clear();
        lastGeneration++;
        if (lastGeneration == NO_CONNECTION) {
            lastGeneration++;
        }
        generation = lastGeneration;
        flags |= FLAG_RESET;
        return generation;
    }

    /**
     * Ends the connection after a disconnect, a detach or a reader failure: drops every buffered report and flags the
     * release of every held control.
     */
    synchronized void disconnect() {
        reports.clear();
        generation = NO_CONNECTION;
        flags |= FLAG_RESET;
    }

    /**
     * Applies whether the Activity is in the foreground. Leaving it drops the buffered reports and releases the held
     * controls; returning also requires a neutral report, so a control held in the background never presses.
     *
     * @param value Whether the Activity is in the foreground with window focus.
     */
    synchronized void foreground(boolean value) {
        if (value == foreground) {
            return;
        }
        foreground = value;
        reports.clear();
        flags |= value ? FLAG_RESET | FLAG_AWAIT_NEUTRAL : FLAG_RESET;
    }

    /**
     * Takes every buffered report as one batch.
     *
     * @return A {@link #HEADER_LENGTH}-byte header (flags, then the big-endian connection generation) followed by
     *         records of one length byte and that many report bytes, oldest first. The flags are delivered once.
     */
    synchronized byte[] drain() {
        int size = HEADER_LENGTH;
        for (byte[] report : reports) {
            size += 1 + report.length;
        }
        byte[] batch = new byte[size];
        batch[0] = (byte) flags;
        batch[1] = (byte) (generation >>> 24);
        batch[2] = (byte) (generation >>> 16);
        batch[3] = (byte) (generation >>> 8);
        batch[4] = (byte) generation;
        int position = HEADER_LENGTH;
        for (byte[] report : reports) {
            batch[position++] = (byte) report.length;
            System.arraycopy(report, 0, batch, position, report.length);
            position += report.length;
        }
        reports.clear();
        flags = 0;
        return batch;
    }

    /**
     * Returns the generation of the current connection.
     *
     * @return The generation, or {@link #NO_CONNECTION}.
     */
    synchronized int generation() {
        return generation;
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
