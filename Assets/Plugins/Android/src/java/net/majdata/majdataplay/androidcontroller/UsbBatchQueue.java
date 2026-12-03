package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.List;

/**
 * Everything Unity drains with one nonblocking {@code pollUsb()} call per input update: the 512-report HID FIFO, the
 * preallocated 4 KiB CDC stream ring, owned key events, and lifecycle and output completion records with their own
 * capacity. Records of every queue are merged in arrival order. Ingress is gated: data arriving while the Activity is
 * not resumed and focused, or for another binding generation, is discarded. The header flags every moment the held
 * state must be released (a new binding, a reattachment, a lost binding, focus changes) and every lost record. The
 * records a binding accepted before it ended are drained once more as its final batch, so a tap completed right before
 * an unplug still reaches Unity. Readers and the UI thread produce, the Unity thread drains; every member is
 * synchronized. No Android dependency.
 */
final class UsbBatchQueue {
    /** The capacity of lifecycle and output completion records. */
    static final int EVENT_CAPACITY = 256;
    /** The capacity of owned key events. */
    static final int KEY_CAPACITY = 128;
    /** The record slot of owned key events, which belong to no USB channel. */
    static final int KEY_SLOT = 255;

    /** The reports lost by the latest HID overflow; reused. */
    private final List<UsbRecord> lost = new ArrayList<>();
    /** The records queued for the current binding. */
    private Backlog live;
    /**
     * The records of the binding the latest {@link #unbind()} ended, waiting for their final drain while
     * {@link #retiring}; otherwise empty and ready to become {@link #live} at the next retirement.
     */
    private Backlog retired;
    /** Whether {@link #retired} holds the final records of an ended binding that Unity has not drained yet. */
    private boolean retiring;
    /** The flags of the ended binding's final batch, without {@link UsbBatch#FLAG_INPUT_OPEN}. */
    private int retiredFlags;
    /** The attachment of the ended binding. */
    private long retiredAttachment;
    /** The binding generation of the ended binding. */
    private long retiredBinding;
    /** The plan ID of the ended binding. */
    private long retiredPlan;
    /** The next arrival order; also the sequence number of the next record. */
    private long nextOrder = 1;
    /** The flags of the next batch, without {@link UsbBatch#FLAG_INPUT_OPEN}. */
    private int flags;
    /** Whether gameplay ingress is open. */
    private boolean inputOpen = true;
    /** The latest catalogue revision. */
    private long revision;
    /** The bound attachment, or zero. */
    private long attachment;
    /** The attachment of the previous binding, or zero; a different one marks a reattachment. */
    private long previousAttachment;
    /** The binding generation, or zero. */
    private long binding;
    /** The plan ID of the open plan that created the binding generation, or zero. */
    private long plan;
    /** The owned keys held as Unity will see them after the queued key records, by managed button slot. */
    private int keyMask;
    /** The transport status code. */
    private int status;

    /** Creates a queue with the default capacities. */
    UsbBatchQueue() {
        this(HidReportQueue.DEFAULT_CAPACITY, CdcStreamQueue.DEFAULT_CAPACITY);
    }

    /**
     * Creates a queue.
     *
     * @param hidCapacity The HID FIFO capacity in reports.
     * @param cdcCapacity The CDC ring capacity in bytes.
     */
    UsbBatchQueue(int hidCapacity, int cdcCapacity) {
        live = new Backlog(hidCapacity, cdcCapacity);
        retired = new Backlog(hidCapacity, cdcCapacity);
    }

    /**
     * Records the latest catalogue revision.
     *
     * @param value The revision.
     */
    synchronized void catalogue(long value) {
        revision = value;
    }

    /**
     * Sets the transport status code.
     *
     * @param value The status, one of the {@link ControllerStatus} controller codes.
     */
    synchronized void status(int value) {
        status = value;
    }

    /**
     * Returns the transport status code.
     *
     * @return The status.
     */
    synchronized int status() {
        return status;
    }

