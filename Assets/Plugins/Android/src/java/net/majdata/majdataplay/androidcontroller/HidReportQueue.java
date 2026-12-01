package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;
import java.util.Iterator;
import java.util.List;

/**
 * Buffers every complete HID input report between two Unity polls, so a press and release that both arrive between
 * two frames still reach the managed decoder. The FIFO is bounded: on overflow it drops the queued reports and keeps
 * the newest, and {@link UsbBatchQueue} emits a gap for each channel that lost reports, so Unity seeds its held state
 * from the retained report instead of replaying a hole. Reports keep their boundaries. Not thread-safe:
 * {@link UsbBatchQueue} serializes access. No Android dependency.
 */
final class HidReportQueue {
    /** The default number of buffered reports. */
    static final int DEFAULT_CAPACITY = 512;
    /**
     * The longest report kept, the largest length a 16-bit transfer reports. Records carry a 32-bit payload length, so
     * a report longer than 255 bytes keeps every byte.
     */
    static final int MAX_REPORT_LENGTH = 0xFFFF;


    /** The buffered reports, oldest first. */
    private final ArrayDeque<UsbRecord> reports = new ArrayDeque<>();
    /** The maximum number of buffered reports. */
    private final int capacity;
    /** The total number of reports dropped by overflow. */
    private long dropped;

    /**
     * Creates a queue.
     *
     * @param capacity The maximum number of buffered reports; at least 1.
     * @throws IllegalArgumentException The capacity is not positive.
     */
    HidReportQueue(int capacity) {
        if (capacity < 1) {
            throw new IllegalArgumentException("Capacity must be positive");
        }
        this.capacity = capacity;
    }

    /**
     * Copies the valid bytes of a report into a record payload.
     *
     * @param report The report bytes.
     * @param length The number of valid bytes.
     * @return The payload, truncated to {@link #MAX_REPORT_LENGTH}, or null for an empty report.
     */
    static byte[] payload(byte[] report, int length) {
        if (report == null || length <= 0) {
            return null;
        }
        int kept = Math.min(length, Math.min(report.length, MAX_REPORT_LENGTH));
        byte[] payload = new byte[kept];
        System.arraycopy(report, 0, payload, 0, kept);
        return payload;
    }

    /**
     * Buffers one report. When the FIFO is full, every queued report is dropped first and moved to {@code lost}.
     *
     * @param record The report record.
     * @param lost Receives the dropped reports in arrival order.
     */
    void offer(UsbRecord record, List<UsbRecord> lost) {
        if (reports.size() >= capacity) {
            dropped += reports.size();
            lost.addAll(reports);
            reports.clear();
        }
        reports.addLast(record);
    }

    /**
     * Returns the oldest report without removing it.
     *
     * @return The report, or null.
     */
    UsbRecord peek() {
        return reports.peekFirst();
    }

    /**
     * Removes the oldest report.
     *
     * @return The report, or null.
     */
    UsbRecord poll() {
        return reports.pollFirst();
    }

    /**
     * Drops the reports of one channel slot.
     *
     * @param slot The slot.
     */
    void clear(int slot) {
        Iterator<UsbRecord> iterator = reports.iterator();
        while (iterator.hasNext()) {
            if (iterator.next().slot == slot) {
                iterator.remove();
            }
        }
    }

    /** Drops every queued report. */
    void clear() {
        reports.clear();
    }

    /**
     * Returns the number of queued reports.
     *
     * @return The count.
     */
    int size() {
        return reports.size();
    }

    /**
     * Returns the encoded length of every queued report record.
     *
     * @return The sum of the record lengths.
     */
    int encodedLength() {
        int length = 0;
        for (UsbRecord record : reports) {
            length += record.length();
        }
        return length;
    }

    /**
     * Returns the number of reports dropped by overflow.
     *
     * @return The total since creation.
     */
    long dropped() {
        return dropped;
    }
}
