package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;

/**
 * Checks the controller-agnostic discovery and plan execution inputs: the candidate rules Unity installs, attachment
 * tokens, the descriptor snapshot JSON Unity parses, and the open plan Java parses and rechecks against the current
 * descriptor before anything is opened.
 */
public final class UsbDiscoveryPlanTest {
    private static int checks;

    /** The rules the C# registry builds for the onii-mai and Maimoller profiles. */
    static final String RULES = "{\"version\":1,\"rules\":["
            + "{\"profile\":\"oniimai\",\"vendorId\":3235,\"productId\":33,\"names\":[]},"
            + "{\"profile\":\"oniimai\",\"vendorId\":-1,\"productId\":-1,\"names\":[\"onii-mai \",\"oniimai \"]},"
            + "{\"profile\":\"maimoller\",\"vendorId\":3727,\"productId\":4644,\"names\":[]}]}";

    /** The snapshot the IOValidation suite parses with the C# model; keep both in sync. */
    static final String SNAPSHOT = "{\"revision\":4,\"pendingPermission\":0,\"devices\":[{\"attachment\":1,"
            + "\"path\":\"/dev/bus/usb/001/004\",\"vendorId\":3235,\"productId\":33,\"manufacturer\":null,"
            + "\"product\":\"onii-mai \\\"cab\\\"\",\"permitted\":true,\"denied\":false,\"interfaces\":["
            + "{\"id\":0,\"alternate\":0,\"class\":3,\"subclass\":0,\"protocol\":0,\"name\":\"I/O CONTROL BD;15257;\","
            + "\"cdcData\":-1,\"hid\":{\"numbered\":true,\"input\":[{\"id\":1,\"size\":63}],\"output\":[{\"id\":16,\"size\":63}]},"
            + "\"endpoints\":[{\"address\":129,\"type\":3,\"maxPacket\":64},{\"address\":1,\"type\":3,\"maxPacket\":64}]},"
            + "{\"id\":2,\"alternate\":0,\"class\":2,\"subclass\":2,\"protocol\":1,\"name\":\"onii-mai Touch\","
            + "\"cdcData\":3,\"hid\":null,\"endpoints\":[{\"address\":130,\"type\":3,\"maxPacket\":8}]},"
            + "{\"id\":3,\"alternate\":0,\"class\":10,\"subclass\":0,\"protocol\":0,\"name\":null,\"cdcData\":-1,"
            + "\"hid\":null,\"endpoints\":[{\"address\":131,\"type\":2,\"maxPacket\":64},{\"address\":2,\"type\":2,"
            + "\"maxPacket\":64}]}]}]}";

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    private static InterfaceDescriptor named(int id, int interfaceClass, int subclass, String name, int union,
                                             HidReportInfo hid, EndpointDescriptor... endpoints) {
        return new InterfaceDescriptor(id, 0, interfaceClass, subclass, interfaceClass == 2 ? 1 : 0, name, union, hid,
                Arrays.asList(endpoints));
    }

    private static UsbDeviceDescriptor oniimai(String path, boolean permitted, String product) {
        HidReportInfo io4 = HidReportInfo.parse(new byte[]{(byte) 0x85, 1, 0x75, 8, (byte) 0x95, 63, (byte) 0x81, 2,
            (byte) 0x85, 16, (byte) 0x91, 2});
        List<InterfaceDescriptor> interfaces = new ArrayList<>();
        interfaces.add(named(0, 3, 0, "I/O CONTROL BD;15257;", -1, io4,
                new EndpointDescriptor(0x81, 3, true, 64), new EndpointDescriptor(0x01, 3, false, 64)));
        interfaces.add(named(2, 2, 2, "onii-mai Touch", 3, null, new EndpointDescriptor(0x82, 3, true, 8)));
        interfaces.add(named(3, 10, 0, null, -1, null,
                new EndpointDescriptor(0x83, 2, true, 64), new EndpointDescriptor(0x02, 2, false, 64)));
        return new UsbDeviceDescriptor(path, 3235, 33, null, product, permitted, interfaces);
    }

