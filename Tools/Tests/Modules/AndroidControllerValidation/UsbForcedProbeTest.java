package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.Set;

/**
 * Checks the forced HID report probe policy of the candidate rules and the open plan's recheck of a required HID
 * layout: only a rule with an exact vendor and product ID may let the probe claim an interface, the interface numbers
 * are validated and deduplicated, and a plan whose required layout is unavailable or changed, also when only the
 * gameplay input report ID changed, is rejected before anything opens. A layout that changed while the device stayed
 * attached replaces the kept descriptor, so the next selection plans for it and converges.
 */
public final class UsbForcedProbeTest {
    /** The number of passed checks. */
    private static int checks;

    /** Rules with an exact-device forced probe, a plain exact-device rule and a name rule. */
    static final String RULES = "{\"version\":1,\"rules\":["
        + "{\"profile\":\"a\",\"vendorId\":3235,\"productId\":33,\"names\":[]},"
        + "{\"profile\":\"a\",\"vendorId\":-1,\"productId\":-1,\"names\":[\"pad \"]},"
        + "{\"profile\":\"b\",\"vendorId\":3727,\"productId\":4644,\"names\":[],\"hidProbeInterfaces\":[2,0,2]}]}";
    /** A numbered layout: input ID 1 of 7 bytes and output ID 1 of 25 bytes. */
    private static final byte[] LAYOUT = {(byte) 0x85, 1, 0x75, 8, (byte) 0x95, 7, (byte) 0x81, 2, (byte) 0x95, 25,
        (byte) 0x91, 2};

    /**
     * Records one check.
     *
     * @param ok Whether the check passed.
     * @param message The failure message.
     */
    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /**
     * Returns whether an action throws an {@link IllegalArgumentException}.
     *
     * @param action The action.
     * @return True when it threw.
     */
    private static boolean rejects(Runnable action) {
        try {
            action.run();
            return false;
        }
        catch (IllegalArgumentException expected) {
            return true;
        }
    }

    /**
     * Creates a three-interface HID device like the controller whose gameplay interface the kernel driver owns.
     *
     * @param vendor The vendor ID.
     * @param product The product ID.
     * @param layout The gameplay layout, or null when it could not be read.
     * @return The descriptor.
     */
    private static UsbDeviceDescriptor device(int vendor, int product, HidReportInfo layout) {
        List<InterfaceDescriptor> interfaces = new ArrayList<>();
        interfaces.add(new InterfaceDescriptor(0, 0, 3, 0, 0, "Gameplay", -1, layout, Arrays.asList(
            new EndpointDescriptor(0x84, 3, true, 64), new EndpointDescriptor(0x03, 3, false, 64))));
        interfaces.add(new InterfaceDescriptor(1, 0, 3, 0, 0, "Second", -1, null, Arrays.asList(
            new EndpointDescriptor(0x81, 3, true, 64), new EndpointDescriptor(0x02, 3, false, 64))));
        interfaces.add(new InterfaceDescriptor(2, 0, 3, 0, 0, null, -1, null, Arrays.asList(
            new EndpointDescriptor(0x85, 3, true, 64), new EndpointDescriptor(0x06, 3, false, 64))));
        return new UsbDeviceDescriptor("/dev/bus/usb/001/003", vendor, product, null, "Controller", true, interfaces);
    }

    /**
     * Returns the plan of the gameplay HID channel.
     *
     * @param numbered Whether the planned reports are numbered.
     * @param inputLength The planned input length including the report-ID slot.
     * @param outputId The planned output report ID, or -1.
     * @param outputLength The planned output length including the report-ID slot.
     * @return The plan.
     */
    private static UsbOpenPlan plan(boolean numbered, int inputLength, int outputId, int outputLength) {
        return plan(numbered, inputLength, outputId, outputLength, -1, 0);
    }

    /**
     * Returns the plan of the gameplay HID channel with the input report its driver consumes.
     *
     * @param numbered Whether the planned reports are numbered.
     * @param inputLength The planned input length including the report-ID slot.
     * @param outputId The planned output report ID, or -1.
     * @param outputLength The planned output length including the report-ID slot.
     * @param inputId The consumed input report ID, or -1 for any.
     * @param inputMinPayload The fewest payload bytes of the consumed input report.
     * @return The plan.
     */
    private static UsbOpenPlan plan(boolean numbered, int inputLength, int outputId, int outputLength, int inputId,
            int inputMinPayload) {
        return UsbOpenPlan.parse("{\"version\":1,\"profile\":\"b\",\"attachment\":7,\"planId\":3,\"channels\":[{"
            + "\"slot\":0,\"kind\":2,\"interface\":0,\"in\":132,\"out\":3,\"outputPolicy\":" + (outputId >= 0 ? 1 : 0)
            + ",\"hidNumbered\":" + numbered + ",\"hidInputLength\":" + inputLength + ",\"hidInputId\":" + inputId
            + ",\"hidInputMinPayload\":" + inputMinPayload + ",\"hidOutputId\":" + outputId
            + ",\"hidOutputLength\":" + outputLength + "}]}");
    }

