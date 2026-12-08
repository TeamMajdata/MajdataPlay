package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/**
 * The plan Unity computed for an {@code OPEN} selection, parsed from the JSON of the C# {@code AndroidUsbOpenPlan}.
 * Java executes it without knowing the controller: every channel names its managed slot, exact interfaces and
 * endpoints, transfer kind, failure scope, output policy, line settings and prearmed terminal steps. Before anything
 * is opened, {@link #validate(UsbDeviceDescriptor)} rechecks the plan against the device's current descriptor. No
 * Android dependency.
 */
final class UsbOpenPlan {
    /** The plan version this host understands. */
    static final int VERSION = 1;

    /** A CDC ACM serial port. */
    static final int KIND_CDC_ACM = 1;
    /** A HID interface. */
    static final int KIND_HID = 2;
    /** Raw bulk endpoints. */
    static final int KIND_RAW_BULK = 3;
    /** Raw interrupt endpoints. */
    static final int KIND_RAW_INTERRUPT = 4;
    /** Bounded control transfers on an interface. */
    static final int KIND_CONTROL = 5;

    /** The channel carries no output. */
    static final int OUTPUT_NONE = 0;
    /** Independent frames: Java keeps the latest payload and retries on its own backoff. */
    static final int OUTPUT_LATEST_FRAME = 1;
    /** Acknowledged commands: a managed worker serializes them and matches every reply. */
    static final int OUTPUT_ACKNOWLEDGED = 2;

    /** The profile identifier, for logs only. */
    final String profile;
    /** The attachment token the plan was computed for. */
    final long attachment;
    /**
     * The plan ID Unity gave this plan, unique and increasing within the process, or zero; every batch of the binding
     * generation the plan creates names it, so Unity never attributes a generation to another plan.
     */
    final long planId;
    /** The channels in opening order. */
    final List<Channel> channels;
    /** The keyboard interface whose key events are routed, or -1. */
    final int keyboardInterface;
    /** The routed Android key codes. */
    final int[] keyCodes;
    /** The managed button slot of each routed key code. */
    final int[] keySlots;

    /**
     * Creates a plan.
     *
     * @param profile The profile identifier.
     * @param attachment The attachment token.
     * @param planId The plan ID Unity gave the plan, or zero.
     * @param channels The channels.
     * @param keyboardInterface The keyboard interface, or -1.
     * @param keyCodes The routed key codes.
     * @param keySlots The button slot of each key code.
     */
    private UsbOpenPlan(String profile, long attachment, long planId, List<Channel> channels, int keyboardInterface,
                        int[] keyCodes, int[] keySlots) {
        this.profile = profile;
        this.attachment = attachment;
        this.planId = planId;
        this.channels = Collections.unmodifiableList(new ArrayList<>(channels));
        this.keyboardInterface = keyboardInterface;
        this.keyCodes = keyCodes;
        this.keySlots = keySlots;
    }

    /** One fixed terminal step: bytes to write and the complete reply that confirms them. */
    static final class Step {
        /** The bytes to write. */
        final byte[] payload;
        /** The complete reply that confirms the step, or null when the write alone confirms it. */
        final byte[] reply;
        /** How long the step may take, in milliseconds. */
        final int deadlineMs;

        /**
         * Creates a step.
         *
         * @param payload The bytes to write.
         * @param reply The expected reply, or null.
         * @param deadlineMs The deadline in milliseconds.
         */
        Step(byte[] payload, byte[] reply, int deadlineMs) {
            this.payload = payload;
            this.reply = reply;
            this.deadlineMs = deadlineMs;
        }
    }

