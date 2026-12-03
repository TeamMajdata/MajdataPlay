package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;

/**
 * The I/O records of one acknowledged output channel, which Unity's managed worker takes with the wakeable
 * {@code waitUsbIo()} call between Unity frames: raw reply chunks, write results, and the opening, closing and failure
 * of the channel's handles. Records keep the handle incarnation they belong to, so late replies of a retired handle
 * are recognizable. The output worker of a handle reaches the reply matching through {@link #forHandle(long)}, which
 * gives every handle incarnation a reply state of its own: the outstanding command, the bytes fenced for it and the
 * bytes collected for a terminal step all belong to that handle, so a retired handle's worker that resumes late can
 * never overwrite the current handle's outstanding command, and only bytes read from the current handle are fenced or
 * collected. While a prearmed terminal step waits for its exact reply, the reply bytes are also collected for it. The
 * replies of the latest managed command are collected as well, so a terminal action first fences them: the command's
 * reply counts as complete only once its own expected reply arrived, or once the managed worker settled that very
 * command by its operation. Anything else, such as a stray byte or a valid reply of another command, never completes
 * it, and a command without a complete reply within the window leaves the ownership of later replies ambiguous, so a
 * delayed reply of a gameplay command can never confirm a terminal step. Readers, the output worker, Unity's
 * submissions and the UI thread produce; the managed worker consumes. No Android dependency.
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
    /** The reply state of the newest handle incarnation, or null before the first; guarded by this. */
    private HandleReplies current;
    /** The next sequence number. */
    private long nextOrder = 1;
    /** The bytes or records lost since the last take, or zero. */
    private long lost;
    /** The handle of the first loss. */
    private long lostHandle;
    /** Whether the channel was closed for good. */
    private boolean closed;

    /**
     * The reply matching of one handle incarnation's output worker. Every field is guarded by the enclosing channel's
     * lock, and only bytes read from this incarnation while it is the newest reach it.
     */
    private final class HandleReplies implements UsbOutputWorker.Replies {
        /** The handle incarnation. */
        final long handle;
        /** The reply bytes collected for a terminal step. */
        final byte[] collected = new byte[REPLY_CAPACITY];
        /** The number of collected reply bytes. */
        int collectedLength;
        /** Whether a terminal step collects replies. */
        boolean collecting;
        /** The bytes received since the outstanding command was written. */
        final byte[] fenced = new byte[REPLY_CAPACITY];
        /** The number of bytes in {@link #fenced}. */
        int fencedLength;
        /** The time the outstanding command was written, in nanoseconds, or zero while none is outstanding. */
        long writtenAt;
        /** The operation of the outstanding command. */
        long operation;
        /** The exact reply of the outstanding command, or null when only its settlement completes it. */
        byte[] expected;

        /**
         * Creates the reply matching of a handle.
         *
         * @param handle The handle incarnation.
         */
        HandleReplies(long handle) {
            this.handle = handle;
        }

        @Override
        public void begin() {
            synchronized (UsbChannelIo.this) {
                collecting = true;
                collectedLength = 0;
            }
        }

        @Override
        public void written(long writtenOperation, byte[] expectedReply) {
            synchronized (UsbChannelIo.this) {
                writtenAt = System.nanoTime();
                operation = writtenOperation;
                expected = expectedReply != null && expectedReply.length > 0 ? expectedReply : null;
                fencedLength = 0;
            }
        }

        @Override
        public boolean fence(long windowMs) throws InterruptedException {
            synchronized (UsbChannelIo.this) {
                if (writtenAt == 0) {
                    return true;
                }
                long end = writtenAt + Math.max(0, windowMs) * 1_000_000L;
                try {
                    while (true) {
                        if (writtenAt == 0 || (expected != null && contains(fenced, fencedLength, expected))) {
                            // The command's own reply arrived, or the managed worker settled that command.
                            return true;
                        }
                        long now = System.nanoTime();
                        if (closed || current != this || now - end >= 0) {
                            // Without its own reply the command may still answer during a step: ownership is
                            // ambiguous.
                            return false;
                        }
                        UsbChannelIo.this.wait(Math.max(1, (end - now) / 1_000_000L));
                    }
                }
                finally {
                    writtenAt = 0;
                    expected = null;
                    fencedLength = 0;
                }
            }
        }

        @Override
        public boolean await(byte[] reply, long deadlineMs) throws InterruptedException {
            synchronized (UsbChannelIo.this) {
                long deadline = System.nanoTime() + Math.max(0, deadlineMs) * 1_000_000L;
                try {
                    while (!contains(collected, collectedLength, reply)) {
                        long left = (deadline - System.nanoTime()) / 1_000_000L;
                        if (left <= 0 || closed || current != this) {
                            return false;
                        }
                        UsbChannelIo.this.wait(left);
                    }
                    return true;
                }
                finally {
                    collecting = false;
                }
            }
        }

        /**
         * Keeps bytes read from this handle for the terminal step that collects, otherwise for the outstanding
         * command's fence. Caller holds the channel's lock.
         *
         * @param data The bytes.
         * @param offset The first valid byte.
         * @param length The number of valid bytes.
         */
        void received(byte[] data, int offset, int length) {
            if (collecting) {
                int kept = Math.min(length, collected.length - collectedLength);
                System.arraycopy(data, offset, collected, collectedLength, kept);
                collectedLength += kept;
            }
            else if (writtenAt != 0) {
                int kept = Math.min(length, fenced.length - fencedLength);
                System.arraycopy(data, offset, fenced, fencedLength, kept);
                fencedLength += kept;
            }
        }
    }

    /**
     * Creates the I/O records of a channel.
     *
     * @param slot The channel slot.
     */
    UsbChannelIo(int slot) {
        this.slot = slot;
    }

    /**
     * Returns the reply matching of a new handle incarnation's output worker, which becomes the newest one: the reply
     * matching of every earlier incarnation no longer receives bytes or settlements.
     *
     * @param handle The handle incarnation the worker writes to.
     * @return The reply matching bound to the handle.
     */
    synchronized UsbOutputWorker.Replies forHandle(long handle) {
        current = new HandleReplies(handle);
        notifyAll();
        return current;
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
        HandleReplies matching = current;
        if (matching != null && matching.handle == handle) {
            matching.received(data, offset, length);
        }
        byte[] payload = new byte[length];
        System.arraycopy(data, offset, payload, 0, length);
        add(UsbBatch.KIND_STREAM_DATA, handle, captureMs, payload, length);
        notifyAll();
    }

    /**
     * Records the managed worker's declaration that every reply it waited for on a handle arrived, up to and including
     * the command it names, such as after a whole frame was acknowledged: that command's reply is no longer
     * outstanding, so a terminal action need not fence it. A settlement of another handle, of an earlier command or of
     * a command never written to the current handle settles nothing.
     *
     * @param handle The handle the managed worker writes to.
     * @param operation The operation of the latest command the managed worker wrote to the handle.
     * @return True when that command was the handle's outstanding command.
     */
    synchronized boolean settled(long handle, long operation) {
        HandleReplies matching = current;
        if (matching == null || matching.handle != handle || matching.writtenAt == 0
                || matching.operation != operation) {
            return false;
        }
        matching.writtenAt = 0;
        matching.expected = null;
        matching.fencedLength = 0;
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
                count, 0);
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
        if (current != null) {
            current.collecting = false;
        }
        notifyAll();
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