    /**
     * Starts a binding generation: drops everything queued for the previous one and releases every held control. The
     * final records of a binding that already ended stay for their own drain. A physical reattachment, a different
     * attachment than the previous binding's, also waits for a neutral report.
     *
     * @param generation The binding generation; not zero.
     * @param device The attachment token.
     */
    synchronized void bind(long generation, long device) {
        bind(generation, device, 0);
    }

    /**
     * Starts a binding generation of an open plan: drops everything queued for the previous one and releases every
     * held control. The final records of a binding that already ended stay for their own drain, which comes first.
     * Every batch names the plan's ID with the generation, so Unity attributes the generation to the exact plan that
     * created it. A physical reattachment, a different attachment than the previous binding's, also waits for a
     * neutral report.
     *
     * @param generation The binding generation; not zero.
     * @param device The attachment token.
     * @param planId The plan ID Unity gave the open plan, or zero.
     */
    synchronized void bind(long generation, long device, long planId) {
        clearInput();
        live.events.clear();
        binding = generation;
        plan = planId;
        boolean reattached = previousAttachment != 0 && previousAttachment != device;
        attachment = device;
        previousAttachment = device;
        flags |= UsbBatch.FLAG_RESET | (reattached ? UsbBatch.FLAG_AWAIT_NEUTRAL : 0);
    }

    /**
     * Ends the binding after a detach, a failure or a stop and releases every held control. The input records the
     * binding accepted before it ended, with its lifecycle and completion records, stay queued for one final drain
     * under the binding's generation, flagged {@link UsbBatch#FLAG_UNBOUND}, so Unity still applies a tap completed
     * right before an unplug and then releases what those records leave held. Only one ended binding waits at a time:
     * while its final batch is undrained, a later binding that ends drops its records as before. The batch after the
     * final one, which names no binding or the replacement generation, keeps its own reset and neutral gate.
     */
    synchronized void unbind() {
        if (binding != 0 && inputOpen && !retiring && live.hasInput()) {
            Backlog ended = live;
            live = retired;
            retired = ended;
            retiring = true;
            retiredFlags = flags;
            retiredAttachment = attachment;
            retiredBinding = binding;
            retiredPlan = plan;
            // The lost records belong to the ended binding's final batch; the reset and neutral gate flags stay for
            // whatever binding comes next.
            flags &= ~UsbBatch.FLAG_RECORDS_DROPPED;
        }
        clearInput();
        live.events.clear();
        binding = 0;
        plan = 0;
        attachment = 0;
        flags |= UsbBatch.FLAG_RESET;
    }

    /**
     * Returns the binding generation.
     *
     * @return The generation, or zero.
     */
    synchronized long binding() {
        return binding;
    }

    /**
     * Returns the bound attachment.
     *
     * @return The attachment token, or zero.
     */
    synchronized long attachment() {
        return attachment;
    }

    /**
     * Opens or closes gameplay ingress. Leaving drops queued input and releases the held controls; returning also
     * waits for a neutral report, so a control held meanwhile never presses.
     *
     * @param value Whether the Activity is resumed and its window has focus.
     */
    synchronized void foreground(boolean value) {
        if (value == inputOpen) {
            return;
        }
        inputOpen = value;
        clearInput();
        if (!value) {
            // Leaving drops the final records of an ended binding as well: no queued input survives a pause.
            dropRetired();
        }
        flags |= value ? UsbBatch.FLAG_RESET | UsbBatch.FLAG_AWAIT_NEUTRAL : UsbBatch.FLAG_RESET;
    }

    /**
     * Queues one HID input report of the current binding.
     *
     * @param generation The binding generation of the reader.
     * @param slot The channel slot.
     * @param handle The handle incarnation.
     * @param captureMs The capture time.
     * @param report The report bytes, starting with the report ID.
     * @param length The number of valid bytes.
     */
    synchronized void hidReport(long generation, int slot, long handle, long captureMs, byte[] report, int length) {
        if (!accepts(generation)) {
            return;
        }
        byte[] payload = HidReportQueue.payload(report, length);
        if (payload == null) {
            return;
        }
        live.hid.offer(new UsbRecord(nextOrder++, UsbBatch.KIND_HID_REPORT, slot, handle, captureMs, payload), lost);
        if (!lost.isEmpty()) {
            for (UsbRecord dropped : lost) {
                gap(dropped.slot, dropped.handle, dropped.order, 1);
            }
            lost.clear();
        }
    }

