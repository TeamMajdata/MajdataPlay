package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;
import java.util.List;

/**
 * The I/O records of one acknowledged output channel, which Unity's managed worker takes with the wakeable
 * {@code waitUsbIo()} call between Unity frames: raw reply chunks, write results, and the opening, closing and failure
 * of the channel's handles. Records keep the handle incarnation they belong to, so late replies of a retired handle
 * are recognizable. The output worker of a handle reaches the reply matching through {@link #forHandle(long)}, which
 * binds it to that handle: only bytes read from the same handle are fenced or collected, so bytes of a retired handle
 * never satisfy a fence or confirm a terminal step. While a prearmed terminal step waits for its exact reply, the reply
 * bytes are also collected for it. The replies of the latest managed command are collected as well, so a terminal
 * action first fences them: the command's reply counts as complete only once it holds a reply that could confirm a
 * terminal step, or once the managed worker declared every reply it waited for received. Anything else, such as a
 * stray byte, never completes it, and a command without a complete reply within the window leaves the ownership of
 * later replies ambiguous, so a delayed reply of a gameplay command can never confirm a terminal step. Readers, the
 * output worker, Unity's submissions and the UI thread produce; the managed worker consumes. No Android dependency.
 */
final class UsbChannelIo {
    /** The most queued records; later data is counted as a gap. */
    static final int CAPACITY = 1024;
    /** The most reply bytes a terminal step collects. */
    static final int REPLY_CAPACITY = 4096;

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
    /** The handle whose bytes a terminal step collects. */
    private long collectingHandle;
    /** The bytes the written handle received since the latest managed command was written. */
    private final byte[] fenced = new byte[REPLY_CAPACITY];
    /** The number of bytes in {@link #fenced}. */
    private int fencedLength;
    /** The time the latest managed command was written, in nanoseconds, or zero while none is outstanding. */
    private long writtenAt;
    /** The handle the latest managed command was written to. */
    private long writtenHandle;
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
     * Returns the reply matching of one handle's output worker.
     *
     * @param handle The handle incarnation the worker writes to.
     * @return The reply matching bound to the handle.
     */
    UsbOutputWorker.Replies forHandle(long handle) {
        return new UsbOutputWorker.Replies() {
            @Override
            public void begin() {
                UsbChannelIo.this.begin(handle);
            }

            @Override
            public void written() {
                UsbChannelIo.this.written(handle);
            }

            @Override
            public boolean fence(List<byte[]> replies, long windowMs) throws InterruptedException {
                return UsbChannelIo.this.fence(handle, replies, windowMs);
            }

            @Override
            public boolean await(byte[] expected, long deadlineMs) throws InterruptedException {
                return UsbChannelIo.this.await(handle, expected, deadlineMs);
            }
        };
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
            if (handle == collectingHandle) {
                int kept = Math.min(length, collected.length - collectedLength);
                System.arraycopy(data, offset, collected, collectedLength, kept);
                collectedLength += kept;
            }
        }
        else if (writtenAt != 0 && handle == writtenHandle) {
            int kept = Math.min(length, fenced.length - fencedLength);
            System.arraycopy(data, offset, fenced, fencedLength, kept);
            fencedLength += kept;
        }
        byte[] payload = new byte[length];
        System.arraycopy(data, offset, payload, 0, length);
        add(UsbBatch.KIND_STREAM_DATA, handle, captureMs, payload, length);
        notifyAll();
    }

    /**
     * Records the managed worker's declaration that every reply it waited for on a handle arrived, such as after a
     * whole frame was acknowledged: no reply of a command written so far is outstanding, so a terminal action need not
     * fence one.
     *
     * @param handle The handle the managed worker writes to.
     * @return True when the handle's latest command was outstanding.
     */
    synchronized boolean settled(long handle) {
        if (writtenAt == 0 || handle != writtenHandle) {
            return false;
        }
        writtenAt = 0;
        fencedLength = 0;
        notifyAll();
        return true;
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

    /**
     * Starts collecting the replies of a handle for a terminal step; earlier bytes are forgotten.
     *
     * @param handle The handle the step is written to.
     */
    private synchronized void begin(long handle) {
        collecting = true;
        collectingHandle = handle;
        collectedLength = 0;
    }

    /**
     * Records that a managed command was written to a handle; its replies are collected until the next fence.
     *
     * @param handle The handle.
     */
    private synchronized void written(long handle) {
        writtenAt = System.nanoTime();
        writtenHandle = handle;
        fencedLength = 0;
    }

    /**
     * Waits until the reply of the latest managed command written to a handle is complete, so none of it can confirm a
     * terminal step, and forgets it. The reply is complete once its bytes hold a reply that could confirm a terminal
     * step, or once the managed worker declared it received; bytes of another handle and bytes that hold no such reply,
     * such as a stray byte, never complete it.
     *
     * @param handle The handle the terminal steps are written to.
     * @param replies The replies of the terminal steps.
     * @param windowMs The longest time a reply may take after its command was written, in milliseconds.
     * @return True when no command was outstanding or its reply completed; false when no complete reply arrived within
     *         the window, so a late reply could still be mistaken for a step's.
     * @throws InterruptedException The wait was interrupted.
     */
    private synchronized boolean fence(long handle, List<byte[]> replies, long windowMs) throws InterruptedException {
        if (writtenAt == 0) {
            return true;
        }
        if (handle != writtenHandle) {
            // The command went to another incarnation; this handle's own commands are settled.
            return true;
        }
        long end = writtenAt + Math.max(0, windowMs) * 1_000_000L;
        try {
            while (true) {
                if (writtenAt == 0 || containsAny(fenced, fencedLength, replies)) {
                    // The command's own reply arrived, or the managed worker declared it received.
                    return true;
                }
                long now = System.nanoTime();
                if (closed || now - end >= 0) {
                    // Without a complete reply the command may still answer during a step: ownership is ambiguous.
                    return false;
                }
                wait(Math.max(1, (end - now) / 1_000_000L));
            }
        }
        finally {
            writtenAt = 0;
            fencedLength = 0;
        }
    }

    /**
     * Waits until the collected replies of a handle contain an expected byte sequence.
     *
     * @param handle The handle the step was written to.
     * @param expected The complete expected reply.
     * @param deadlineMs The longest wait in milliseconds.
     * @return True when the reply arrived in time.
     * @throws InterruptedException The wait was interrupted.
     */
    private synchronized boolean await(long handle, byte[] expected, long deadlineMs) throws InterruptedException {
        long deadline = System.nanoTime() + Math.max(0, deadlineMs) * 1_000_000L;
        try {
            while (collectingHandle != handle || !contains(collected, collectedLength, expected)) {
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
     * Returns whether bytes contain any of several byte sequences.
     *
     * @param buffer The bytes.
     * @param length The number of valid bytes.
     * @param sequences The sequences; empty ones never match.
     * @return True when one is found.
     */
    private static boolean containsAny(byte[] buffer, int length, List<byte[]> sequences) {
        for (byte[] sequence : sequences) {
            if (sequence.length > 0 && contains(buffer, length, sequence)) {
                return true;
            }
        }
        return false;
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
