package net.majdata.majdataplay.androidcontroller;

/** One queued batch record. Immutable; the payload is owned by the record. No Android dependency. */
final class UsbRecord {
    /** The global arrival order, which orders records of different queues in one batch. */
    final long order;
    /** The record kind, one of the {@code UsbBatch.KIND_*} constants. */
    final int kind;
    /** The managed channel slot. */
    final int slot;
    /** The handle incarnation. */
    final long handle;
    /** The sequence number. */
    final long sequence;
    /** The monotonic capture time in milliseconds. */
    final long captureMs;
    /** The payload. */
    final byte[] payload;

    /**
     * Creates a record whose sequence is its arrival order.
     *
     * @param order The global arrival order and sequence number.
     * @param kind The record kind.
     * @param slot The channel slot.
     * @param handle The handle incarnation.
     * @param captureMs The capture time.
     * @param payload The payload, owned by the record.
     */
    UsbRecord(long order, int kind, int slot, long handle, long captureMs, byte[] payload) {
        this.order = order;
        this.kind = kind;
        this.slot = slot;
        this.handle = handle;
        this.sequence = order;
        this.captureMs = captureMs;
        this.payload = payload;
    }

    /**
     * Returns the encoded length of the record.
     *
     * @return The record header plus the payload length.
     */
    int length() {
        return UsbBatch.RECORD_HEADER_LENGTH + payload.length;
    }
}
