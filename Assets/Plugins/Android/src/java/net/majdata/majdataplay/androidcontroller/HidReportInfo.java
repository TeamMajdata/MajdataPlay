package net.majdata.majdataplay.androidcontroller;

import java.util.Map;
import java.util.TreeMap;

/**
 * The input and output report layout of a HID interface, parsed from its report descriptor. Report sizes exclude the
 * report-ID byte, so a numbered report is one byte longer on the wire than its size here.
 */
final class HidReportInfo {
    /** Whether the descriptor declares report IDs. */
    final boolean numbered;
    /** The input report payload sizes in bytes, keyed by report ID (zero when unnumbered). */
    final Map<Integer, Integer> inputSizes;
    /** The output report payload sizes in bytes, keyed by report ID (zero when unnumbered). */
    final Map<Integer, Integer> outputSizes;
    /** The feature report payload sizes in bytes, keyed by report ID (zero when unnumbered); for diagnostics. */
    final Map<Integer, Integer> featureSizes;

    /**
     * Creates a report layout.
     *
     * @param numbered Whether report IDs are declared.
     * @param inputSizes The input payload sizes by report ID.
     * @param outputSizes The output payload sizes by report ID.
     * @param featureSizes The feature payload sizes by report ID.
     */
    private HidReportInfo(boolean numbered, Map<Integer, Integer> inputSizes, Map<Integer, Integer> outputSizes,
                          Map<Integer, Integer> featureSizes) {
        this.numbered = numbered;
        this.inputSizes = inputSizes;
        this.outputSizes = outputSizes;
        this.featureSizes = featureSizes;
    }

    /**
     * Describes the layout for diagnostics, such as {@code numbered in{1:7} out{1:25} feature{}}: every report ID with
     * its payload size in bytes, excluding the report-ID byte.
     *
     * @return The description.
     */
    String describe() {
        return (numbered ? "numbered" : "unnumbered") + " in" + inputSizes + " out" + outputSizes
            + " feature" + featureSizes;
    }

    /**
     * Returns the first output report ID, as HidSharp's {@code OutputReports.FirstOrDefault()} selects it.
     *
     * @return The lowest output report ID, or zero without output reports or report IDs.
     */
    int firstOutputReportId() {
        if (outputSizes.isEmpty()) {
            return 0;
        }
        return outputSizes.keySet().iterator().next();
    }

    /**
     * Returns the largest output report on the wire, as HidSharp's {@code GetMaxOutputReportLength()} reports it:
     * the payload plus the report-ID slot, which is present for unnumbered reports too.
     *
     * @return The largest output report length, or zero without output reports.
     */
    int maxOutputReportLength() {
        int max = 0;
        for (int size : outputSizes.values()) {
            max = Math.max(max, size + 1);
        }
        return max;
    }

    /**
     * Returns the largest input report on the wire, including the report-ID slot.
     *
     * @return The largest input report length, or zero without input reports.
     */
    int maxInputReportLength() {
        int max = 0;
        for (int size : inputSizes.values()) {
            max = Math.max(max, size + 1);
        }
        return max;
    }

    /**
     * Parses the short items of a HID report descriptor. Global Report Size, Report Count and Report ID items, with
     * Push and Pop, determine the bit length of each Input, Output and Feature report; long items are skipped.
     *
     * @param descriptor The report descriptor bytes.
     * @return The layout, or null when the descriptor is malformed or declares no reports.
     */
    static HidReportInfo parse(byte[] descriptor) {
        if (descriptor == null || descriptor.length == 0) {
            return null;
        }
        Map<Integer, Integer> inputBits = new TreeMap<>();
        Map<Integer, Integer> outputBits = new TreeMap<>();
        Map<Integer, Integer> featureBits = new TreeMap<>();
        int[] stack = new int[3 * 8];
        int depth = 0;
        int reportSize = 0;
        int reportCount = 0;
        int reportId = 0;
        boolean numbered = false;
        int position = 0;
        while (position < descriptor.length) {
            int prefix = descriptor[position] & 0xff;
            if (prefix == 0xfe) {
                if (position + 1 >= descriptor.length) {
                    return null;
                }
                position += 3 + (descriptor[position + 1] & 0xff);
                continue;
            }
            int size = prefix & 3;
            if (size == 3) {
                size = 4;
            }
            if (position + 1 + size > descriptor.length) {
                return null;
            }
            int value = 0;
            for (int i = 0; i < size; i++) {
                value |= (descriptor[position + 1 + i] & 0xff) << (8 * i);
            }
            int tag = prefix & 0xfc;
            if (tag == 0x74) {
                reportSize = value;
            }
            else if (tag == 0x94) {
                reportCount = value;
            }
            else if (tag == 0x84) {
                reportId = value;
                numbered = true;
            }
            else if (tag == 0xa4) {
                if (depth + 3 > stack.length) {
                    return null;
                }
                stack[depth++] = reportSize;
                stack[depth++] = reportCount;
                stack[depth++] = reportId;
            }
            else if (tag == 0xb4) {
                if (depth < 3) {
                    return null;
                }
                reportId = stack[--depth];
                reportCount = stack[--depth];
                reportSize = stack[--depth];
            }
            else if (tag == 0x80) {
                inputBits.merge(reportId, reportSize * reportCount, Integer::sum);
            }
            else if (tag == 0x90) {
                outputBits.merge(reportId, reportSize * reportCount, Integer::sum);
            }
            else if (tag == 0xb0) {
                featureBits.merge(reportId, reportSize * reportCount, Integer::sum);
            }
            position += 1 + size;
        }
        if (inputBits.isEmpty() && outputBits.isEmpty()) {
            return null;
        }
        return new HidReportInfo(numbered, toBytes(inputBits), toBytes(outputBits), toBytes(featureBits));
    }

    /**
     * Converts report bit lengths to whole bytes.
     *
     * @param bits The bit lengths by report ID.
     * @return The byte lengths by report ID, in ascending ID order.
     */
    private static Map<Integer, Integer> toBytes(Map<Integer, Integer> bits) {
        Map<Integer, Integer> bytes = new TreeMap<>();
        for (Map.Entry<Integer, Integer> entry : bits.entrySet()) {
            bytes.put(entry.getKey(), (entry.getValue() + 7) / 8);
        }
        return bytes;
    }
}