    public static void main(String[] args) {
        json();
        rules();
        catalogue();
        plan();
        System.out.println("PASS: " + checks + " USB discovery and plan checks");
    }

    private static void json() {
        Object root = UsbJson.parse("{\"a\":[1,-2,{\"b\":\"x\\\"y\\u0041\"}],\"c\":null,\"d\":true}");
        check(UsbJson.array(root, "a").size() == 3 && (Long) UsbJson.array(root, "a").get(1) == -2,
                "arrays and negative integers");
        check("x\"yA".equals(UsbJson.string(UsbJson.array(root, "a").get(2), "b")), "string escapes");
        check(UsbJson.member(root, "c") == null && UsbJson.bool(root, "d", false), "null and Boolean members");
        check(UsbJson.int32(root, "missing", 7) == 7 && UsbJson.array(root, "missing").isEmpty(), "missing members");
        for (String malformed : new String[]{"{", "[1,]", "{\"a\":1.5}", "{\"a\":1} x", "nul"}) {
            try {
                UsbJson.parse(malformed);
                throw new AssertionError("accepted malformed JSON " + malformed);
            }
            catch (IllegalArgumentException expected) {
                checks++;
            }
        }
        StringBuilder out = new StringBuilder();
        UsbJson.quote(out, "a\"b\\c\n\u0001");
        check("\"a\\\"b\\\\c\\n\\u0001\"".equals(out.toString()), "quoting escapes control characters");
    }

    private static void rules() {
        UsbCandidateRules rules = UsbCandidateRules.parse(RULES);
        check(rules.size() == 3, "every rule is installed");
        check(rules.candidate(oniimai("/dev/a", false, null)), "the shared IO4 pair is a candidate without strings");
        UsbDeviceDescriptor named = new UsbDeviceDescriptor("/dev/b", 0x1234, 0x5678, null, null, false,
                Collections.singletonList(named(1, 2, 2, "  ONII-MAI Touch", -1, null)));
        check(rules.candidate(named), "a normalized interface-name prefix matches");
        UsbDeviceDescriptor product = new UsbDeviceDescriptor("/dev/c", 1, 2, null, "oniimai pad", true,
                Collections.<InterfaceDescriptor>emptyList());
        check(rules.candidate(product), "a product-name prefix matches");
        UsbDeviceDescriptor other = new UsbDeviceDescriptor("/dev/d", 0x0E8F, 0x1225, null, "gamepad", true,
                Collections.<InterfaceDescriptor>emptyList());
        check(!rules.candidate(other), "an unrelated device is never a candidate");
        check(rules.candidate(new UsbDeviceDescriptor("/dev/e", 0x0E8F, 0x1224, null, null, false,
                Collections.<InterfaceDescriptor>emptyList())), "the Maimoller pair is a candidate");
        check(!UsbCandidateRules.NONE.candidate(product) && UsbCandidateRules.parse(null) == UsbCandidateRules.NONE,
                "without installed rules nothing is a candidate");
        for (String malformed : new String[]{"{\"version\":2,\"rules\":[]}",
            "{\"version\":1,\"rules\":[{\"vendorId\":-1,\"productId\":-1,\"names\":[]}]}"}) {
            try {
                UsbCandidateRules.parse(malformed);
                throw new AssertionError("accepted rules " + malformed);
            }
            catch (IllegalArgumentException expected) {
                checks++;
            }
        }
    }

