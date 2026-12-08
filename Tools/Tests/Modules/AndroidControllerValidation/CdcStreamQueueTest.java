package net.majdata.majdataplay.androidcontroller;

import java.util.Arrays;
import java.util.List;

/**
 * Checks the preallocated CDC stream ring and its gaps: bytes are copied before the reader reuses its buffer, chunks
 * keep their slot, handle, order and capture time down to one byte, the ring wraps, an overflow refuses the chunk whole
 * and every later chunk of its slot until the next drain, and other channels keep their bytes. Also checks the I/O
 * records of an acknowledged channel that Unity's managed worker takes with {@code waitUsbIo()}.
 */
public final class CdcStreamQueueTest {
    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    public static void main(String[] args) throws Exception {
        ring();
        gaps();
        channelIo();
        System.out.println("PASS: " + checks + " CDC stream queue checks");
    }

    private static void ring() {
        CdcStreamQueue ring = new CdcStreamQueue(8);
        byte[] reader = {1, 2, 3, 4, 5, 6, 7, 8, 9, 10};
        check(ring.offer(1, 0, 5, 100, reader, 0, 3), "a chunk fits");
        reader[0] = 99;
        check(ring.offer(2, 2, 6, 101, reader, 3, 1) && ring.size() == 4 && ring.chunks() == 2,
                "a one-byte chunk of another slot fits");
        check(!ring.offer(3, 0, 5, 102, reader, 0, 5), "a chunk that does not fit is refused whole");
        check(ring.offer(4, 0, 5, 103, new byte[0], 0, 0) && ring.chunks() == 2, "empty chunks are ignored");
        byte[] batch = new byte[UsbBatch.HEADER_LENGTH + 2 * UsbBatch.RECORD_HEADER_LENGTH + 4];
        UsbBatch.writeHeader(batch, 0, 0, 0, 0, 0, 0, 0, 2, 0);
        int offset = ring.writeOldest(batch, UsbBatch.HEADER_LENGTH);
        offset = ring.writeOldest(batch, offset);
        check(offset == batch.length && ring.isEmpty(), "both chunks are written exactly");
        List<UsbBatchTestSupport.Record> records = UsbBatchTestSupport.decode(batch).records;
        check(Arrays.equals(records.get(0).payload, new byte[]{1, 2, 3}), "the bytes were copied before the reader reused its buffer");
        check(records.get(0).slot == 0 && records.get(0).handle == 5 && records.get(0).capture == 100
                && records.get(0).sequence == 1, "a chunk keeps its slot, handle, time and order");
        check(records.get(1).slot == 2 && records.get(1).payload.length == 1 && records.get(1).payload[0] == 4,
                "a one-byte chunk keeps its byte");

        // The ring wraps around its end without corrupting a chunk.
        CdcStreamQueue wrap = new CdcStreamQueue(8);
        wrap.offer(1, 0, 1, 0, new byte[]{1, 2, 3, 4, 5, 6}, 0, 6);
        byte[] skip = new byte[UsbBatch.HEADER_LENGTH + UsbBatch.RECORD_HEADER_LENGTH + 6];
        wrap.writeOldest(skip, UsbBatch.HEADER_LENGTH);
        check(wrap.offer(2, 0, 1, 0, new byte[]{10, 11, 12, 13, 14}, 0, 5), "a chunk wraps around the ring end");
        byte[] wrapped = new byte[UsbBatch.HEADER_LENGTH + UsbBatch.RECORD_HEADER_LENGTH + 5];
        UsbBatch.writeHeader(wrapped, 0, 0, 0, 0, 0, 0, 0, 1, 0);
        wrap.writeOldest(wrapped, UsbBatch.HEADER_LENGTH);
        check(Arrays.equals(UsbBatchTestSupport.decode(wrapped).records.get(0).payload, new byte[]{10, 11, 12, 13, 14}),
                "a wrapped chunk is reassembled in order");
        try {
            new CdcStreamQueue(0);
            throw new AssertionError("capacity must be positive");
        }
        catch (IllegalArgumentException expected) {
            checks++;
        }
    }