    /** One channel of the plan. */
    static final class Channel {
        /** The managed slot that tags the channel's records. */
        final int slot;
        /** The transfer kind, one of the {@code KIND_*} constants. */
        final int kind;
        /** The interface to claim; the CDC control interface for {@link #KIND_CDC_ACM}. */
        final int interfaceId;
        /** The alternate setting. */
        final int alternate;
        /** The CDC data interface, or -1. */
        final int dataInterface;
        /** The IN endpoint address, or -1. */
        final int in;
        /** The OUT endpoint address, or -1. */
        final int out;
        /** Whether a failure of the channel recovers the whole input binding. */
        final boolean requiredInput;
        /** The output policy, one of the {@code OUTPUT_*} constants. */
        final int outputPolicy;
        /** The first output retry delay of a latest-frame channel, in milliseconds. */
        final int retryFirstMs;
        /** The longest output retry delay of a latest-frame channel, in milliseconds. */
        final int retryMaxMs;
        /**
         * How long a latest frame stays shown without the game renewing it, in milliseconds, after which Java darkens
         * it with the first pause step; zero when frames never expire.
         */
        final int frameLifetimeMs;
        /**
         * How often a lit latest frame is written again while the channel is resumed, in milliseconds, for controllers
         * that fall back to their own lights without regular writes; zero when unchanged frames are written only once.
         */
        final int refreshIntervalMs;
        /** The CDC baud rate, or zero. */
        final int baud;
        /** The CDC data bits. */
        final int dataBits;
        /** The CDC stop bits: 1 or 2. */
        final int stopBits;
        /** The CDC parity, zero for none. */
        final int parity;
        /** Whether DTR is asserted. */
        final boolean dtr;
        /** Whether RTS is asserted. */
        final boolean rts;
        /** The bytes written once the reader runs. */
        final byte[] startup;
        /** The bytes written before the handle closes. */
        final byte[] closing;
        /** Whether HID reports are numbered; unnumbered input then receives a synthetic zero report ID. */
        final boolean hidNumbered;
        /** The longest HID input report on the wire, including the report-ID slot. */
        final int hidInputLength;
        /**
         * The HID input report ID the managed driver consumes, zero when unnumbered, or -1 when the driver takes every
         * input report.
         */
        final int hidInputId;
        /** The fewest payload bytes, without the report-ID slot, that input report {@link #hidInputId} must declare. */
        final int hidInputMinPayload;
        /** The HID output report ID, or -1. */
        final int hidOutputId;
        /** The HID output report length including the report-ID slot. */
        final int hidOutputLength;
        /** The steps executed on pause. */
        final List<Step> pauseSteps;
        /** The steps executed on close, detach or destroy. */
        final List<Step> closeSteps;

        /**
         * Parses a channel.
         *
         * @param value The channel object.
         * @throws IllegalArgumentException The channel is malformed.
         */
        Channel(Object value) {
            slot = UsbJson.int32(value, "slot", -1);
            kind = UsbJson.int32(value, "kind", 0);
            interfaceId = UsbJson.int32(value, "interface", -1);
            alternate = UsbJson.int32(value, "alternate", 0);
            dataInterface = UsbJson.int32(value, "dataInterface", -1);
            in = UsbJson.int32(value, "in", -1);
            out = UsbJson.int32(value, "out", -1);
            requiredInput = UsbJson.bool(value, "requiredInput", true);
            outputPolicy = UsbJson.int32(value, "outputPolicy", OUTPUT_NONE);
            retryFirstMs = UsbJson.int32(value, "retryFirstMs", 0);
            retryMaxMs = UsbJson.int32(value, "retryMaxMs", 0);
            frameLifetimeMs = UsbJson.int32(value, "frameLifetimeMs", 0);
            refreshIntervalMs = UsbJson.int32(value, "refreshIntervalMs", 0);
            baud = UsbJson.int32(value, "baud", 0);
            dataBits = UsbJson.int32(value, "dataBits", 8);
            stopBits = UsbJson.int32(value, "stopBits", 1);
            parity = UsbJson.int32(value, "parity", 0);
            dtr = UsbJson.bool(value, "dtr", false);
            rts = UsbJson.bool(value, "rts", false);
            startup = orEmpty(UsbJson.bytes(value, "startup"));
            closing = orEmpty(UsbJson.bytes(value, "closing"));
            hidNumbered = UsbJson.bool(value, "hidNumbered", false);
            hidInputLength = UsbJson.int32(value, "hidInputLength", 0);
            hidInputId = UsbJson.int32(value, "hidInputId", -1);
            hidInputMinPayload = UsbJson.int32(value, "hidInputMinPayload", 0);
            hidOutputId = UsbJson.int32(value, "hidOutputId", -1);
            hidOutputLength = UsbJson.int32(value, "hidOutputLength", 0);
            pauseSteps = steps(value, "pause");
            closeSteps = steps(value, "close");
            if (slot < 0 || slot > 255) {
                throw new IllegalArgumentException("A channel slot must be 0 to 255");
            }
            if (kind < KIND_CDC_ACM || kind > KIND_CONTROL) {
                throw new IllegalArgumentException("Unknown channel kind " + kind);
            }
            if (outputPolicy < OUTPUT_NONE || outputPolicy > OUTPUT_ACKNOWLEDGED) {
                throw new IllegalArgumentException("Unknown output policy " + outputPolicy);
            }
            if (kind == KIND_CDC_ACM && baud <= 0) {
                throw new IllegalArgumentException("A CDC channel needs a baud rate");
            }
            if (frameLifetimeMs < 0) {
                throw new IllegalArgumentException("A frame lifetime cannot be negative");
            }
            if (refreshIntervalMs < 0) {
                throw new IllegalArgumentException("A refresh interval cannot be negative");
            }
            if (hidInputId < -1 || hidInputId > 255) {
                throw new IllegalArgumentException("A HID input report ID must be -1 to 255");
            }
            if (hidInputMinPayload < 0) {
                throw new IllegalArgumentException("A HID input payload cannot be negative");
            }
        }

