package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;

/**
 * The I/O records of one acknowledged output channel, which Unity's managed worker takes with the wakeable
 * {@code waitUsbIo()} call between Unity frames: raw reply chunks, write results, and the opening, closing and failure
 * of the channel's handles. Records keep the handle incarnation they belong to, so late replies of a retired handle
 * are recognizable. While a prearmed terminal step waits for its exact reply, the reply bytes are also collected for
 * it. The replies of the latest managed command are collected as well, so a terminal action first fences them: a
 * delayed reply of a gameplay command can never confirm a terminal step. Readers, the output worker and the UI thread
 * produce; the managed worker consumes. No Android dependency.
 */
final class UsbChannelIo implements UsbOutputWorker.Replies {
    /** The most queued records; later data is counted as a gap. */
    static final int CAPACITY = 1024;
    /** The most reply bytes a terminal step collects. */
    static final int REPLY_CAPACITY = 4096;
    /** How long the line stays quiet after a reply before the reply of a fenced command counts as complete, in ms. */
    static final long FENCE_QUIET_MS = 20;

    /** The channel slot. */
    private final int slot;
    /** The queued records. */
    private final ArrayDeque<UsbRecord> records = new ArrayDeque<>();
    /** The reply bytes collected for a terminal step. */
    private final byte[] collected = new byte[REPLY_CAPACITY];
    /** The number of collected reply bytes. */
    private int collectedLength;
    /** Whether a terminal step collects replies. */
    private boolean collecting;
    /** The bytes received since the latest managed command was written. */
    private final byte[] fenced = new byte[REPLY_CAPACITY];
    /** The number of bytes in {@link #fenced}. */
    private int fencedLength;
    /** The time the latest managed command was written, in nanoseconds, or zero while none is outstanding. */
    private long writtenAt;
    /** The time the latest byte after that write arrived, in nanoseconds. */
    private long repliedAt;
    /** The next sequence number. */
    private long nextOrder = 1;
    /** The bytes or records lost since the last take, or zero. */
    private long lost;
    /** The handle of the first loss. */
    private long lostHandle;
    /** Whether the channel was closed for good. */
    private boolean closed;

    /**
     * Creates the I/O records of a channel.
     *
     * @param slot The channel slot.
     */
    UsbChannelIo(int slot) {
        this.slot = slot;
    }

    /**
     * Queues bytes read from a handle.
     *
     * @param handle The handle incarnation.
     * @param captureMs The capture time.
     * @param data The reader's buffer; copied before this returns.
     * @param offset The first valid byte.
     * @param length The number of valid bytes.
     */
    synchronized void data(long handle, long captureMs, byte[] data, int offset, int length) {
        if (length <= 0) {
            return;
        }
        if (collecting) {
            int kept = Math.min(length, collected.length - collectedLength);
            System.arraycopy(data, offset, collected, collectedLength, kept);
            collectedLength += kept;
        }
        else if (writtenAt != 0) {
            int kept = Math.min(length, fenced.length - fencedLength);
            System.arraycopy(data, offset, fenced, fencedLength, kept);
            fencedLength += kept;
            repliedAt = System.nanoTime();
        }
        byte[] payload = new byte[length];
        System.arraycopy(data, offset, payload, 0, length);
        add(UsbBatch.KIND_STREAM_DATA, handle, captureMs, payload, length);
        notifyAll();
    }

    /**
     * Queues a lifecycle record; never dropped for capacity.
     *
     * @param kind {@link UsbBatch#KIND_OPENED}, {@link UsbBatch#KIND_CLOSED} or {@link UsbBatch#KIND_FAILED}.
     * @param handle The handle incarnation.
     * @param captureMs The event time.
     */
    synchronized void event(int kind, long handle, long captureMs) {
        records.addLast(new UsbRecord(nextOrder++, kind, slot, handle, captureMs, new byte[0]));
        notifyAll();
    }

    /**
     * Queues a write result.
     *
     * @param handle The handle incarnation.
     * @param captureMs The completion time.
     * @param operation The operation Unity supplied.
     * @param status The status.
     * @param returned Bytes the transfer returned, or null.
     */
    synchronized void completed(long handle, long captureMs, long operation, int status, byte[] returned) {
        add(UsbBatch.KIND_OUTPUT_COMPLETED, handle, captureMs, UsbBatch.completion(operation, status, returned), 1);
        notifyAll();
    }

