package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * Checks that every raw HID report reaches Unity in order with the connection generation, the bounded overflow, and
 * the release flags of a disconnect, a reader failure, a reconnect and the background.
 */
public final class HidReportQueueTest {
    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /** Decodes a batch into its flags, its generation and its reports. */
    private static List<byte[]> records(byte[] batch, int[] header) {
        List<byte[]> result = new ArrayList<>();
        check(batch.length >= HidReportQueue.HEADER_LENGTH, "every batch has a header");
        header[0] = batch[0] & 255;
        header[1] = ((batch[1] & 255) << 24) | ((batch[2] & 255) << 16) | ((batch[3] & 255) << 8) | (batch[4] & 255);
        for (int position = HidReportQueue.HEADER_LENGTH; position < batch.length; ) {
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
        int[] header = new int[2];
        List<byte[]> reports = records(queue.drain(), header);
        check(reports.isEmpty() && header[0] == 0 && header[1] == HidReportQueue.NO_CONNECTION,
                "an idle queue returns a header without a connection");
        queue.offer(new byte[]{1}, 1);
        check(records(queue.drain(), header).isEmpty(), "reports without a connection are discarded");

        int first = queue.connect();
        reports = records(queue.drain(), header);
        check(first != HidReportQueue.NO_CONNECTION && header[1] == first, "the batch carries the connection generation");
        check(header[0] == HidReportQueue.FLAG_RESET && reports.isEmpty(), "a new connection releases the held state");

        // A press and release between two Unity frames: both reports are delivered, oldest first.
        queue.offer(new byte[]{0, 1, 0, 0, 0, 0, 1, 0}, 8);
        queue.offer(new byte[]{0, 0, 0, 0, 0, 0, 0, 0}, 8);
        reports = records(queue.drain(), header);
        check(header[0] == 0 && reports.size() == 2, "both reports arrive without flags");
        check(reports.get(0)[1] == 1 && reports.get(1)[1] == 0, "press before release");
        reports = records(queue.drain(), header);
        check(reports.isEmpty() && header[0] == 0 && header[1] == first, "a batch is delivered once; the header stays");

        // Partial lengths and oversize reports.
        queue.offer(new byte[]{1, 2, 3, 4}, 2);
        queue.offer(new byte[300], 300);
        queue.offer(new byte[]{9}, 0);
        reports = records(queue.drain(), header);
        check(reports.size() == 2 && reports.get(0).length == 2 && reports.get(1).length == HidReportQueue.MAX_REPORT_LENGTH,
                "only valid bytes are kept, oversize reports are truncated and empty ones ignored");

        // Overflow: drop the queued reports, keep the newest and flag the drop.
        for (int i = 0; i < 5; i++) {
            queue.offer(new byte[]{(byte) i}, 1);
        }
        reports = records(queue.drain(), header);
        check(header[0] == HidReportQueue.FLAG_DROPPED && reports.size() == 1 && reports.get(0)[0] == 4,
                "overflow keeps the newest report and flags the drop");
        check(queue.dropped() == 4, "dropped reports are counted");

        // A disconnect or a reader failure drops stale reports, ends the generation and releases the held state.
        queue.offer(new byte[]{7}, 1);
        queue.disconnect();
        reports = records(queue.drain(), header);
        check(header[0] == HidReportQueue.FLAG_RESET && header[1] == HidReportQueue.NO_CONNECTION && reports.isEmpty(),
                "a disconnect releases the held state and ends the generation");
        reports = records(queue.drain(), header);
        check(reports.isEmpty() && header[0] == 0 && header[1] == HidReportQueue.NO_CONNECTION,
                "an empty batch after a disconnect still says that nothing is connected");

        // A reconnect of the same profile gets a new generation.
        int second = queue.connect();
        records(queue.drain(), header);
        check(second != first && header[1] == second && header[0] == HidReportQueue.FLAG_RESET,
                "a same-profile reconnect changes the generation");

        // Background: reports are discarded; the return releases and requires a neutral report.
        queue.offer(new byte[]{5}, 1);
        queue.foreground(false);
        queue.offer(new byte[]{6}, 1);
        reports = records(queue.drain(), header);
        check(reports.isEmpty() && header[0] == HidReportQueue.FLAG_RESET, "background reports are discarded and released");
        queue.foreground(true);
        queue.offer(new byte[]{8}, 1);
        reports = records(queue.drain(), header);
        check(header[0] == (HidReportQueue.FLAG_RESET | HidReportQueue.FLAG_AWAIT_NEUTRAL) && reports.size() == 1
                && reports.get(0)[0] == 8 && header[1] == second, "the return to the foreground waits for a neutral report");
        queue.foreground(true);
        check(records(queue.drain(), header).isEmpty() && header[0] == 0, "an unchanged foreground flags nothing");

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