        /**
         * Returns whether the channel's IN data is gameplay input that reaches Unity in the batch. The replies of an
         * acknowledged channel go to its managed worker instead.
         *
         * @return True for an input channel.
         */
        boolean batchInput() {
            return in >= 0 && outputPolicy != OUTPUT_ACKNOWLEDGED && kind != KIND_CONTROL;
        }

        /**
         * Returns the interfaces the channel claims.
         *
         * @return The control interface and, for CDC, the data interface.
         */
        int[] claims() {
            return dataInterface >= 0 ? new int[]{interfaceId, dataInterface} : new int[]{interfaceId};
        }

        /**
         * Returns whether a payload equals one of the terminal step payloads, so writing it leaves the lamps dark.
         *
         * @param payload The payload.
         * @return True for a terminal payload.
         */
        boolean terminalPayload(byte[] payload) {
            for (Step step : closeSteps) {
                if (java.util.Arrays.equals(step.payload, payload)) {
                    return true;
                }
            }
            return false;
        }
    }

    /**
     * Parses a plan.
     *
     * @param json The plan JSON.
     * @return The plan.
     * @throws IllegalArgumentException The JSON is malformed, of another version, or two channels share a slot.
     */
    static UsbOpenPlan parse(String json) {
        Object root = UsbJson.parse(json);
        if (UsbJson.integer(root, "version", -1) != VERSION) {
            throw new IllegalArgumentException("Unsupported open plan version");
        }
        List<Channel> channels = new ArrayList<>();
        Set<Integer> slots = new HashSet<>();
        for (Object entry : UsbJson.array(root, "channels")) {
            Channel channel = new Channel(entry);
            if (!slots.add(channel.slot)) {
                throw new IllegalArgumentException("Two channels share slot " + channel.slot);
            }
            channels.add(channel);
        }
        if (channels.isEmpty()) {
            throw new IllegalArgumentException("An open plan needs a channel");
        }
        Object keyboard = UsbJson.member(root, "keyboard");
        int keyboardInterface = -1;
        int[] codes = new int[0];
        int[] slotsOfKeys = new int[0];
        if (keyboard != null) {
            keyboardInterface = UsbJson.int32(keyboard, "interface", -1);
            List<Object> keys = UsbJson.array(keyboard, "keys");
            codes = new int[keys.size()];
            slotsOfKeys = new int[keys.size()];
            for (int i = 0; i < keys.size(); i++) {
                codes[i] = UsbJson.int32(keys.get(i), "keyCode", -1);
                slotsOfKeys[i] = UsbJson.int32(keys.get(i), "slot", -1);
                if (slotsOfKeys[i] < 0 || slotsOfKeys[i] > 31) {
                    throw new IllegalArgumentException("A key route slot must be 0 to 31");
                }
            }
        }
        long planId = UsbJson.integer(root, "planId", 0);
        if (planId < 0) {
            throw new IllegalArgumentException("A plan ID cannot be negative");
        }
        return new UsbOpenPlan(UsbJson.string(root, "profile"), UsbJson.integer(root, "attachment", 0), planId,
                channels, keyboardInterface, codes, slotsOfKeys);
    }