    private static void catalogue() {
        UsbCatalogue catalogue = new UsbCatalogue();
        long first = catalogue.attachment("/dev/bus/usb/001/004");
        check(first != 0 && catalogue.attachment("/dev/bus/usb/001/004") == first, "a device keeps its token");
        long other = catalogue.attachment("/dev/bus/usb/001/005");
        check(other != first && "/dev/bus/usb/001/005".equals(catalogue.path(other)), "tokens map back to paths");
        catalogue.retain(Collections.singleton("/dev/bus/usb/001/005"));
        check(catalogue.path(first) == null, "a detached device forgets its token");
        check(catalogue.attachment("/dev/bus/usb/001/004") != first, "a reattached device receives a new token");

        check(catalogue.snapshot(0) == null && catalogue.revision() == 0, "nothing is published before enumeration");
        long revision = catalogue.publish(Collections.singletonList(oniimai("/dev/bus/usb/001/004", true, "x")),
                new HashSet<>(), "/dev/bus/usb/001/004");
        String json = catalogue.snapshot(revision);
        check(json != null && catalogue.snapshot(revision - 1) == null, "only the latest revision is served");
        long next = catalogue.publish(Collections.<UsbDeviceDescriptor>emptyList(), new HashSet<>(), null);
        check(catalogue.snapshot(revision) == null && next == revision + 1, "a superseded revision returns null");
        Object root = UsbJson.parse(json);
        check(UsbJson.integer(root, "pendingPermission", 0) == catalogue.attachment("/dev/bus/usb/001/004"),
                "the outstanding permission request is named by its attachment");

        // The exact snapshot the C# parser is checked against.
        java.util.Map<String, Long> tokens = new java.util.HashMap<>();
        tokens.put("/dev/bus/usb/001/004", 1L);
        String written = UsbCatalogue.write(4, Collections.singletonList(oniimai("/dev/bus/usb/001/004", true,
                "onii-mai \"cab\"")), tokens, Collections.<String>emptySet(), 0);
        check(SNAPSHOT.equals(written), "the snapshot JSON matches the C# fixture:\n" + written);
        Object device = UsbJson.array(UsbJson.parse(written), "devices").get(0);
        Object io4 = UsbJson.array(device, "interfaces").get(0);
        check(UsbJson.bool(UsbJson.member(io4, "hid"), "numbered", false)
                && UsbJson.int32(UsbJson.array(UsbJson.member(io4, "hid"), "output").get(0), "id", 0) == 16,
                "HID report sizes are published by report ID");
        String denied = UsbCatalogue.write(5, Collections.singletonList(oniimai("/dev/x", false, null)),
                Collections.singletonMap("/dev/x", 2L), Collections.singleton("/dev/x"), 0);
        Object deniedDevice = UsbJson.array(UsbJson.parse(denied), "devices").get(0);
        check(UsbJson.bool(deniedDevice, "denied", false) && !UsbJson.bool(deniedDevice, "permitted", true)
                && UsbJson.string(deniedDevice, "product") == null, "denial and protected strings are published");
    }

    /** A plan in the form the C# open plan writes. */
    static String planJson(int touchIn, String keyboard) {
        return "{\"version\":1,\"profile\":\"oniimai\",\"attachment\":1,\"channels\":["
                + "{\"slot\":0,\"kind\":1,\"interface\":2,\"alternate\":0,\"dataInterface\":3,\"in\":" + touchIn
                + ",\"out\":2,\"requiredInput\":true,\"outputPolicy\":0,\"retryFirstMs\":0,\"retryMaxMs\":0,"
                + "\"baud\":9600,\"dataBits\":8,\"stopBits\":1,\"parity\":0,\"dtr\":true,\"rts\":true,"
                + "\"startup\":[123,72,65,76,84,125],\"closing\":[123,72,65,76,84,125],\"hidNumbered\":false,"
                + "\"hidInputLength\":0,\"hidOutputId\":-1,\"hidOutputLength\":0,\"pause\":[],\"close\":[]},"
                + "{\"slot\":1,\"kind\":2,\"interface\":0,\"alternate\":0,\"dataInterface\":-1,\"in\":129,\"out\":1,"
                + "\"requiredInput\":true,\"outputPolicy\":1,\"retryFirstMs\":2000,\"retryMaxMs\":2000,\"baud\":0,"
                + "\"dataBits\":8,\"stopBits\":1,\"parity\":0,\"dtr\":false,\"rts\":false,\"startup\":[],\"closing\":[],"
                + "\"hidNumbered\":true,\"hidInputLength\":64,\"hidOutputId\":16,\"hidOutputLength\":64,"
                + "\"pause\":[{\"payload\":[16,65,252,0],\"reply\":null,\"deadlineMs\":1000}],"
                + "\"close\":[{\"payload\":[16,65,252,0],\"reply\":null,\"deadlineMs\":1000}]}],"
                + "\"keyboard\":" + keyboard + "}";
    }