    /**
     * Queues one chunk of a CDC or raw stream of the current binding. A chunk that does not fit is lost with every
     * later chunk of its slot until the next drain, and one gap record counts the lost bytes.
     *
     * @param generation The binding generation of the reader.
     * @param slot The channel slot.
     * @param handle The handle incarnation.
     * @param captureMs The capture time.
     * @param data The reader's buffer; copied before this returns.
     * @param offset The first valid byte.
     * @param length The number of valid bytes.
     */
    synchronized void stream(long generation, int slot, long handle, long captureMs, byte[] data, int offset,
                             int length) {
        if (!accepts(generation) || length <= 0) {
            return;
        }
        long order = nextOrder++;
        if (live.gapOrders[slot] != 0 || !live.cdc.offer(order, slot, handle, captureMs, data, offset, length)) {
            gap(slot, handle, order, length);
        }
    }

    /**
     * Queues an owned key change. When the key queue is full, its events are replaced by one key state record that
     * holds the authoritative held keys, so a lost key-up never leaves a key held.
     *
     * @param buttonSlot The managed button slot.
     * @param down Whether the key was pressed.
     * @param captureMs The capture time.
     */
    synchronized void key(int buttonSlot, boolean down, long captureMs) {
        if (binding == 0 || !inputOpen) {
            return;
        }
        int bit = 1 << buttonSlot;
        keyMask = down ? keyMask | bit : keyMask & ~bit;
        if (live.keys.size() >= KEY_CAPACITY) {
            // A dropped key-up must never leave a key held: the queued events are replaced by the authoritative
            // mask, which already includes this change.
            live.keys.clear();
            live.keys.addLast(new UsbRecord(nextOrder++, UsbBatch.KIND_KEY_STATE, KEY_SLOT, 0, captureMs,
                    UsbBatch.count(keyMask & 0xFFFFFFFFL)));
            flags |= UsbBatch.FLAG_RECORDS_DROPPED;
            return;
        }
        live.keys.addLast(new UsbRecord(nextOrder++, UsbBatch.KIND_KEY_EVENT, KEY_SLOT, 0, captureMs,
                new byte[]{(byte) buttonSlot, (byte) (down ? 1 : 0)}));
    }

    /**
     * Releases an owned key for the game because a text field took focus. A press Unity has not drained yet is
     * removed, so no click is manufactured; otherwise a release is queued. Touch and HID edges stay untouched.
     *
     * @param buttonSlot The managed button slot.
     * @param captureMs The capture time.
     */
    synchronized void keyMuted(int buttonSlot, long captureMs) {
        UsbRecord last = null;
        for (UsbRecord record : live.keys) {
            if (record.kind == UsbBatch.KIND_KEY_EVENT && record.payload[0] == (byte) buttonSlot) {
                last = record;
            }
        }
        if (last != null && last.payload[1] == 1) {
            live.keys.removeLastOccurrence(last);
            keyMask &= ~(1 << buttonSlot);
            return;
        }
        key(buttonSlot, false, captureMs);
    }

    /**
     * Queues a lifecycle record (opened, closed, failed) of the current binding; never dropped for capacity.
     *
     * @param generation The binding generation of the channel.
     * @param kind The record kind.
     * @param slot The channel slot.
     * @param handle The handle incarnation.
     * @param captureMs The event time.
     */
    synchronized void lifecycle(long generation, int kind, int slot, long handle, long captureMs) {
        if (generation == 0 || generation != binding) {
            return;
        }
        live.events.addLast(new UsbRecord(nextOrder++, kind, slot, handle, captureMs, new byte[0]));
    }