    /**
     * Rechecks the plan against the device's current descriptor: every claimed interface exists once at the planned
     * alternate setting, every endpoint belongs to the claimed interfaces with the planned direction, no interface or
     * endpoint is owned by two channels, and the routed keyboard interface is not claimed.
     *
     * @param device The current descriptor of the attachment.
     * @return Null when the plan is executable, otherwise the reason.
     */
    String validate(UsbDeviceDescriptor device) {
        return validate(device, Collections.<Integer>emptySet());
    }

    /**
     * Rechecks the plan like {@link #validate(UsbDeviceDescriptor)}, and also checks that the current report layout of
     * every planned HID interface whose layout the device's forced probe policy requires still carries the planned
     * report numbering, the input report the managed driver consumes, the input length and the output report. A
     * required layout that could not be read fails the check.
     *
     * @param device The current descriptor of the attachment.
     * @param requiredLayouts The HID interfaces whose report layouts are required, see
     *                        {@link UsbCandidateRules#forcedProbeInterfaces}.
     * @return Null when the plan is executable, otherwise the reason.
     */
    String validate(UsbDeviceDescriptor device, Set<Integer> requiredLayouts) {
        Set<Integer> claimed = new HashSet<>();
        Set<Integer> endpoints = new HashSet<>();
        for (Channel channel : channels) {
            List<InterfaceDescriptor> owned = new ArrayList<>();
            for (int id : channel.claims()) {
                InterfaceDescriptor found = find(device, id, id == channel.interfaceId ? channel.alternate : 0);
                if (found == null) {
                    return "interface " + id + " of slot " + channel.slot + " is missing or repeated";
                }
                if (!claimed.add(id)) {
                    return "interface " + id + " is claimed twice";
                }
                owned.add(found);
            }
            if (channel.in >= 0 && !owns(owned, channel.in, true, endpoints)) {
                return "IN endpoint " + channel.in + " of slot " + channel.slot + " is not owned by it";
            }
            if (channel.out >= 0 && !owns(owned, channel.out, false, endpoints)) {
                return "OUT endpoint " + channel.out + " of slot " + channel.slot + " is not owned by it";
            }
            if (channel.kind == KIND_CDC_ACM && (channel.in < 0 || channel.out < 0 || channel.dataInterface < 0)) {
                return "CDC slot " + channel.slot + " misses its data interface or endpoints";
            }
            // A HID channel without an IN endpoint is output-only: it must carry output, which needs no reader.
            if (channel.kind == KIND_HID && channel.in < 0 && channel.outputPolicy == OUTPUT_NONE) {
                return "HID slot " + channel.slot + " has neither an IN endpoint nor output";
            }
            // Report layouts are read for alternate setting 0 only.
            if (channel.kind == KIND_HID && channel.alternate == 0 && requiredLayouts.contains(channel.interfaceId)) {
                String layout = layoutMismatch(channel, owned.get(0).hidReports);
                if (layout != null) {
                    return layout;
                }
            }
        }
        if (keyboardInterface >= 0 && claimed.contains(keyboardInterface)) {
            return "the routed keyboard interface is claimed";
        }
        return null;
    }

