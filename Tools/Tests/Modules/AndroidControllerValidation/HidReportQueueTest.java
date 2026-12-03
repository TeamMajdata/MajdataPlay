package net.majdata.majdataplay.androidcontroller;

import java.util.List;

/**
 * Checks that every raw HID report reaches Unity in order with its binding generation, the bounded overflow with its
 * gap, reports longer than 255 bytes, the release flags of a new binding, a reattachment, a lost binding and the
 * background, and the owned key events with their text-focus muting and the authoritative key state after a key
 * overflow.

 */
public final class HidReportQueueTest {
    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    private static UsbBatchTestSupport.Batch drain(UsbBatchQueue queue) {
        return UsbBatchTestSupport.decode(queue.drain(100, 0));
    }

    public static void main(String[] args) {
        UsbBatchQueue queue = new UsbBatchQueue(4, 64);
        UsbBatchTestSupport.Batch batch = drain(queue);
        check(batch.records.isEmpty() && batch.binding == 0 && batch.flags == UsbBatch.FLAG_INPUT_OPEN,
                "an idle queue returns a header without a binding");
        queue.hidReport(0, 0, 1, 1, new byte[]{1}, 1);
        check(drain(queue).records.isEmpty(), "reports without a binding are discarded");

        queue.bind(5, 11);
        batch = drain(queue);
        check(batch.binding == 5 && batch.attachment == 11, "the batch carries the binding and attachment");
        check(batch.flags == (UsbBatch.FLAG_RESET | UsbBatch.FLAG_INPUT_OPEN) && batch.records.isEmpty(),
                "a first binding releases the held state without awaiting neutral");
        queue.hidReport(4, 0, 1, 1, new byte[]{1}, 1);
        check(drain(queue).records.isEmpty(), "reports of a previous binding generation are discarded");

        // A press and release between two Unity frames: both reports are delivered, oldest first.
        queue.hidReport(5, 0, 7, 10, new byte[]{0, 1, 0, 0, 0, 0, 1, 0}, 8);
        queue.hidReport(5, 0, 7, 11, new byte[]{0, 0, 0, 0, 0, 0, 0, 0}, 8);
        batch = drain(queue);
        check(batch.flags == UsbBatch.FLAG_INPUT_OPEN && batch.records.size() == 2, "both reports arrive without flags");
        check(batch.records.get(0).payload[1] == 1 && batch.records.get(1).payload[1] == 0, "press before release");
        check(batch.records.get(0).handle == 7 && batch.records.get(0).capture == 10
                && batch.records.get(0).sequence < batch.records.get(1).sequence, "records keep handle, time and order");
        check(drain(queue).records.isEmpty(), "a batch is delivered once");

        // Partial lengths, reports longer than 255 bytes, and empty reports.
        byte[] large = new byte[300];
        for (int i = 0; i < large.length; i++) {
            large[i] = (byte) (i * 7 + 1);
        }
        queue.hidReport(5, 0, 7, 12, new byte[]{1, 2, 3, 4}, 2);
        queue.hidReport(5, 0, 7, 12, large, large.length);
        queue.hidReport(5, 0, 7, 12, new byte[]{9}, 0);
        List<UsbBatchTestSupport.Record> records = drain(queue).records;
        check(records.size() == 2 && records.get(0).payload.length == 2, "only valid bytes are kept, empty ones ignored");
        check(records.get(1).payload.length == 300 && java.util.Arrays.equals(records.get(1).payload, large),
                "a 300-byte report round-trips whole; its length is never cut to one byte");
        check(HidReportQueue.MAX_REPORT_LENGTH >= 0xFFFF, "the report length is not limited to 255 bytes");

        // Overflow: drop the queued reports, keep the newest and emit one gap before it.
        for (int i = 0; i < 5; i++) {
            queue.hidReport(5, 1, 8, 20 + i, new byte[]{(byte) i}, 1);
        }
        batch = drain(queue);
        check((batch.flags & UsbBatch.FLAG_RECORDS_DROPPED) != 0, "overflow flags the drop");
        check(batch.records.size() == 2 && batch.records.get(0).kind == UsbBatch.KIND_GAP
                && batch.records.get(0).slot == 1 && UsbBatch.getInt(batch.records.get(0).payload, 0) == 4,
                "a gap counts the dropped reports of the channel");
        check(batch.records.get(1).kind == UsbBatch.KIND_HID_REPORT && batch.records.get(1).payload[0] == 4,
                "overflow keeps the newest report after the gap");

        // Lifecycle and completion records keep their own capacity and order.
        queue.lifecycle(5, UsbBatch.KIND_OPENED, 2, 9, 30);
        queue.hidReport(5, 0, 7, 31, new byte[]{3}, 1);
        queue.completed(5, 0, 7, 32, 77, UsbBatch.STATUS_FAILED, null);
        records = drain(queue).records;
        check(records.size() == 3 && records.get(0).kind == UsbBatch.KIND_OPENED
                && records.get(1).kind == UsbBatch.KIND_HID_REPORT && records.get(2).kind == UsbBatch.KIND_OUTPUT_COMPLETED,
                "records of every queue merge in arrival order");
        check(UsbBatch.getLong(records.get(2).payload, 0) == 77 && UsbBatch.getInt(records.get(2).payload, 8) == 1,
                "a completion carries its operation and status");
        queue.lifecycle(4, UsbBatch.KIND_CLOSED, 2, 9, 33);
        check(drain(queue).records.isEmpty(), "a lifecycle record of another binding is discarded");
        for (int i = 0; i < UsbBatchQueue.EVENT_CAPACITY + 3; i++) {
            queue.completed(5, 0, 7, 40, i, UsbBatch.STATUS_OK, null);
        }
        queue.lifecycle(5, UsbBatch.KIND_FAILED, 0, 7, 41);
        batch = drain(queue);
        int completions = 0;
        boolean failed = false;
        boolean gap = false;
        for (UsbBatchTestSupport.Record record : batch.records) {
            completions += record.kind == UsbBatch.KIND_OUTPUT_COMPLETED ? 1 : 0;
            failed |= record.kind == UsbBatch.KIND_FAILED;
            gap |= record.kind == UsbBatch.KIND_GAP;
        }
        check(completions == UsbBatchQueue.EVENT_CAPACITY && gap && failed,
                "completions beyond the capacity become a gap; a lifecycle record is never dropped");

        // A lost binding delivers its accepted reports once more in its final batch, then releases the held state.
        queue.hidReport(5, 0, 7, 50, new byte[]{7}, 1);
        queue.unbind();
        batch = drain(queue);
        check(batch.records.size() == 1 && batch.binding == 5 && (batch.flags & UsbBatch.FLAG_UNBOUND) != 0,
                "the final batch of a lost binding keeps its accepted report");
        queue.hidReport(5, 0, 7, 51, new byte[]{8}, 1);
        batch = drain(queue);
        check(batch.records.isEmpty() && batch.binding == 0 && (batch.flags & UsbBatch.FLAG_RESET) != 0,
                "a lost binding releases the held state and accepts nothing more");

        // A same-attachment rebind is a bare reset; a physical reattachment also awaits neutral.
        queue.bind(6, 11);
        check(drain(queue).flags == (UsbBatch.FLAG_RESET | UsbBatch.FLAG_INPUT_OPEN), "a bare rebind is a reset");
        queue.unbind();
        queue.bind(7, 12);
        check(drain(queue).flags == (UsbBatch.FLAG_RESET | UsbBatch.FLAG_AWAIT_NEUTRAL | UsbBatch.FLAG_INPUT_OPEN),
                "a physical reattachment resets and awaits a neutral report");

        // Background: input is discarded; the return releases and requires a neutral report.
        queue.hidReport(7, 0, 9, 60, new byte[]{5}, 1);
        queue.foreground(false);
        queue.hidReport(7, 0, 9, 61, new byte[]{6}, 1);
        queue.lifecycle(7, UsbBatch.KIND_OPENED, 1, 10, 62);
        batch = drain(queue);
        check(batch.flags == UsbBatch.FLAG_RESET && batch.records.size() == 1
                && batch.records.get(0).kind == UsbBatch.KIND_OPENED,
                "background input is discarded and released; lifecycle records survive");
        queue.foreground(true);
        queue.hidReport(7, 0, 9, 63, new byte[]{8}, 1);
        batch = drain(queue);
        check(batch.flags == (UsbBatch.FLAG_RESET | UsbBatch.FLAG_AWAIT_NEUTRAL | UsbBatch.FLAG_INPUT_OPEN)
                && batch.records.size() == 1 && batch.records.get(0).payload[0] == 8,
                "the return to the foreground waits for a neutral report");
        queue.foreground(true);
        check(drain(queue).flags == UsbBatch.FLAG_INPUT_OPEN, "an unchanged foreground flags nothing");

        // Owned keys: a quick tap keeps both edges; muting removes an undrained press without a click.
        queue.key(0, true, 70);
        queue.key(0, false, 71);
        records = drain(queue).records;
        check(records.size() == 2 && records.get(0).kind == UsbBatch.KIND_KEY_EVENT && records.get(0).payload[1] == 1
                && records.get(1).payload[1] == 0 && records.get(0).slot == UsbBatchQueue.KEY_SLOT,
                "a quick key tap keeps its press and release");
        queue.key(3, true, 72);
        queue.hidReport(7, 0, 9, 73, new byte[]{1}, 1);
        queue.keyMuted(3, 74);
        records = drain(queue).records;
        check(records.size() == 1 && records.get(0).kind == UsbBatch.KIND_HID_REPORT,
                "muting removes the undrained press and keeps the HID edge");
        queue.key(4, true, 75);
        drain(queue);
        queue.keyMuted(4, 76);
        records = drain(queue).records;
        check(records.size() == 1 && records.get(0).payload[0] == 4 && records.get(0).payload[1] == 0,
                "muting a delivered press releases it");

        // Key overflow: the queued events are replaced by the authoritative held mask, so a dropped key-up never
        // leaves a key held.
        queue.key(2, true, 80);
        drain(queue);
        queue.key(5, true, 81);
        for (int i = 0; i < UsbBatchQueue.KEY_CAPACITY - 2; i++) {
            queue.key(6, i % 2 == 0, 82);
        }
        queue.key(2, false, 83);
        queue.key(7, true, 84);
        batch = drain(queue);
        check((batch.flags & UsbBatch.FLAG_RECORDS_DROPPED) != 0, "a key overflow flags the drop");
        UsbBatchTestSupport.Record state = null;
        int events = 0;
        for (UsbBatchTestSupport.Record record : batch.records) {
            check(record.kind != UsbBatch.KIND_GAP, "a key overflow emits no gap the driver would ignore");
            if (record.kind == UsbBatch.KIND_KEY_STATE) {
                state = record;
            }
            else {
                events++;
            }
        }
        check(state != null && state.slot == UsbBatchQueue.KEY_SLOT && state.payload.length == 4,
                "a key overflow emits one key state record");
        check(UsbBatch.getInt(state.payload, 0) == ((1 << 5) | (1 << 7)),
                "the key state holds 5 and 7 and has released 2, whose key-up was among the replaced events");
        check(events == 0 && batch.records.size() == 1, "the key state replaces every event queued before it");
        queue.unbind();
        queue.bind(9, 12);
        queue.key(3, true, 90);
        for (int i = 0; i < UsbBatchQueue.KEY_CAPACITY; i++) {
            queue.key(4, i % 2 == 0, 91);
        }
        batch = drain(queue);
        state = null;
        for (UsbBatchTestSupport.Record record : batch.records) {
            if (record.kind == UsbBatch.KIND_KEY_STATE) {
                state = record;
            }
        }
        check(state != null && UsbBatch.getInt(state.payload, 0) == (1 << 3),
                "a reset forgets the keys of the previous binding; the mask holds only the new ones");


        try {
            new HidReportQueue(0);
            throw new AssertionError("capacity must be positive");
        }
        catch (IllegalArgumentException expected) {
            checks++;
        }
        System.out.println("PASS: " + checks + " HID report queue checks");
    }
}