    private static void gaps() {
        // An honored 9,600-baud touch stream averages 16 bytes per 60 Hz frame; the default ring holds over 4 s.
        check(CdcStreamQueue.DEFAULT_CAPACITY / (9600 / 10) >= 4, "the default ring holds four seconds of touch");

        UsbBatchQueue queue = new UsbBatchQueue(512, 16);
        queue.bind(1, 1);
        UsbBatchTestSupport.decode(queue.drain(0, 0));
        byte[] chunk = new byte[10];
        Arrays.fill(chunk, (byte) 0x28);
        queue.stream(1, 0, 3, 10, chunk, 0, 10);
        queue.stream(1, 2, 4, 11, new byte[]{1, 2}, 0, 2);
        queue.stream(1, 0, 3, 12, chunk, 0, 10);
        queue.stream(1, 0, 3, 13, new byte[]{0x29}, 0, 1);
        queue.stream(1, 2, 4, 14, new byte[]{3}, 0, 1);
        UsbBatchTestSupport.Batch batch = UsbBatchTestSupport.decode(queue.drain(20, 0));
        check((batch.flags & UsbBatch.FLAG_RECORDS_DROPPED) != 0, "an overflow flags the drop");
        List<UsbBatchTestSupport.Record> records = batch.records;
        check(records.size() == 4, "two chunks, one gap and the other channel's later byte");
        check(records.get(0).slot == 0 && records.get(0).payload.length == 10, "the retained chunk comes first");
        check(records.get(1).slot == 2 && records.get(1).payload.length == 2, "the other channel keeps its bytes");
        check(records.get(2).kind == UsbBatch.KIND_GAP && records.get(2).slot == 0
                && UsbBatch.getInt(records.get(2).payload, 0) == 11,
                "one gap counts the refused chunk and every later byte of its slot");
        check(records.get(3).slot == 2 && records.get(3).payload[0] == 3,
                "another channel is unaffected by the gap");
        queue.stream(1, 0, 3, 30, new byte[]{5}, 0, 1);
        records = UsbBatchTestSupport.decode(queue.drain(31, 0)).records;
        check(records.size() == 1 && records.get(0).kind == UsbBatch.KIND_STREAM_DATA,
                "after the drain the channel streams again");

        queue.stream(1, 0, 3, 40, chunk, 0, 10);
        queue.foreground(false);
        batch = UsbBatchTestSupport.decode(queue.drain(41, 0));
        check(batch.records.isEmpty(), "focus loss flushes queued stream bytes");
        queue.stream(1, 0, 3, 42, chunk, 0, 10);
        check(UsbBatchTestSupport.decode(queue.drain(43, 0)).records.isEmpty(), "and discards them while closed");
    }

    private static void channelIo() throws Exception {
        UsbChannelIo io = new UsbChannelIo(2);
        long started = System.nanoTime();
        UsbBatchTestSupport.Batch batch = UsbBatchTestSupport.decode(io.take(9, 30, 5));
        check(batch.records.isEmpty() && batch.binding == 9 && System.nanoTime() - started >= 20_000_000L,
                "an idle take waits for its timeout");
        Thread producer = new Thread(() -> {
            try {
                Thread.sleep(20);
            }
            catch (InterruptedException ignored) {
                return;
            }
            io.event(UsbBatch.KIND_OPENED, 11, 1);
            io.data(11, 2, new byte[]{9, 0x7D, 1}, 1, 2);
            io.completed(11, 3, 44, UsbBatch.STATUS_OK, null);
        });
        producer.start();
        started = System.nanoTime();
        byte[] taken = io.take(9, 2000, 5);
        check(System.nanoTime() - started < 1_500_000_000L, "a record wakes the waiting worker");
        producer.join();
        batch = UsbBatchTestSupport.decode(taken);
        if (batch.records.size() < 3) {
            batch.records.addAll(UsbBatchTestSupport.decode(io.take(9, 0, 5)).records);
        }
        check(batch.records.size() == 3 && batch.records.get(0).kind == UsbBatch.KIND_OPENED
                && batch.records.get(0).handle == 11, "the open comes first");
        check(Arrays.equals(batch.records.get(1).payload, new byte[]{0x7D, 1}) && batch.records.get(1).slot == 2,
                "reply bytes are copied with their handle and slot");
        check(UsbBatch.getLong(batch.records.get(2).payload, 0) == 44, "the write result follows");

        // A terminal step finds its exact reply across chunk boundaries.
        UsbOutputWorker.Replies replies = io.forHandle(11);
        replies.begin();
        io.data(11, 6, new byte[]{0x00, (byte) 0xE0, 0x11}, 0, 3);
        io.data(11, 7, new byte[]{0x01, 0x3C}, 0, 2);
        check(replies.await(new byte[]{(byte) 0xE0, 0x11, 0x01, 0x3C}, 100), "a split reply confirms the step");
        replies.begin();
        check(!replies.await(new byte[]{(byte) 0xE0, 0x12}, 30), "a missing reply times out");

        // Bytes of a retired handle never confirm a step of the current handle, nor complete its fence.
        byte[] ack = {(byte) 0xE0, 0x11, 0x01, 0x31};
        replies.begin();
        io.data(10, 8, ack, 0, ack.length);
        check(!replies.await(ack, 30), "a retired handle's reply confirms nothing");
        replies.written(1, ack);
        io.data(10, 9, ack, 0, ack.length);
        io.data(11, 9, new byte[]{0x55}, 0, 1);
        long fenceStarted = System.nanoTime();
        check(!replies.fence(60), "a stray byte and retired replies leave it ambiguous");
        check(System.nanoTime() - fenceStarted >= 50_000_000L, "the fence waited for its window");
        replies.written(2, ack);
        io.data(11, 10, ack, 0, ack.length);
        check(replies.fence(1000), "the command's own reply completes the fence");
        byte[] other = {(byte) 0xE0, 0x11, 0x01, 0x3C};
        replies.written(3, ack);
        io.data(11, 10, other, 0, other.length);
        check(!replies.fence(60), "a valid reply of another command never completes the fence");
        replies.written(4, null);
        io.data(11, 10, ack, 0, ack.length);
        check(!replies.fence(60), "a command without a known reply is completed only by its settlement");
        replies.written(5, ack);
        check(!io.settled(11, 4) && io.settled(11, 5) && replies.fence(1000),
                "a command the managed worker settled by its operation needs no fence");

        // Closing wakes the waiter and ends the channel once drained.
        io.take(9, 0, 5);
        io.close();
        check(io.take(9, 1000, 5) == null, "a closed and drained channel returns null at once");
    }
}
