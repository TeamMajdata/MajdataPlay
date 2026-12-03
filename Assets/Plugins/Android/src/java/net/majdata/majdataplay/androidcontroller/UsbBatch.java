package net.majdata.majdataplay.androidcontroller;

/**
 * The binary batch format of {@code pollUsb()} and {@code waitUsbIo()}, version {@link #VERSION}, every field
 * little-endian. It matches the C# {@code AndroidUsbBatchCodec} byte for byte; the cross-language golden vector pins
 * it. No Android dependency.
 *
 * <p>Header, {@link #HEADER_LENGTH} bytes: 0 version (u8), 1 flags (u8), 2 header length (u16), 4 catalogue revision
 * (i64), 12 attachment (i64), 20 binding generation (i64), 28 dashboard token (i64), 36 transport status (i32), 40
 * cutoff ms (i64), 48 record count (u32), 52 binding plan ID (i64): the plan ID Unity gave the open plan that created
 * the binding generation, or zero, so Unity attributes every generation to the exact plan Java opened. Record, {@link #RECORD_HEADER_LENGTH} bytes then the payload: 0 kind (u8),
 * 1 channel slot (u8), 2 reserved zero (u16), 4 handle incarnation (i64), 12 sequence (i64), 20 capture ms (i64), 28
 * payload length (u32), 32 payload.
 */
final class UsbBatch {
    /** The batch format version. */
    static final int VERSION = 1;
    /** The length of the batch header. */
    static final int HEADER_LENGTH = 60;
    /** The length of a record header. */
    static final int RECORD_HEADER_LENGTH = 32;

    /** Bytes read from a CDC or raw bulk channel. */
    static final int KIND_STREAM_DATA = 1;
    /** One complete HID input report; byte 0 is the report ID, zero for an unnumbered report. */
    static final int KIND_HID_REPORT = 2;
    /** One owned key event: the managed button slot, then 1 for down or 0 for up. */
    static final int KIND_KEY_EVENT = 3;
    /** Records of the channel were lost; the payload is the 32-bit number of lost records or bytes. */
    static final int KIND_GAP = 4;
    /** The channel was opened with the record's handle incarnation. */
    static final int KIND_OPENED = 5;
    /** The channel's handle was closed. */
    static final int KIND_CLOSED = 6;
    /** The channel's handle failed. */
    static final int KIND_FAILED = 7;
    /** An output operation completed: the 64-bit operation, the 32-bit status, then any returned bytes. */
    static final int KIND_OUTPUT_COMPLETED = 8;
    /**
     * The authoritative held owned keys after key events were lost: the 32-bit little-endian mask by managed button
     * slot. It replaces every key event queued before it.
     */
    static final int KIND_KEY_STATE = 9;

    /** At least one channel lost records. */
    static final int FLAG_RECORDS_DROPPED = 1;
    /** The binding was lost, failed, resumed or replaced: every held control is released first. */
    static final int FLAG_RESET = 2;
    /** Input waits until every required stream reported every control released. */
    static final int FLAG_AWAIT_NEUTRAL = 4;
    /** Gameplay ingress is open: the Activity is resumed and focused. */
    static final int FLAG_INPUT_OPEN = 8;
    /**
     * The final batch of a binding that already ended, such as by an unplug: its records are the ones the binding
     * accepted before it ended, and every control they leave held is released after them.
     */
    static final int FLAG_UNBOUND = 16;

    /** The status of a successful output operation. */
    static final int STATUS_OK = 0;
    /** The status of a failed output operation. */
    static final int STATUS_FAILED = 1;
    /** The status of an output operation that a newer payload or a terminal action superseded. */
    static final int STATUS_SUPERSEDED = 2;

    private UsbBatch() {
    }

    /**
     * Writes a batch header.
     *
     * @param batch The batch; receives {@link #HEADER_LENGTH} bytes at offset zero.
     * @param flags The batch flags.
     * @param revision The catalogue revision.
     * @param attachment The attachment token of the bound device, or zero.
     * @param binding The binding generation, or zero.
     * @param dashboard The live dashboard token, or zero.
     * @param status The transport status code.
     * @param cutoffMs The monotonic capture cutoff.
     * @param count The number of records that follow.
     * @param plan The plan ID of the open plan that created the binding generation, or zero.
     */
    static void writeHeader(byte[] batch, int flags, long revision, long attachment, long binding, long dashboard,
                            int status, long cutoffMs, int count, long plan) {
        batch[0] = (byte) VERSION;
        batch[1] = (byte) flags;
        putShort(batch, 2, HEADER_LENGTH);
        putLong(batch, 4, revision);
        putLong(batch, 12, attachment);
        putLong(batch, 20, binding);
        putLong(batch, 28, dashboard);
        putInt(batch, 36, status);
        putLong(batch, 40, cutoffMs);
        putInt(batch, 48, count);
        putLong(batch, 52, plan);
    }

