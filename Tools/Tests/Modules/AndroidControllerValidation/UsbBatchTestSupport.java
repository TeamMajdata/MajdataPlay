package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/** Decodes batches in the {@link UsbBatch} format for the Java tests. */
final class UsbBatchTestSupport {
    private UsbBatchTestSupport() {
    }

    /** A decoded batch. */
    static final class Batch {
        int flags;
        long revision;
        long attachment;
        long binding;
        long plan;
        long dashboard;
        int status;
        long cutoff;
        final List<Record> records = new ArrayList<>();
    }

    /** A decoded record. */
    static final class Record {
        int kind;
        int slot;
        long handle;
        long sequence;
        long capture;
        byte[] payload;
    }

    /**
     * Decodes a batch, checking the declared lengths.
     *
     * @param batch The batch.
     * @return The decoded batch.
     */
    static Batch decode(byte[] batch) {
        if (batch.length < UsbBatch.HEADER_LENGTH || batch[0] != UsbBatch.VERSION) {
            throw new AssertionError("malformed batch header");
        }
        Batch result = new Batch();
        result.flags = batch[1] & 0xFF;
        int headerLength = (batch[2] & 0xFF) | ((batch[3] & 0xFF) << 8);
        result.revision = UsbBatch.getLong(batch, 4);
        result.attachment = UsbBatch.getLong(batch, 12);
        result.binding = UsbBatch.getLong(batch, 20);
        result.dashboard = UsbBatch.getLong(batch, 28);
        result.status = UsbBatch.getInt(batch, 36);
        result.cutoff = UsbBatch.getLong(batch, 40);
        result.plan = headerLength >= 60 ? UsbBatch.getLong(batch, 52) : 0;
        int count = UsbBatch.getInt(batch, 48);
        int offset = headerLength;
        for (int i = 0; i < count; i++) {
            Record record = new Record();
            record.kind = batch[offset] & 0xFF;
            record.slot = batch[offset + 1] & 0xFF;
            record.handle = UsbBatch.getLong(batch, offset + 4);
            record.sequence = UsbBatch.getLong(batch, offset + 12);
            record.capture = UsbBatch.getLong(batch, offset + 20);
            int length = UsbBatch.getInt(batch, offset + 28);
            record.payload = new byte[length];
            System.arraycopy(batch, offset + UsbBatch.RECORD_HEADER_LENGTH, record.payload, 0, length);
            result.records.add(record);
            offset += UsbBatch.RECORD_HEADER_LENGTH + length;
        }
        if (offset != batch.length) {
            throw new AssertionError("batch length " + batch.length + " does not match its records " + offset);
        }
        return result;
    }

    /**
     * Parses a hex string with spaces.
     *
     * @param hex The hex string.
     * @return The bytes.
     */
    static byte[] hex(String hex) {
        String[] parts = hex.trim().split("\\s+");
        byte[] bytes = new byte[parts.length];
        for (int i = 0; i < parts.length; i++) {
            bytes[i] = (byte) Integer.parseInt(parts[i], 16);
        }
        return bytes;
    }
}
