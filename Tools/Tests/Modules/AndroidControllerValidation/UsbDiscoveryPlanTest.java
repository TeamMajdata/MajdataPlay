package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/**
 * Checks the controller-agnostic discovery and plan execution inputs: the candidate rules Unity installs, attachment
 * tokens, process-wide catalogue revisions across a recreated Activity, the descriptor snapshot JSON Unity parses,
 * incomplete descriptor probes that are retried, the open plan Java parses and rechecks against the current descriptor
 * before anything is opened, the handle incarnations that guard reopening, and the ordered master switch transitions.
 */
public final class UsbDiscoveryPlanTest {
    private static int checks;

    /** The rules the C# registry builds for the General and Dao profiles. */
    static final String RULES = "{\"version\":1,\"rules\":["
            + "{\"profile\":\"general\",\"vendorId\":3235,\"productId\":33,\"names\":[]},"
            + "{\"profile\":\"general\",\"vendorId\":-1,\"productId\":-1,\"names\":[\"onii-mai \",\"oniimai \"]},"
            + "{\"profile\":\"dao\",\"vendorId\":3727,\"productId\":4644,\"names\":[]}]}";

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
        probes();
        staggeredProbes();
        channelState();
        switchTransitions();
        System.out.println("PASS: " + checks + " USB discovery and plan checks");
    }

    /** The interfaces of a Maimoller HID controller; the report layout is known only after a complete probe. */
    private static UsbDeviceDescriptor maimoller(String path, boolean complete) {
        HidReportInfo dao = complete ? HidReportInfo.parse(new byte[]{(byte) 0x85, 1, 0x75, 8, (byte) 0x95, 7,
            (byte) 0x81, 2, (byte) 0x95, 25, (byte) 0x91, 2}) : null;
        List<InterfaceDescriptor> interfaces = Collections.singletonList(named(0, 3, 0, null, -1, dao,
                new EndpointDescriptor(0x81, 3, true, 64), new EndpointDescriptor(0x01, 3, false, 64)));
        return new UsbDeviceDescriptor(path, 0x0E8F, 0x1224, null, null, true, interfaces, complete);
    }

    /**
     * Runs one enumeration pass like the host: every attached permitted candidate whose probe is due is probed, gone
     * attachments are forgotten, and the host's single callback is rescheduled to the earliest retry deadline.
     *
     * @return The time of the next callback, or -1 when none is scheduled.
     */
    private static long pass(UsbDescriptorProbes probes, Set<Long> attached, long now, Set<Long> complete) {
        for (long attachment : attached) {
            if (probes.cached(attachment, now) == null) {
                probes.record(attachment, maimoller("/dev/" + attachment, complete.contains(attachment)), now);
            }
        }
        probes.retain(attached);
        long delay = probes.nextRetryDelay(now);
        return delay == 0 ? -1 : now + delay;
    }

    private static void staggeredProbes() {
        // Codex case: incomplete candidates A and B attach 100 ms apart. B's retry succeeds while A is still in its
        // backoff; the single callback must then follow A's deadline instead of being consumed by B.
        UsbDescriptorProbes probes = new UsbDescriptorProbes();
        long a = 11;
        long b = 12;
        Set<Long> attached = new HashSet<>();
        Set<Long> complete = new HashSet<>();
        attached.add(a);
        long callback = pass(probes, attached, 0, complete);
        check(callback == UsbDescriptorProbes.FIRST_RETRY_MS, "A's first retry is scheduled");
        attached.add(b);
        callback = pass(probes, attached, 100, complete);
        check(callback == 250, "B's attach keeps A's earlier deadline: " + callback);
        callback = pass(probes, attached, callback, complete);
        check(probes.attempts(a) == 2 && probes.attempts(b) == 1 && callback == 350,
                "A retries on schedule and the callback moves to B's deadline: " + callback);
        complete.add(b);
        callback = pass(probes, attached, callback, complete);
        check(probes.attempts(b) == 2 && probes.cached(b, Long.MAX_VALUE / 2).complete, "B's retry succeeds");
        check(callback == 250 + 2 * UsbDescriptorProbes.FIRST_RETRY_MS,
                "A, still in its backoff with two attempts used, keeps a scheduled callback: " + callback);
        complete.add(a);
        callback = pass(probes, attached, callback, complete);
        check(probes.attempts(a) == 3 && probes.cached(a, Long.MAX_VALUE / 2).complete && callback == -1,
                "A retries on schedule and settles; no callback is left");

        // A detach of the incomplete candidate cancels its callback.
        UsbDescriptorProbes detaching = new UsbDescriptorProbes();
        Set<Long> only = new HashSet<>(Collections.singleton(a));
        check(pass(detaching, only, 0, Collections.<Long>emptySet()) > 0, "an incomplete probe schedules a callback");
        only.clear();
        check(pass(detaching, only, 10, Collections.<Long>emptySet()) == -1, "its detach leaves no callback");
    }

    private static void probes() {
        // A permitted Maimoller whose openDevice() returned null right after the grant: the incomplete probe is
        // published, then probed again on the bounded backoff until the report layout is read.
        UsbDescriptorProbes probes = new UsbDescriptorProbes();
        long attachment = 7;
        check(probes.cached(attachment, 0) == null, "the first sighting is probed");
        long delay = probes.record(attachment, maimoller("/dev/m", false), 0);
        check(delay == UsbDescriptorProbes.FIRST_RETRY_MS, "an incomplete probe is retried after the first delay");
        UsbDeviceDescriptor published = probes.cached(attachment, delay - 1);
        check(published != null && !published.complete && published.interfaces.get(0).hidReports == null,
                "the incomplete probe is published until its retry is due");
        check(probes.cached(attachment, delay) == null, "the retry is due after the delay");
        long second = probes.record(attachment, maimoller("/dev/m", false), delay);
        check(second == 2 * delay, "the backoff doubles");
        long third = probes.record(attachment, maimoller("/dev/m", true), delay + second);
        check(third == 0, "a complete probe settles the attachment");
        UsbDeviceDescriptor full = probes.cached(attachment, Long.MAX_VALUE / 2);
        check(full != null && full.complete && full.interfaces.get(0).hidReports != null, "the complete probe is kept");
        String json = UsbCatalogue.write(1, Collections.singletonList(full), Collections.singletonMap("/dev/m", 7L),
                Collections.<String>emptySet(), 0);
        Object hid = UsbJson.member(UsbJson.array(UsbJson.array(UsbJson.parse(json), "devices").get(0), "interfaces")
                .get(0), "hid");
        check(hid != null && UsbJson.int32(UsbJson.array(hid, "output").get(0), "size", 0) == 25,
                "the later snapshot carries the HID layout the Maimoller profile matches");
        check(probes.attempts(attachment) == 3, "three probes ran");

        // The backoff is bounded, and an attachment that never completes keeps its last probe.
        UsbDescriptorProbes bounded = new UsbDescriptorProbes();
        long now = 0;
        long longest = 0;
        for (int i = 0; i < UsbDescriptorProbes.MAX_ATTEMPTS; i++) {
            long next = bounded.record(9, maimoller("/dev/n", false), now);
            longest = Math.max(longest, next);
            now += Math.max(1, next);
        }
        check(longest <= UsbDescriptorProbes.MAX_RETRY_MS && bounded.cached(9, Long.MAX_VALUE / 2) != null
                && bounded.attempts(9) == UsbDescriptorProbes.MAX_ATTEMPTS, "probing stops after a bounded number");
        bounded.retain(Collections.<Long>emptySet());
        check(bounded.cached(9, 0) == null, "a detached attachment forgets its probes");

        // Shallow discovery: the product string alone, without interface names, makes a candidate.
        UsbCandidateRules rules = UsbCandidateRules.parse(RULES);
        List<InterfaceDescriptor> unnamed = Collections.singletonList(named(0, 2, 2, null, -1, null));
        check(rules.candidate(new UsbDeviceDescriptor("/dev/s", 0x1234, 0x5678, null, "onii-mai controller", false,
                unnamed)), "a shallow product-name prefix is a candidate when interface names are absent");
        check(!rules.candidate(new UsbDeviceDescriptor("/dev/s", 0x1234, 0x5678, null, null, false, unnamed)),
                "without the product string the same device is not a candidate");
    }

    private static void channelState() {
        UsbChannelState state = new UsbChannelState();
        check(state.opening(11) == 0 && state.open() == 11 && state.addresses(11), "the first incarnation opens");
        check(state.closed(11) && state.open() == 0, "a failed first open closes it");
        check(state.mayReopen(11), "the newest incarnation may reopen a closed channel");
        check(state.opening(12) == 0 && state.addresses(11) && state.addresses(12), "the handoff token stays addressable");
        check(state.opening(13) == 11 && !state.addresses(11), "an older incarnation is retired and pruned");
        check(!state.mayReopen(11), "a retired handle never reopens the channel");
        check(!state.mayReopen(12), "the previous handle never closes an open newer transport");
        check(state.mayReopen(13), "the open handle may ask for a replacement");
        check(state.closed(13) && state.mayReopen(12), "while closed, the handoff token may reopen it");
        check(!state.closed(12), "a stale close changes nothing");

        // A pause while the handle is already closed blocks every background reopen until the resume.
        state.suspend();
        check(!state.mayReopen(13) && !state.mayReopen(12) && state.suspended(), "a paused closed channel never reopens");
        check(state.resume() && state.mayReopen(13), "the resume allows reopening again");
        check(!state.resume(), "a second resume changes nothing");
    }

    private static void switchTransitions() {
        // An off and an on queued before the UI thread runs: both apply in order with their own values, so the old
        // session stops and a new one starts; the attach shortcut follows only the newest transition.
        SwitchTransitions transitions = new SwitchTransitions();
        List<String> applied = new ArrayList<>();
        int[] session = {1};
        int[] next = {2};
        SwitchTransitions.Target target = new SwitchTransitions.Target() {
            @Override
            public void session(boolean on) {
                applied.add(on ? "on" : "off");
                if (!on) {
                    session[0] = 0;
                }
                else if (session[0] == 0) {
                    session[0] = next[0]++;
                }
            }

            @Override
            public void attachAlias(boolean on) {
                applied.add(on ? "alias-on" : "alias-off");
            }
        };
        SwitchTransitions.Transition off = transitions.queue(false);
        SwitchTransitions.Transition on = transitions.queue(true);
        check(!transitions.newest(off) && transitions.newest(on), "the newest transition is known");
        transitions.apply(off, target);
        transitions.apply(on, target);
        check(applied.equals(Arrays.asList("off", "on", "alias-on")),
                "an off and an on queued together stop and restart the session: " + applied);
        check(session[0] == 2, "the on transition starts a new session instead of keeping the old binding");

        applied.clear();
        SwitchTransitions.Transition first = transitions.queue(true);
        SwitchTransitions.Transition last = transitions.queue(false);
        transitions.apply(first, target);
        transitions.apply(last, target);
        check(applied.equals(Arrays.asList("on", "off", "alias-off")) && session[0] == 0,
                "an on and an off queued together end switched off: " + applied);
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
        check(catalogue.snapshot(revision) == null && next > revision, "a superseded revision returns null");

        // A recreated Activity's host never restarts at revision 1, which Unity may have selected from already.
        UsbCatalogue recreated = new UsbCatalogue();
        check(recreated.revision() == 0, "a new catalogue has published nothing");
        long continued = recreated.publish(Collections.<UsbDeviceDescriptor>emptyList(), new HashSet<>(), null);
        check(continued > next && continued != 1, "revisions continue across catalogues: " + continued);
        check(recreated.snapshot(continued) != null && recreated.snapshot(next) == null,
                "the replacement serves only its own revision");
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
        return "{\"version\":1,\"profile\":\"general\",\"attachment\":1,\"channels\":["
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
        check("general".equals(plan.profile) && plan.attachment == 1 && plan.channels.size() == 2, "the plan parses");
        // Codex round 12 case: the plan ID Unity gave the plan is kept, so the binding's batches can name it.
        check(plan.planId == 0 && UsbOpenPlan.parse(planJson(0x83, "null").replace("\"attachment\":1,",
                "\"attachment\":1,\"planId\":42,")).planId == 42, "the plan ID parses and defaults to none");
        boolean negativePlan = false;
        try {
            UsbOpenPlan.parse(planJson(0x83, "null").replace("\"attachment\":1,", "\"attachment\":1,\"planId\":-3,"));
        }
        catch (IllegalArgumentException expected) {
            negativePlan = true;
        }
        check(negativePlan, "a negative plan ID is rejected");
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
        check(io4.frameLifetimeMs == 0 && UsbOpenPlan.parse(planJson(0x83, "null").replace("\"retryMaxMs\":2000,",
                "\"retryMaxMs\":2000,\"frameLifetimeMs\":1000,")).channel(1).frameLifetimeMs == 1000,
                "the frame lifetime of a latest-frame channel parses");
        check(io4.refreshIntervalMs == 0 && UsbOpenPlan.parse(planJson(0x83, "null").replace("\"retryMaxMs\":2000,",
                "\"retryMaxMs\":2000,\"refreshIntervalMs\":400,")).channel(1).refreshIntervalMs == 400,
                "the refresh interval of a latest-frame channel parses and defaults to none");
        boolean negative = false;
        try {
            UsbOpenPlan.parse(planJson(0x83, "null").replace("\"retryMaxMs\":2000,",
                    "\"retryMaxMs\":2000,\"refreshIntervalMs\":-1,"));
        }
        catch (IllegalArgumentException expected) {
            negative = true;
        }
        check(negative, "a negative refresh interval is rejected");
        check(io4.alternate == 0 && io4.in == 129 && io4.out == 1 && io4.hidInputLength == 64,
                "the HID channel names its exact alternate, endpoints and report size");

        check(plan.validate(oniimai("/dev/a", true, "x")) == null, "the plan matches the current descriptor");

        // Codex round 12 case: the banner of a key mode is output-only HID; it names no IN endpoint or input report.
        UsbOpenPlan.Channel banner = UsbOpenPlan.parse(planJson(0x83, "null")
                .replace("\"in\":129,", "\"in\":-1,").replace("\"hidInputLength\":64", "\"hidInputLength\":0"))
                .channel(1);
        check(banner.in == -1 && banner.out == 1 && banner.hidInputLength == 0 && !banner.batchInput(),
                "an output-only HID channel claims no IN endpoint and publishes no input");
        check(UsbOpenPlan.parse(planJson(0x83, "null").replace("\"in\":129,", "\"in\":-1,"))
                .validate(oniimai("/dev/a", true, "x")) == null, "an output-only HID channel is executable");
        check(UsbOpenPlan.parse(planJson(0x83, "null").replace("\"in\":129,", "\"in\":-1,")
                .replace("\"outputPolicy\":1", "\"outputPolicy\":0")).validate(oniimai("/dev/a", true, "x")) != null,
                "a HID channel with neither input nor output is rejected");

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