    private static void plan() {
        UsbOpenPlan plan = UsbOpenPlan.parse(planJson(0x83, "null"));
        check("oniimai".equals(plan.profile) && plan.attachment == 1 && plan.channels.size() == 2, "the plan parses");
        UsbOpenPlan.Channel touch = plan.channel(0);
        check(touch.kind == UsbOpenPlan.KIND_CDC_ACM && touch.baud == 9600 && touch.dataInterface == 3 && touch.dtr
                && touch.rts && touch.requiredInput && touch.batchInput(), "the touch CDC channel");
        check(new String(touch.startup, java.nio.charset.StandardCharsets.US_ASCII).equals("{HALT}"),
                "startup bytes parse as unsigned bytes");
        UsbOpenPlan.Channel io4 = plan.channel(1);
        check(io4.kind == UsbOpenPlan.KIND_HID && io4.hidNumbered && io4.outputPolicy == UsbOpenPlan.OUTPUT_LATEST_FRAME
                && io4.retryFirstMs == 2000 && io4.closeSteps.size() == 1 && io4.closeSteps.get(0).reply == null
                && (io4.closeSteps.get(0).payload[2] & 0xFF) == 252, "the IO4 channel with its prearmed blackout");
        check(io4.terminalPayload(new byte[]{16, 65, (byte) 252, 0}) && !io4.terminalPayload(new byte[]{1}),
                "terminal payloads are recognized");
        check(plan.keyboardInterface == -1 && plan.keyCodes.length == 0, "IO4 mode installs no key route");
        check(plan.validate(oniimai("/dev/a", true, "x")) == null, "the plan matches the current descriptor");

        UsbOpenPlan keyed = UsbOpenPlan.parse(planJson(0x83,
                "{\"interface\":1,\"keys\":[{\"keyCode\":51,\"slot\":0},{\"keyCode\":155,\"slot\":9}]}"));
        check(keyed.keyboardInterface == 1 && keyed.keyCodes[1] == 155 && keyed.keySlots[1] == 9,
                "keyboard mode installs the routes of the plan");

        check(UsbOpenPlan.parse(planJson(0x84, "null")).validate(oniimai("/dev/a", true, "x")) != null,
                "an endpoint missing from the descriptor is rejected");
        check(UsbOpenPlan.parse(planJson(0x81, "null")).validate(oniimai("/dev/a", true, "x")) != null,
                "an endpoint owned by another channel's interface is rejected");
        check(UsbOpenPlan.parse(planJson(0x83, "{\"interface\":0,\"keys\":[]}"))
                .validate(oniimai("/dev/a", true, "x")) != null, "a routed keyboard interface may not be claimed");
        UsbDeviceDescriptor repeated = oniimai("/dev/a", true, "x");
        List<InterfaceDescriptor> twice = new ArrayList<>(repeated.interfaces);
        twice.add(repeated.interfaces.get(1));
        check(plan.validate(new UsbDeviceDescriptor("/dev/a", 3235, 33, null, null, true, twice)) != null,
                "a repeated interface is ambiguous and rejected");

        String duplicated = planJson(0x83, "null").replace("{\"slot\":1,", "{\"slot\":0,");
        for (String malformed : new String[]{duplicated, "{\"version\":2,\"channels\":[]}",
            "{\"version\":1,\"channels\":[]}", planJson(0x83, "null").replace("\"kind\":2", "\"kind\":9"),
            planJson(0x83, "null").replace("\"payload\":[16,65,252,0]", "\"payload\":[]"),
            planJson(0x83, "null").replace("[123,72", "[300,72")}) {
            try {
                UsbOpenPlan.parse(malformed);
                throw new AssertionError("accepted plan " + malformed);
            }
            catch (IllegalArgumentException expected) {
                checks++;
            }
        }
    }
}
