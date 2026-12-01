package net.majdata.majdataplay.androidcontroller;

import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Arrays;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Checks that the Java batch writer produces the C# golden vector byte for byte. The vector is read from the C#
 * fixture {@code UsbFixtures.GoldenBatchHex} itself, so both languages pin the same bytes.
 */
public final class UsbBatchGoldenTest {
    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /**
     * Reads the C# golden vector.
     *
     * @param project The repository root.
     * @return The bytes.
     * @throws Exception The fixture could not be read.
     */
    private static byte[] golden(String project) throws Exception {
        Path fixture = Paths.get(project, "Tools", "Tests", "Modules", "IOValidation", "AndroidUsbTestSupport.cs");
        String source = new String(Files.readAllBytes(fixture), StandardCharsets.UTF_8);
        Matcher declaration = Pattern.compile("GoldenBatchHex\\s*=([^;]*);", Pattern.DOTALL).matcher(source);
        check(declaration.find(), "the C# fixture declares GoldenBatchHex");
        StringBuilder hex = new StringBuilder();
        Matcher literal = Pattern.compile("\"([^\"]*)\"").matcher(declaration.group(1));
        while (literal.find()) {
            hex.append(literal.group(1)).append(' ');
        }
        return UsbBatchTestSupport.hex(hex.toString());
    }

    public static void main(String[] args) throws Exception {
        byte[] expected = golden(args.length > 0 ? args[0] : ".");
        check(expected.length == 52 + 32 + 9 + 32 + 2, "the golden vector holds a header and two records");

        // The C# vector: revision 0x0102030405060708, attachment 7, binding 3, dashboard 9, status 6 and cutoff 1000,
        // with a touch frame on slot 0 and an IO4 report on slot 1 in arrival order.
        UsbBatchQueue queue = new UsbBatchQueue();
        queue.catalogue(0x0102030405060708L);
        queue.bind(3, 7);
        queue.status(ControllerStatus.CONNECTED);
        byte[] reader = new byte[64];
        byte[] touch = {0x28, 0, 0, 0, 0, 0, 0, 0, 0x29};
        System.arraycopy(touch, 0, reader, 5, touch.length);
        queue.stream(3, 0, 17, 990, reader, 5, touch.length);
        queue.hidReport(3, 1, 18, 995, new byte[]{1, 2}, 2);
        byte[] actual = queue.drain(1000, 9);
        check(Arrays.equals(actual, expected), "the Java batch equals the C# golden vector byte for byte:\n"
                + hexOf(actual) + "\n" + hexOf(expected));

        // The decoded fields agree with the vector's documented meaning.
        UsbBatchTestSupport.Batch batch = UsbBatchTestSupport.decode(actual);
        check(batch.flags == (UsbBatch.FLAG_RESET | UsbBatch.FLAG_INPUT_OPEN), "reset plus open ingress");
        check(batch.records.size() == 2 && batch.records.get(0).kind == UsbBatch.KIND_STREAM_DATA
                && batch.records.get(1).kind == UsbBatch.KIND_HID_REPORT, "stream then report, in arrival order");

        // The flags are delivered once; the next batch has no records.
        batch = UsbBatchTestSupport.decode(queue.drain(1001, 9));
        check(batch.flags == UsbBatch.FLAG_INPUT_OPEN && batch.records.isEmpty() && batch.binding == 3,
                "the next batch keeps the binding without the reset");
        System.out.println("PASS: " + checks + " cross-language batch checks");
    }

    private static String hexOf(byte[] bytes) {
        StringBuilder out = new StringBuilder();
        for (byte value : bytes) {
            out.append(String.format("%02X ", value & 0xFF));
        }
        return out.toString().trim();
    }
}