    /**
     * Runs the checks.
     *
     * @param args Ignored.
     */
    public static void main(String[] args) {
        rules();
        validation();
        captured();
        inputReportSubstitution();
        changedLayoutConverges();
        System.out.println("PASS: " + checks + " forced HID probe policy checks");
    }

    /** The rules grant forced probes to exact devices only, with valid deduplicated interface numbers. */
    private static void rules() {
        UsbCandidateRules rules = UsbCandidateRules.parse(RULES);
        check(rules.size() == 3, "every rule parses");
        Set<Integer> forced = rules.forcedProbeInterfaces(device(3727, 4644, null));
        check(forced.equals(new java.util.TreeSet<>(Arrays.asList(0, 2))), "the exact device gets 0 and 2 once: " + forced);
        check(rules.forcedProbeInterfaces(device(3727, 4645, null)).isEmpty()
            && rules.forcedProbeInterfaces(device(3728, 4644, null)).isEmpty(), "another product or vendor gets none");
        check(rules.forcedProbeInterfaces(device(3235, 33, null)).isEmpty(), "an exact rule without probes grants none");
        UsbDeviceDescriptor named = new UsbDeviceDescriptor("/dev/n", 1, 2, null, "Pad X", true,
            Collections.<InterfaceDescriptor>emptyList());
        check(rules.candidate(named) && rules.forcedProbeInterfaces(named).isEmpty(), "a name rule never forces a probe");
        // A forced probe on a rule that is not exact is ignored, never widened to every device of the vendor.
        UsbCandidateRules loose = UsbCandidateRules.parse("{\"version\":1,\"rules\":["
            + "{\"profile\":\"c\",\"vendorId\":3727,\"productId\":-1,\"names\":[],\"hidProbeInterfaces\":[0]},"
            + "{\"profile\":\"c\",\"vendorId\":-1,\"productId\":-1,\"names\":[\"controller\"],\"hidProbeInterfaces\":[0]}]}");
        check(loose.candidate(device(3727, 4644, null)) && loose.forcedProbeInterfaces(device(3727, 4644, null)).isEmpty(),
            "only an exact vendor and product ID honors a forced probe");
        check(new UsbCandidateRules.Rule(-1, 5, Collections.<String>emptyList(), Collections.singleton(0))
            .hidProbeInterfaces.isEmpty(), "a rule with only a product ID grants no probe");
        check(rejects(() -> UsbCandidateRules.parse("{\"version\":1,\"rules\":[{\"vendorId\":1,\"productId\":2,"
            + "\"names\":[],\"hidProbeInterfaces\":[256]}]}")), "an interface above 255 is rejected");
        check(rejects(() -> UsbCandidateRules.parse("{\"version\":1,\"rules\":[{\"vendorId\":1,\"productId\":2,"
            + "\"names\":[],\"hidProbeInterfaces\":[-1]}]}")), "a negative interface is rejected");
        check(rejects(() -> UsbCandidateRules.parse("{\"version\":1,\"rules\":[{\"vendorId\":1,\"productId\":2,"
            + "\"names\":[],\"hidProbeInterfaces\":[\"0\"]}]}")), "a non-integer interface is rejected");
        check(rejects(() -> UsbCandidateRules.parse("{\"version\":1,\"rules\":[{\"vendorId\":1,\"productId\":2,"
            + "\"names\":[],\"hidProbeInterfaces\":0}]}")), "a non-array member is rejected");
        check(rejects(() -> new UsbCandidateRules.Rule(1, 2, Collections.<String>emptyList(), Collections.singleton(300))),
            "the rule constructor validates interface numbers too");
        UsbCandidateRules legacy = UsbCandidateRules.parse("{\"version\":1,\"rules\":[{\"vendorId\":3727,"
            + "\"productId\":4644,\"names\":[]}]}");
        check(legacy.candidate(device(3727, 4644, null)) && legacy.forcedProbeInterfaces(device(3727, 4644, null)).isEmpty(),
            "rules without the optional member keep the unclaimed probe");
    }

