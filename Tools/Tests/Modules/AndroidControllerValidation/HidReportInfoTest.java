package net.majdata.majdataplay.androidcontroller;

/**
 * Checks the HID report descriptor parsing moved from {@code ControllerProfileRegistryTest}: numbered and unnumbered
 * Dao layouts, HidSharp-style lengths that include the report-ID slot, push and pop, long items, and malformed
 * descriptors.
 */
public final class HidReportInfoTest {
    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /**
     * Returns a Dao-style report descriptor: a 7-byte input report and a 25-byte output report.
     *
     * @param numbered Whether report ID 1 is declared.
     * @return The descriptor.
     */
    static byte[] daoReportDescriptor(boolean numbered) {
        byte[] items = {
            0x06, 0x00, (byte) 0xFF, 0x09, 0x01, (byte) 0xA1, 0x01,
            0x75, 0x08, (byte) 0x95, 0x07, 0x09, 0x02, (byte) 0x81, 0x02,
            (byte) 0x95, 0x19, 0x09, 0x03, (byte) 0x91, 0x02,
            (byte) 0xC0,
        };
        if (!numbered) {
            return items;
        }
        byte[] result = new byte[items.length + 2];
        System.arraycopy(items, 0, result, 0, 7);
        result[7] = (byte) 0x85;
        result[8] = 0x01;
        System.arraycopy(items, 7, result, 9, items.length - 7);
        return result;
    }

    public static void main(String[] args) {
        HidReportInfo numbered = HidReportInfo.parse(daoReportDescriptor(true));
        check(numbered != null && numbered.numbered && numbered.inputSizes.get(1) == 7 && numbered.outputSizes.get(1) == 25,
                "numbered Dao report layout");
        check(numbered.firstOutputReportId() == 1 && numbered.maxOutputReportLength() == 26
                && numbered.maxInputReportLength() == 8, "HidSharp-style lengths include the report-ID slot");
        HidReportInfo unnumbered = HidReportInfo.parse(daoReportDescriptor(false));
        check(unnumbered != null && !unnumbered.numbered && unnumbered.inputSizes.get(0) == 7
                && unnumbered.firstOutputReportId() == 0, "unnumbered Dao report layout");
        check(HidReportInfo.parse(new byte[]{0x75}) == null && HidReportInfo.parse(new byte[0]) == null
                && HidReportInfo.parse(null) == null, "malformed report descriptors are rejected");
        check(HidReportInfo.parse(new byte[]{(byte) 0xA4, 0x75, 0x08, (byte) 0x95, 0x10, (byte) 0x81, 0x02, (byte) 0xB4,
                (byte) 0x81, 0x02}).inputSizes.get(0) == 16, "push and pop restore the global state");
        check(HidReportInfo.parse(new byte[]{(byte) 0xB4}) == null, "a pop without a push is malformed");
        check(HidReportInfo.parse(new byte[]{0x09, 0x01}) == null, "a descriptor without reports declares nothing");
        HidReportInfo tiny = HidReportInfo.parse(new byte[]{0x75, 0x08, (byte) 0x95, 0x04, (byte) 0x81, 0x02});
        check(tiny.inputSizes.get(0) == 4 && tiny.outputSizes.isEmpty() && tiny.maxOutputReportLength() == 0,
                "an input-only layout");
        HidReportInfo longItem = HidReportInfo.parse(new byte[]{(byte) 0xFE, 0x02, 0x10, 0x01, 0x02, 0x75, 0x08,
            (byte) 0x95, 0x02, (byte) 0x81, 0x02});
        check(longItem != null && longItem.inputSizes.get(0) == 2, "long items are skipped");
        HidReportInfo bits = HidReportInfo.parse(new byte[]{0x75, 0x01, (byte) 0x95, 0x0C, (byte) 0x81, 0x02});
        check(bits.inputSizes.get(0) == 2, "bit lengths round up to whole bytes");
        HidReportInfo multi = HidReportInfo.parse(new byte[]{(byte) 0x85, 0x03, 0x75, 0x08, (byte) 0x95, 0x02,
            (byte) 0x91, 0x02, (byte) 0x85, 0x02, (byte) 0x95, 0x05, (byte) 0x91, 0x02});
        check(multi.firstOutputReportId() == 2 && multi.maxOutputReportLength() == 6,
                "the lowest output report ID comes first");
        System.out.println("PASS: " + checks + " HID report descriptor checks");
    }
}