    /**
     * Queues an output completion of the current binding. When the event capacity is used up, the completion is
     * dropped and counted as a gap of its slot.
     *
     * @param generation The binding generation of the channel.
     * @param slot The channel slot.
     * @param handle The handle incarnation.
     * @param captureMs The completion time.
     * @param operation The operation Unity supplied.
     * @param result The status, one of the {@code UsbBatch.STATUS_*} constants.
     * @param returned Bytes returned by the operation, or null.
     */
    synchronized void completed(long generation, int slot, long handle, long captureMs, long operation, int result,
                                byte[] returned) {
        if (generation == 0 || generation != binding) {
            return;
        }
        if (live.events.size() >= EVENT_CAPACITY) {
            gap(slot, handle, nextOrder++, 1);
            return;
        }
        live.events.addLast(new UsbRecord(nextOrder++, UsbBatch.KIND_OUTPUT_COMPLETED, slot, handle, captureMs,
                UsbBatch.completion(operation, result, returned)));
    }

    /**
     * Takes everything queued as one batch, oldest record first. The flags are delivered once. The final batch of an
     * ended binding comes first and alone: it names that binding and no catalogue revision, so it selects nothing, and
     * the next drain takes the records and flags queued since.
     *
     * @param cutoffMs The monotonic time up to which the records were captured.
     * @param dashboardToken The diagnostic token of the live external dashboard, or zero.
     * @return The encoded batch.
     */
    synchronized byte[] drain(long cutoffMs, long dashboardToken) {
        if (retiring) {
            retiring = false;
            // The ended binding accepted these records while ingress was open; a pause since would have dropped them.
            int finalFlags = retiredFlags | UsbBatch.FLAG_UNBOUND | UsbBatch.FLAG_INPUT_OPEN;
            return retired.encode(cutoffMs, finalFlags, 0, retiredAttachment, retiredBinding, dashboardToken, status,
                    retiredPlan);
        }
        int batchFlags = flags | (inputOpen ? UsbBatch.FLAG_INPUT_OPEN : 0);
        byte[] batch = live.encode(cutoffMs, batchFlags, revision, attachment, binding, dashboardToken, status, plan);
        flags = 0;
        return batch;
    }

    /**
     * Returns whether input of a binding generation is accepted now.
     *
     * @param generation The generation of the reader.
     * @return True for the current binding while ingress is open.
     */
    private boolean accepts(long generation) {
        return inputOpen && generation != 0 && generation == binding;
    }

    /**
     * Counts lost records or bytes of a slot into its pending gap, which keeps the order of its first loss.
     *
     * @param slot The slot.
     * @param handle The handle incarnation.
     * @param order The arrival order of the first loss.
     * @param amount The lost records or bytes.
     */
    private void gap(int slot, long handle, long order, long amount) {
        if (live.gapOrders[slot] == 0) {
            live.gapOrders[slot] = order;
            live.gapHandles[slot] = handle;
        }
        live.gapCounts[slot] += amount;
        flags |= UsbBatch.FLAG_RECORDS_DROPPED;
    }

    /** Drops queued input and pending gaps of the current binding; lifecycle and completion records stay. */
    private void clearInput() {
        live.clearInput();
        // Every reset releases the owned keys in Unity as well.
        keyMask = 0;
    }

    /** Drops the undrained final records of an ended binding. */
    private void dropRetired() {
        if (retiring) {
            retired.clearInput();
            retired.events.clear();
            retiring = false;
        }
    }

    /**
     * The records queued for one binding: HID reports, stream chunks, lifecycle and output completion records, owned
     * key events and the pending gap of each slot. The owning queue synchronizes every access.
     */
    private static final class Backlog {
        /** The HID input reports. */
        final HidReportQueue hid;
        /** The CDC stream chunks. */
        final CdcStreamQueue cdc;
        /** The lifecycle and output completion records. */
        final ArrayDeque<UsbRecord> events = new ArrayDeque<>();
        /** The owned key events. */
        final ArrayDeque<UsbRecord> keys = new ArrayDeque<>();
        /** The pending gap of each slot: its arrival order, or zero when none. */
        final long[] gapOrders = new long[256];
        /** The handle of each slot's pending gap. */
        final long[] gapHandles = new long[256];
        /** The lost records or bytes of each slot's pending gap. */
        final long[] gapCounts = new long[256];

        /**
         * Creates an empty backlog.
         *
         * @param hidCapacity The HID FIFO capacity in reports.
         * @param cdcCapacity The CDC ring capacity in bytes.
         */
        Backlog(int hidCapacity, int cdcCapacity) {
            hid = new HidReportQueue(hidCapacity);
            cdc = new CdcStreamQueue(cdcCapacity);
        }