    /**
     * Waits for records and takes them as one batch.
     *
     * @param binding The binding generation written to the header.
     * @param timeoutMs The longest wait in milliseconds; zero does not wait.
     * @param cutoffMs The capture cutoff written to the header.
     * @return The batch, whose record count is zero after a timeout; null once the channel was closed for good and
     *         drained.
     */
    synchronized byte[] take(long binding, long timeoutMs, long cutoffMs) {
        long deadline = System.nanoTime() + Math.max(0, timeoutMs) * 1_000_000L;
        while (records.isEmpty() && lost == 0 && !closed) {
            long left = (deadline - System.nanoTime()) / 1_000_000L;
            if (left <= 0) {
                break;
            }
            try {
                wait(left);
            }
            catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
                break;
            }
        }
        if (closed && records.isEmpty() && lost == 0) {
            return null;
        }
        int size = UsbBatch.HEADER_LENGTH;
        int count = records.size();
        for (UsbRecord record : records) {
            size += record.length();
        }
        UsbRecord gap = null;
        if (lost != 0) {
            gap = new UsbRecord(nextOrder++, UsbBatch.KIND_GAP, slot, lostHandle, cutoffMs, UsbBatch.count(lost));
            size += gap.length();
            count++;
            lost = 0;
        }
        byte[] batch = new byte[size];
        UsbBatch.writeHeader(batch, gap == null ? 0 : UsbBatch.FLAG_RECORDS_DROPPED, 0, 0, binding, 0, 0, cutoffMs,
                count);
        int offset = UsbBatch.HEADER_LENGTH;
        while (!records.isEmpty()) {
            offset = UsbBatch.writeRecord(batch, offset, records.pollFirst());
        }
        if (gap != null) {
            UsbBatch.writeRecord(batch, offset, gap);
        }
        return batch;
    }

    /** Closes the channel for good and wakes every waiter. */
    synchronized void close() {
        closed = true;
        collecting = false;
        notifyAll();
    }

    @Override
    public synchronized void begin() {
        collecting = true;
        collectedLength = 0;
    }

    @Override
    public synchronized void written() {
        writtenAt = System.nanoTime();
        fencedLength = 0;
    }

    @Override
    public synchronized boolean fence(byte[] expected, long windowMs) throws InterruptedException {
        if (writtenAt == 0) {
            return true;
        }
        long end = writtenAt + Math.max(0, windowMs) * 1_000_000L;
        long quiet = FENCE_QUIET_MS * 1_000_000L;
        try {
            while (true) {
                if (expected != null && contains(fenced, fencedLength, expected)) {
                    // The command's own reply, identical to the step's, arrived: later ones belong to the step.
                    return true;
                }
                long now = System.nanoTime();
                if (fencedLength > 0 && now - repliedAt >= quiet) {
                    return true;
                }
                if (closed || now - end >= 0) {
                    // Without any reply the command may still answer during the step: ownership is ambiguous.
                    return fencedLength > 0;
                }
                long until = fencedLength > 0 ? Math.min(end, repliedAt + quiet) : end;
                wait(Math.max(1, (until - now) / 1_000_000L));
            }
        }
        finally {
            writtenAt = 0;
            fencedLength = 0;
        }
    }

    @Override
    public synchronized boolean await(byte[] expected, long deadlineMs) throws InterruptedException {
        long deadline = System.nanoTime() + Math.max(0, deadlineMs) * 1_000_000L;
        try {
            while (!contains(collected, collectedLength, expected)) {
                long left = (deadline - System.nanoTime()) / 1_000_000L;
                if (left <= 0 || closed) {
                    return false;
                }
                wait(left);
            }
            return true;
        }
        finally {
            collecting = false;
        }
    }

    /**
     * Returns whether collected bytes contain a byte sequence.
     *
     * @param buffer The collected bytes.
     * @param length The number of collected bytes.
     * @param expected The sequence.
     * @return True when found.
     */
    private static boolean contains(byte[] buffer, int length, byte[] expected) {
        for (int start = 0; start + expected.length <= length; start++) {
            boolean match = true;
            for (int i = 0; i < expected.length && match; i++) {
                match = buffer[start + i] == expected[i];
            }

            if (match) {
                return true;
            }
        }
        return false;
    }

    /**
     * Queues a record unless the capacity is used up, in which case the amount is counted as lost.
     *
     * @param kind The record kind.
     * @param handle The handle incarnation.
     * @param captureMs The capture time.
     * @param payload The payload.
     * @param amount The amount counted when lost.
     */
    private void add(int kind, long handle, long captureMs, byte[] payload, long amount) {
        if (records.size() >= CAPACITY) {
            if (lost == 0) {
                lostHandle = handle;
            }
            lost += amount;
            return;
        }
        records.addLast(new UsbRecord(nextOrder++, kind, slot, handle, captureMs, payload));
    }
}
