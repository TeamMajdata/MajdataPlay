package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/** Checks that every raw HID report reaches Unity in order, and the bounded overflow and restart policy. */
public final class HidReportQueueTest {
    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /** Decodes a batch into its flags and reports. */
    private static List<byte[]> records(byte[] batch, int[] flags) {
        List<byte[]> result = new ArrayList<>();
        flags[0] = batch.length == 0 ? -1 : batch[0] & 255;
        for (int position = 1; position < batch.length; ) {
            int length = batch[position++] & 255;
            byte[] report = new byte[length];
            System.arraycopy(batch, position, report, 0, length);
            result.add(report);
            position += length;
        }
        return result;
    }

    public static void main(String[] args) {
        HidReportQueue queue = new HidReportQueue(4);
        int[] flags = new int[1];
        check(queue.drain().length == 0, "nothing to deliver");

        // A press and release between two Unity frames: both reports are delivered, oldest first.
        queue.offer(new byte[]{0, 1, 0, 0, 0, 0, 1, 0}, 8);
        queue.offer(new byte[]{0, 0, 0, 0, 0, 0, 0, 0}, 8);
        List<byte[]> reports = records(queue.drain(), flags);
        check(flags[0] == 0 && reports.size() == 2, "both reports arrive without a resync");
        check(reports.get(0)[1] == 1 && reports.get(1)[1] == 0, "press before release");
        check(queue.drain().length == 0, "a batch is delivered once");

        // Partial lengths and oversize reports.
        queue.offer(new byte[]{1, 2, 3, 4}, 2);
        queue.offer(new byte[300], 300);
        queue.offer(new byte[]{9}, 0);
        reports = records(queue.drain(), flags);
        check(reports.size() == 2 && reports.get(0).length == 2 && reports.get(1).length == HidReportQueue.MAX_REPORT_LENGTH,
                "only valid bytes are kept, oversize reports are truncated and empty ones ignored");

        // Overflow: drop the queued reports, keep the newest and flag a resync.
        for (int i = 0; i < 5; i++) {
            queue.offer(new byte[]{(byte) i}, 1);
        }
        reports = records(queue.drain(), flags);
        check(flags[0] == HidReportQueue.FLAG_RESYNC && reports.size() == 1 && reports.get(0)[0] == 4,
                "overflow keeps the newest report and asks Unity to resynchronize");
        check(queue.dropped() == 4, "dropped reports are counted");

        // A restarted stream drops stale reports and resynchronizes even without new reports.
        queue.offer(new byte[]{7}, 1);
        queue.restart();
        reports = records(queue.drain(), flags);
        check(flags[0] == HidReportQueue.FLAG_RESYNC && reports.isEmpty(), "restart flags a resync");
        check(queue.drain().length == 0, "the resync flag is delivered once");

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