    /**
     * Returns the channel of a slot.
     *
     * @param slot The slot.
     * @return The channel, or null.
     */
    Channel channel(int slot) {
        for (Channel channel : channels) {
            if (channel.slot == slot) {
                return channel;
            }
        }
        return null;
    }

    /**
     * Finds an interface that exists exactly once.
     *
     * @param device The device.
     * @param id The interface number.
     * @param alternate The alternate setting.
     * @return The interface, or null when missing or repeated.
     */
    private static InterfaceDescriptor find(UsbDeviceDescriptor device, int id, int alternate) {
        InterfaceDescriptor found = null;
        for (InterfaceDescriptor candidate : device.interfaces) {
            if (candidate.id != id || candidate.alternateSetting != alternate) {
                continue;
            }
            if (found != null) {
                return null;
            }
            found = candidate;
        }
        return found;
    }

    /**
     * Returns whether an endpoint belongs to the claimed interfaces with a direction, and records its ownership.
     *
     * @param owned The interfaces of the channel.
     * @param address The endpoint address.
     * @param in Whether the endpoint must be IN.
     * @param endpoints The endpoints owned so far; the address is added.
     * @return True when owned by the channel and by no earlier channel.
     */
    private static boolean owns(List<InterfaceDescriptor> owned, int address, boolean in, Set<Integer> endpoints) {
        for (InterfaceDescriptor descriptor : owned) {
            for (EndpointDescriptor endpoint : descriptor.endpoints) {
                if (endpoint.address == address && endpoint.in == in) {
                    return endpoints.add(address);
                }
            }
        }
        return false;
    }

    /**
     * Checks a HID channel against the current report layout of its interface.
     *
     * @param channel The HID channel.
     * @param reports The current layout, or null when it could not be read.
     * @return Null when the layout still carries the planned reports, otherwise the reason.
     */
    private static String layoutMismatch(Channel channel, HidReportInfo reports) {
        String prefix = "the HID report layout of interface " + channel.interfaceId;
        if (reports == null) {
            return prefix + " is unavailable";
        }
        if (reports.numbered != channel.hidNumbered) {
            return prefix + " changed its report numbering";
        }
        if (channel.in >= 0 && channel.hidInputId >= 0) {
            // Same-length layouts may still number the gameplay input differently; the driver drops other IDs.
            Integer size = reports.inputSizes.get(reports.numbered ? channel.hidInputId : 0);
            if (size == null || size < channel.hidInputMinPayload) {
                return prefix + " no longer has input report " + channel.hidInputId + " of at least "
                    + channel.hidInputMinPayload + " payload bytes";
            }
        }
        if (channel.in >= 0 && channel.hidInputLength > 0 && reports.maxInputReportLength() != channel.hidInputLength) {
            return prefix + " changed its input length to " + reports.maxInputReportLength();
        }
        if (channel.hidOutputId >= 0) {
            Integer size = reports.outputSizes.get(reports.numbered ? channel.hidOutputId : 0);
            if (size == null || size + 1 != channel.hidOutputLength) {
                return prefix + " no longer has output report " + channel.hidOutputId + " of "
                    + channel.hidOutputLength + " bytes";
            }
        }
        return null;
    }

    /**
     * Returns a byte array or an empty one.
     *
     * @param bytes The bytes, or null.
     * @return The bytes, never null.
     */
    private static byte[] orEmpty(byte[] bytes) {
        return bytes == null ? new byte[0] : bytes;
    }

    /**
     * Parses terminal steps.
     *
     * @param value The channel object.
     * @param name The member name.
     * @return The steps.
     */
    private static List<Step> steps(Object value, String name) {
        List<Step> steps = new ArrayList<>();
        for (Object entry : UsbJson.array(value, name)) {
            byte[] payload = UsbJson.bytes(entry, "payload");
            if (payload == null || payload.length == 0) {
                throw new IllegalArgumentException("A terminal step has no payload");
            }
            steps.add(new Step(payload, UsbJson.bytes(entry, "reply"), UsbJson.int32(entry, "deadlineMs", 1000)));
        }
        return Collections.unmodifiableList(steps);
    }
}