    /**
     * The real gameplay report descriptor of the controller, read on Android 17 after the scoped claim (63 bytes,
     * 2026-12-03): numbered Input, Output and Feature report ID 1, 63 payload bytes each.
     */
    static final int[] CAPTURED_IF0 = {0x06, 0x41, 0xFF, 0x0A, 0x58, 0x44, 0xA1, 0x01, 0xA1, 0x01, 0x85, 0x01, 0x75, 0x08,
        0x15, 0x00, 0x26, 0xFF, 0x00, 0x95, 0x3F, 0x09, 0x01, 0x81, 0x02, 0xC0, 0xA1, 0x01, 0x85, 0x01, 0x75, 0x08, 0x15,
        0x00, 0x26, 0xFF, 0x00, 0x95, 0x3F, 0x09, 0x01, 0x91, 0x02, 0xC0, 0xA1, 0x01, 0x85, 0x01, 0x75, 0x08, 0x15, 0x00,
        0x26, 0xFF, 0x00, 0x95, 0x3F, 0x09, 0x01, 0xB1, 0x02, 0xC0, 0xC0};

    /** The captured descriptor parses to the layout the device reported, and its plan rechecks cleanly. */
    private static void captured() {
        byte[] bytes = new byte[CAPTURED_IF0.length];
        for (int i = 0; i < bytes.length; i++) {
            bytes[i] = (byte) CAPTURED_IF0[i];
        }
        check(bytes.length == 63, "the captured descriptor has the advertised 63 bytes");
        HidReportInfo layout = HidReportInfo.parse(bytes);
        check(layout != null && layout.numbered && layout.inputSizes.size() == 1 && layout.inputSizes.get(1) == 63
            && layout.outputSizes.size() == 1 && layout.outputSizes.get(1) == 63 && layout.featureSizes.get(1) == 63,
            "the captured layout is numbered ID 1 with 63-byte input, output and feature reports");
        check(layout.maxInputReportLength() == 64 && layout.maxOutputReportLength() == 64,
            "input and output reports are 64 bytes on the wire with their report ID");
        check("numbered in{1=63} out{1=63} feature{1=63}".equals(layout.describe()), "the diagnostic layout text");
        check(plan(true, 64, 1, 64).validate(device(3727, 4644, layout), Collections.singleton(0)) == null,
            "the plan of the captured layout rechecks cleanly");
    }

    /**
     * Review case M3: only the input report ID of the captured layout changes from 1 to 2, keeping its 63-byte payload,
     * while the output and feature reports stay ID 1. The longest input report is unchanged, so only the planned
     * gameplay input report rejects the plan before anything opens; the managed driver would drop every ID 2 report.
     */
    private static void inputReportSubstitution() {
        byte[] bytes = new byte[CAPTURED_IF0.length];
        for (int i = 0; i < bytes.length; i++) {
            bytes[i] = (byte) CAPTURED_IF0[i];
        }
        HidReportInfo original = HidReportInfo.parse(bytes);
        check(bytes[10] == (byte) 0x85 && bytes[11] == 1, "the first report ID item numbers the input report");
        bytes[11] = 2;
        HidReportInfo substituted = HidReportInfo.parse(bytes);
        check("numbered in{2=63} out{1=63} feature{1=63}".equals(substituted.describe())
            && substituted.maxInputReportLength() == original.maxInputReportLength(),
            "the substituted layout keeps the input length: " + substituted.describe());
        Set<Integer> required = Collections.singleton(0);
        UsbOpenPlan gameplay = plan(true, 64, 1, 64, 1, 7);
        check(gameplay.channels.get(0).hidInputId == 1 && gameplay.channels.get(0).hidInputMinPayload == 7,
            "the plan carries the consumed input report ID and its minimum payload");
        check(gameplay.validate(device(3727, 4644, original), required) == null,
            "the captured layout carries gameplay input report 1");
        String rejected = gameplay.validate(device(3727, 4644, substituted), required);
        check(rejected != null && rejected.contains("no longer has input report 1"),
            "a same-length input report ID 2 is rejected before opening: " + rejected);
        String shorter = plan(true, 64, 1, 64, 1, 64).validate(device(3727, 4644, original), required);
        check(shorter != null && shorter.contains("of at least 64 payload bytes"),
            "an input report shorter than the driver needs is rejected: " + shorter);
        check(plan(true, 64, 1, 64).validate(device(3727, 4644, substituted), required) == null,
            "a plan that names no input report keeps the length-only check");
        check(rejects(() -> plan(true, 64, 1, 64, 256, 7)) && rejects(() -> plan(true, 64, 1, 64, 1, -1)),
            "an input report ID above 255 or a negative payload is malformed");
    }

    /**
     * Returns a numbered layout with input report ID 1 of a payload size and a 63-byte output report ID 1.
     *
     * @param inputPayload The input payload size.
     * @return The layout.
     */
    private static HidReportInfo layout(int inputPayload) {
        return HidReportInfo.parse(new byte[]{(byte) 0x85, 1, 0x75, 8, (byte) 0x95, (byte) inputPayload, (byte) 0x81, 2,
            (byte) 0x95, 63, (byte) 0x91, 2});
    }