    /**
     * Writes one record.
     *
     * @param batch The batch.
     * @param offset The record offset.
     * @param record The record.
     * @return The offset after the record.
     */
    static int writeRecord(byte[] batch, int offset, UsbRecord record) {
        return writeRecord(batch, offset, record.kind, record.slot, record.handle, record.sequence, record.captureMs,
                record.payload, 0, record.payload.length);
    }

    /**
     * Writes one record.
     *
     * @param batch The batch.
     * @param offset The record offset.
     * @param kind The record kind.
     * @param slot The channel slot.
     * @param handle The handle incarnation.
     * @param sequence The sequence number.
     * @param captureMs The capture time.
     * @param payload The payload source.
     * @param payloadOffset The first payload byte in {@code payload}.
     * @param length The payload length.
     * @return The offset after the record.
     */
    static int writeRecord(byte[] batch, int offset, int kind, int slot, long handle, long sequence, long captureMs,
                           byte[] payload, int payloadOffset, int length) {
        batch[offset] = (byte) kind;
        batch[offset + 1] = (byte) slot;
        batch[offset + 2] = 0;
        batch[offset + 3] = 0;
        putLong(batch, offset + 4, handle);
        putLong(batch, offset + 12, sequence);
        putLong(batch, offset + 20, captureMs);
        putInt(batch, offset + 28, length);
        System.arraycopy(payload, payloadOffset, batch, offset + RECORD_HEADER_LENGTH, length);
        return offset + RECORD_HEADER_LENGTH + length;
    }

    /**
     * Encodes the payload of an output completion.
     *
     * @param operation The operation.
     * @param status The status.
     * @param returned Bytes returned by the operation, or null.
     * @return The payload.
     */
    static byte[] completion(long operation, int status, byte[] returned) {
        int extra = returned == null ? 0 : returned.length;
        byte[] payload = new byte[12 + extra];
        putLong(payload, 0, operation);
        putInt(payload, 8, status);
        if (extra > 0) {
            System.arraycopy(returned, 0, payload, 12, extra);
        }
        return payload;
    }

    /**
     * Encodes a 32-bit little-endian count, the payload of a gap record.
     *
     * @param count The count, saturated to the 32-bit range.
     * @return The payload.
     */
    static byte[] count(long count) {
        byte[] payload = new byte[4];
        putInt(payload, 0, (int) Math.min(count, 0xFFFFFFFFL));
        return payload;
    }

    /**
     * Writes a little-endian 16-bit value.
     *
     * @param data The destination.
     * @param offset The offset.
     * @param value The value.
     */
    static void putShort(byte[] data, int offset, int value) {
        data[offset] = (byte) value;
        data[offset + 1] = (byte) (value >>> 8);
    }

    /**
     * Writes a little-endian 32-bit value.
     *
     * @param data The destination.
     * @param offset The offset.
     * @param value The value.
     */
    static void putInt(byte[] data, int offset, int value) {
        for (int i = 0; i < 4; i++) {
            data[offset + i] = (byte) (value >>> (8 * i));
        }
    }

    /**
     * Writes a little-endian 64-bit value.
     *
     * @param data The destination.
     * @param offset The offset.
     * @param value The value.
     */
    static void putLong(byte[] data, int offset, long value) {
        for (int i = 0; i < 8; i++) {
            data[offset + i] = (byte) (value >>> (8 * i));
        }
    }

    /**
     * Reads a little-endian 64-bit value.
     *
     * @param data The source.
     * @param offset The offset.
     * @return The value.
     */
    static long getLong(byte[] data, int offset) {
        long value = 0;
        for (int i = 7; i >= 0; i--) {
            value = (value << 8) | (data[offset + i] & 0xFFL);
        }
        return value;
    }

    /**
     * Reads a little-endian 32-bit value.
     *
     * @param data The source.
     * @param offset The offset.
     * @return The value.
     */
    static int getInt(byte[] data, int offset) {
        return (int) (getLong4(data, offset));
    }

    /**
     * Reads four little-endian bytes.
     *
     * @param data The source.
     * @param offset The offset.
     * @return The unsigned value.
     */
    private static long getLong4(byte[] data, int offset) {
        long value = 0;
        for (int i = 3; i >= 0; i--) {
            value = (value << 8) | (data[offset + i] & 0xFFL);
        }
        return value;
    }
}
