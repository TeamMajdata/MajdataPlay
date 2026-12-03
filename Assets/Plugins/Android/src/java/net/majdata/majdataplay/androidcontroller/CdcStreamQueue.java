package net.majdata.majdataplay.androidcontroller;

/**
 * A preallocated ring of CDC stream chunks between two Unity polls. The reader copies the valid bytes of its reusable
 * read buffer in before the buffer is reused; each chunk keeps its channel slot, handle, arrival order and capture
 * time, down to one-byte chunks. A chunk that does not fit is refused whole, so the caller records a gap for its
 * channel; queued bytes are never overwritten. Not thread-safe: {@link UsbBatchQueue} serializes access. No Android
 * dependency.
 */
final class CdcStreamQueue {
    /** The default capacity in bytes: 4.27 seconds of a 9,600-baud 8N1 stream. */
    static final int DEFAULT_CAPACITY = 4096;

    /** The byte ring. */
    private final byte[] ring;
    /** The slot of each queued chunk. */
    private final int[] slots;
    /** The handle of each queued chunk. */
    private final long[] handles;
    /** The arrival order of each queued chunk. */
    private final long[] orders;
    /** The capture time of each queued chunk. */
    private final long[] captures;
    /** The ring offset of each queued chunk's first byte. */
    private final int[] starts;
    /** The length of each queued chunk. */
    private final int[] lengths;
    /** The index of the oldest chunk. */
    private int firstChunk;
    /** The number of queued chunks. */
    private int chunkCount;
    /** The ring offset of the oldest byte. */
    private int firstByte;
    /** The number of queued bytes. */
    private int byteCount;

    /**
     * Creates a queue.
     *
     * @param capacity The capacity in bytes; also the most chunks, since a chunk holds at least one byte.
     * @throws IllegalArgumentException The capacity is not positive.
     */
    CdcStreamQueue(int capacity) {
        if (capacity < 1) {
            throw new IllegalArgumentException("Capacity must be positive");
        }
        ring = new byte[capacity];
        slots = new int[capacity];
        handles = new long[capacity];
        orders = new long[capacity];
        captures = new long[capacity];
        starts = new int[capacity];
        lengths = new int[capacity];
    }

    /**
     * Queues one chunk.
     *
     * @param order The global arrival order.
     * @param slot The channel slot.
     * @param handle The handle incarnation.
     * @param captureMs The capture time.
     * @param data The source buffer.
     * @param offset The first valid byte.
     * @param length The number of valid bytes; empty chunks are accepted and ignored.
     * @return True when queued; false when the chunk does not fit and was refused whole.
     */
    boolean offer(long order, int slot, long handle, long captureMs, byte[] data, int offset, int length) {
        if (length <= 0) {
            return true;
        }
        if (length > ring.length - byteCount || chunkCount == slots.length) {
            return false;
        }
        int chunk = (firstChunk + chunkCount) % slots.length;
        int start = (firstByte + byteCount) % ring.length;
        int head = Math.min(length, ring.length - start);
        System.arraycopy(data, offset, ring, start, head);
        if (head < length) {
            System.arraycopy(data, offset + head, ring, 0, length - head);
        }
        slots[chunk] = slot;
        handles[chunk] = handle;
        orders[chunk] = order;
        captures[chunk] = captureMs;
        starts[chunk] = start;
        lengths[chunk] = length;
        chunkCount++;
        byteCount += length;
        return true;
    }

    /**
     * Returns whether no chunk is queued.
     *
     * @return True when empty.
     */
    boolean isEmpty() {
        return chunkCount == 0;
    }

    /**
     * Returns the arrival order of the oldest chunk.
     *
     * @return The order, or {@link Long#MAX_VALUE} when empty.
     */
    long peekOrder() {
        return chunkCount == 0 ? Long.MAX_VALUE : orders[firstChunk];
    }

    /**
     * Returns the encoded record length of the oldest chunk.
     *
     * @return The record header plus the chunk length.
     */
    int peekRecordLength() {
        return UsbBatch.RECORD_HEADER_LENGTH + lengths[firstChunk];
    }

    /**
     * Returns the number of queued bytes.
     *
     * @return The byte count.
     */
    int size() {
        return byteCount;
    }

    /**
     * Returns the number of queued chunks.
     *
     * @return The chunk count.
     */
    int chunks() {
        return chunkCount;
    }

    /**
     * Writes the oldest chunk as a stream record and removes it.
     *
     * @param batch The batch.
     * @param offset The record offset.
     * @return The offset after the record.
     */
    int writeOldest(byte[] batch, int offset) {
        int chunk = firstChunk;
        int length = lengths[chunk];
        int start = starts[chunk];
        int payload = offset + UsbBatch.RECORD_HEADER_LENGTH;
        int head = Math.min(length, ring.length - start);
        // The header is written with an empty payload, then the ring bytes are copied in place.
        UsbBatch.writeRecord(batch, offset, UsbBatch.KIND_STREAM_DATA, slots[chunk], handles[chunk], orders[chunk],
                captures[chunk], ring, start, head);
        if (head < length) {
            System.arraycopy(ring, 0, batch, payload + head, length - head);
        }
        UsbBatch.putInt(batch, offset + 28, length);
        firstChunk = (firstChunk + 1) % slots.length;
        chunkCount--;
        firstByte = (firstByte + length) % ring.length;
        byteCount -= length;
        return payload + length;
    }

    /** Drops every queued chunk. */
    void clear() {
        firstChunk = 0;
        chunkCount = 0;
        firstByte = 0;
        byteCount = 0;
    }
}