    /**
     * Returns the plan the managed side computes for a published descriptor: input report 1 at its current length.
     *
     * @param published The published descriptor.
     * @return The plan.
     */
    private static UsbOpenPlan planFor(UsbDeviceDescriptor published) {
        return plan(true, published.interfaces.get(0).hidReports.maxInputReportLength(), 1, 64, 1, 7);
    }

    /**
     * Review case M4: while the controller stays attached, its longest input report changes from 64 to 32 bytes. The
     * binding's recheck reads the new layout and rejects the plan; every later selection must see 32 bytes and plan
     * for them without opening the device for another probe, instead of selecting the kept 64-byte descriptor again.
     */
    private static void changedLayoutConverges() {
        UsbDeviceOwnership ownership = new UsbDeviceOwnership();
        UsbDescriptorProbes probes = new UsbDescriptorProbes();
        Object prober = new Object();
        Set<Integer> required = Collections.singleton(0);
        // The attachment token of every plan of this fixture.
        long attachment = 7;
        UsbDeviceDescriptor[] current = {device(3727, 4644, layout(63))};
        int[] reads = {0};
        UsbDescriptorProbes.Describer describer = () -> {
            reads[0]++;
            return current[0];
        };
        UsbDeviceDescriptor published = probes.probe(ownership, current[0].deviceName, prober, attachment, 0, true,
            describer, () -> { });
        check(published.interfaces.get(0).hidReports.maxInputReportLength() == 64 && reads[0] == 1,
            "the first probe publishes and keeps the 64-byte layout");
        UsbOpenPlan first = planFor(published);
        current[0] = device(3727, 4644, layout(31));
        String rejected = probes.recheck(first, describer.describe(), required);
        check(rejected != null && rejected.contains("input length to 32"), "the recheck rejects the stale plan: " + rejected);
        UsbDeviceDescriptor seen = null;
        for (long now = 60_000; now <= 180_000; now += 60_000) {
            seen = probes.probe(ownership, current[0].deviceName, prober, attachment, now, true, describer, () -> { });
            check(seen.interfaces.get(0).hidReports.maxInputReportLength() == 32,
                "every later selection sees the changed 32-byte layout");
        }
        check(reads[0] == 2, "no further probe opens the device for it");
        UsbOpenPlan second = planFor(seen);
        check(second.channels.get(0).hidInputLength == 32
            && probes.recheck(second, describer.describe(), required) == null,
            "the plan for the current layout passes its recheck, so the binding converges");
        UsbDeviceDescriptor unreadable = new UsbDeviceDescriptor(current[0].deviceName, 3727, 4644, null, "Controller",
            true, device(3727, 4644, null).interfaces, false);
        String transientFailure = probes.recheck(second, unreadable, required);
        check(transientFailure != null && transientFailure.contains("unavailable")
            && probes.probe(ownership, current[0].deviceName, prober, attachment, 240_000, true, describer, () -> { })
            .interfaces.get(0).hidReports.maxInputReportLength() == 32 && reads[0] == 3,
            "an incomplete read rejects the plan but replaces nothing");
        UsbDescriptorProbes untracked = new UsbDescriptorProbes();
        check(untracked.recheck(second, device(3727, 4644, layout(15)), required) != null
            && untracked.cached(attachment, 0) == null, "an attachment without a kept descriptor is only rechecked");
    }

    /** The open plan's recheck of a required HID layout before anything opens. */
    private static void validation() {
        HidReportInfo layout = HidReportInfo.parse(LAYOUT);
        Set<Integer> required = Collections.singleton(0);
        UsbDeviceDescriptor current = device(3727, 4644, layout);
        check(plan(true, 8, 1, 26).validate(current, required) == null, "an unchanged required layout is executable");
        check(plan(true, 8, -1, 0).validate(current, required) == null, "an input-only plan of the layout is executable");
        String unavailable = plan(true, 8, 1, 26).validate(device(3727, 4644, null), required);
        check(unavailable != null && unavailable.contains("unavailable"), "an unreadable required layout is rejected: " + unavailable);
        check(plan(true, 8, 1, 26).validate(device(3727, 4644, null)) == null
            && plan(true, 8, 1, 26).validate(device(3727, 4644, null), Collections.<Integer>emptySet()) == null,
            "without the policy the layout is not rechecked, as before");
        check(plan(false, 8, 1, 26).validate(current, required).contains("numbering"), "changed numbering is rejected");
        check(plan(true, 9, 1, 26).validate(current, required).contains("input length"), "a changed input length is rejected");
        check(plan(true, 8, 2, 26).validate(current, required).contains("output report 2"), "a missing output ID is rejected");
        check(plan(true, 8, 1, 33).validate(current, required).contains("of 33 bytes"), "a changed output length is rejected");
        check(plan(true, 8, 1, 26).validate(current, Collections.singleton(1)) == null,
            "a required layout of another interface does not concern the plan");
    }
}