        /**
         * Returns whether input is queued: a HID report, a stream chunk, an owned key record or a pending gap.
         *
         * @return True when a drain would deliver an input record.
         */
        boolean hasInput() {
            if (hid.size() > 0 || !cdc.isEmpty() || !keys.isEmpty()) {
                return true;
            }
            for (long order : gapOrders) {
                if (order != 0) {
                    return true;
                }
            }
            return false;
        }

        /** Drops queued input and pending gaps; lifecycle and completion records stay. */
        void clearInput() {
            hid.clear();
            cdc.clear();
            keys.clear();
            for (int slot = 0; slot < gapOrders.length; slot++) {
                gapOrders[slot] = 0;
                gapCounts[slot] = 0;
            }
        }

        /**
         * Takes every queued record as one batch, oldest record first, and leaves the backlog empty.
         *
         * @param cutoffMs The monotonic time up to which the records were captured.
         * @param flags The batch flags.
         * @param revision The catalogue revision.
         * @param attachment The attachment of the binding.
         * @param binding The binding generation.
         * @param dashboardToken The diagnostic token of the live external dashboard, or zero.
         * @param status The transport status code.
         * @param plan The plan ID of the binding.
         * @return The encoded batch.
         */
        byte[] encode(long cutoffMs, int flags, long revision, long attachment, long binding, long dashboardToken,
                      int status, long plan) {
            List<UsbRecord> gaps = new ArrayList<>();
            for (int slot = 0; slot < gapOrders.length; slot++) {
                if (gapOrders[slot] != 0) {
                    gaps.add(new UsbRecord(gapOrders[slot], UsbBatch.KIND_GAP, slot, gapHandles[slot], cutoffMs,
                            UsbBatch.count(gapCounts[slot])));
                    gapOrders[slot] = 0;
                    gapCounts[slot] = 0;
                }
            }
            gaps.sort((left, right) -> Long.compare(left.order, right.order));
            int size = UsbBatch.HEADER_LENGTH + cdc.size() + cdc.chunks() * UsbBatch.RECORD_HEADER_LENGTH;
            int count = cdc.chunks();
            for (UsbRecord record : events) {
                size += record.length();
            }
            for (UsbRecord record : keys) {
                size += record.length();
            }
            for (UsbRecord record : gaps) {
                size += record.length();
            }
            size += hid.encodedLength();
            count += events.size() + keys.size() + gaps.size() + hid.size();
            byte[] batch = new byte[size];
            UsbBatch.writeHeader(batch, flags, revision, attachment, binding, dashboardToken, status, cutoffMs, count,
                    plan);
            int offset = UsbBatch.HEADER_LENGTH;
            int gapIndex = 0;
            while (true) {
                long hidOrder = hid.peek() == null ? Long.MAX_VALUE : hid.peek().order;
                long cdcOrder = cdc.peekOrder();
                long eventOrder = events.isEmpty() ? Long.MAX_VALUE : events.peekFirst().order;
                long keyOrder = keys.isEmpty() ? Long.MAX_VALUE : keys.peekFirst().order;
                long gapOrder = gapIndex < gaps.size() ? gaps.get(gapIndex).order : Long.MAX_VALUE;
                long next = Math.min(Math.min(hidOrder, cdcOrder), Math.min(Math.min(eventOrder, keyOrder), gapOrder));
                if (next == Long.MAX_VALUE) {
                    break;
                }
                if (next == gapOrder) {
                    offset = UsbBatch.writeRecord(batch, offset, gaps.get(gapIndex++));
                }
                else if (next == hidOrder) {
                    offset = UsbBatch.writeRecord(batch, offset, hid.poll());
                }
                else if (next == cdcOrder) {
                    offset = cdc.writeOldest(batch, offset);
                }
                else if (next == eventOrder) {
                    offset = UsbBatch.writeRecord(batch, offset, events.pollFirst());
                }
                else {
                    offset = UsbBatch.writeRecord(batch, offset, keys.pollFirst());
                }
            }
            return batch;
        }
    }
}
