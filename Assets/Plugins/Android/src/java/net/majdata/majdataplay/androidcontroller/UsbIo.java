package net.majdata.majdataplay.androidcontroller;

import android.hardware.usb.UsbConstants;
import android.hardware.usb.UsbDevice;
import android.hardware.usb.UsbDeviceConnection;
import android.hardware.usb.UsbEndpoint;
import android.hardware.usb.UsbInterface;
import android.hardware.usb.UsbManager;
import android.hardware.usb.UsbRequest;
import android.os.Build;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.concurrent.atomic.AtomicBoolean;

/** USB host transports: device descriptor snapshots, CDC-ACM serial ports and HID interrupt channels. */
final class UsbIo {
    /** The first API level with {@code UsbRequest.queue(ByteBuffer)} and {@code requestWait(long)}. */
    static final int TIMED_REQUEST_API = 26;
    /** The standard GET_DESCRIPTOR request. */
    private static final int GET_DESCRIPTOR = 6;
    /** The HID class descriptor type. */
    private static final int HID_DESCRIPTOR = 0x21;
    /** The HID report descriptor type. */
    private static final int REPORT_DESCRIPTOR = 0x22;

    private UsbIo() {
    }

    /**
     * Returns a byte as an unsigned value.
     *
     * @param value The byte.
     * @return The value from 0 to 255.
     */
    static int u(byte value) {
        return value & 0xff;
    }

    /**
     * Reads a little-endian unsigned 16-bit value.
     *
     * @param data The bytes.
     * @param offset The offset of the low byte.
     * @return The value.
     */
    static int u16(byte[] data, int offset) {
        return u(data[offset]) | (u(data[offset + 1]) << 8);
    }

    /** Receives bytes from a reader thread. */
    interface Bytes {
        /**
         * Accepts received bytes.
         *
         * @param data The buffer; only the first {@code length} bytes are valid.
         * @param length The number of received bytes.
         */
        void accept(byte[] data, int length);
    }

    /** Receives a reader failure. */
    interface Failure {
        /**
         * Accepts a failure.
         *
         * @param message A diagnostic message for the log.
         */
        void accept(String message);
    }

    /** One interface of an attached device. */
    static final class Port {
        /** The device. */
        final UsbDevice device;
        /** The interface number. */
        final int controlId;
        /** Whether the interface is HID. */
        final boolean hid;
        /** A diagnostic name. */
        final String name;

        /**
         * Creates a port from an interface number.
         *
         * @param device The device.
         * @param controlId The interface number.
         * @param hid Whether the interface is HID.
         * @param name A diagnostic name.
         */
        Port(UsbDevice device, int controlId, boolean hid, String name) {
            this.device = device;
            this.controlId = controlId;
            this.hid = hid;
            this.name = name;
        }

        /**
         * Creates a port from an interface.
         *
         * @param device The device.
         * @param descriptor The interface.
         * @param name A diagnostic name.
         */
        Port(UsbDevice device, UsbInterface descriptor, String name) {
            this(device, descriptor.getId(), descriptor.getInterfaceClass() == InterfaceDescriptor.CLASS_HID, name);
        }
    }

    /** The exact alternate setting, endpoints and input report size an open plan validated for a HID channel. */
    static final class HidSelection {
        /** The alternate setting. */
        final int alternate;
        /** The interrupt IN endpoint address, or -1 for an output-only channel that claims no IN endpoint. */
        final int in;
        /** The interrupt OUT endpoint address, or -1 when output uses SET_REPORT. */
        final int out;
        /** The longest input report including the report-ID slot, or zero when unknown. */
        final int inputLength;

        /**
         * Creates a selection.
         *
         * @param alternate The alternate setting.
         * @param in The interrupt IN endpoint address, or -1 for an output-only channel.
         * @param out The interrupt OUT endpoint address, or -1.
         * @param inputLength The longest input report including the report-ID slot, or zero.
         */
        HidSelection(int alternate, int in, int out, int inputLength) {
            this.alternate = alternate;
            this.in = in;
            this.out = out;
            this.inputLength = inputLength;
        }
    }

    /**
     * Snapshots one attached device without opening it, for prefiltering. Interface names and the product string come
     * from Android's cached descriptors when Android exposes them; the manufacturer and HID report layouts are absent.
     *
     * @param device The device.
     * @return The snapshot, marked as not permitted.
     */
    static UsbDeviceDescriptor shallow(UsbDevice device) {
        List<InterfaceDescriptor> interfaces = new ArrayList<>();
        for (int n = 0; n < device.getInterfaceCount(); n++) {
            UsbInterface descriptor = device.getInterface(n);
            List<EndpointDescriptor> endpoints = new ArrayList<>();
            for (int e = 0; e < descriptor.getEndpointCount(); e++) {
                UsbEndpoint endpoint = descriptor.getEndpoint(e);
                endpoints.add(new EndpointDescriptor(endpoint.getAddress(), endpoint.getType(),
                        endpoint.getDirection() == UsbConstants.USB_DIR_IN, endpoint.getMaxPacketSize()));
            }
            interfaces.add(new InterfaceDescriptor(descriptor.getId(), descriptor.getAlternateSetting(),
                    descriptor.getInterfaceClass(), descriptor.getInterfaceSubclass(), descriptor.getInterfaceProtocol(),
                    descriptor.getName(), -1, null, endpoints));
        }
        // Android may protect the product string before the permission; a protected string stays unknown.
        return new UsbDeviceDescriptor(device.getDeviceName(), device.getVendorId(), device.getProductId(), null,
                safe(device::getProductName), false, interfaces);
    }

    /** Receives the diagnostic line of each forced HID report probe. */
    interface ProbeLog {
        /**
         * Accepts one diagnostic line.
         *
         * @param message The line, naming the device, interface, every transfer result and the descriptor bytes.
         */
        void line(String message);
    }

    /**
     * Snapshots one attached device. Strings and HID report descriptors are read only with the USB permission; the
     * device is opened briefly for that and closed again. A permitted device that cannot be opened, or whose raw or
     * HID report descriptors cannot be read, yields a snapshot marked incomplete, which the caller probes again. No
     * interface is claimed.
     *
     * @param manager Android's USB manager.
     * @param device The device.
     * @return The snapshot.
     */
    static UsbDeviceDescriptor describe(UsbManager manager, UsbDevice device) {
        return describe(manager, device, Collections.<Integer>emptySet(), null);
    }

    /**
     * Snapshots one attached device like {@link #describe(UsbManager, UsbDevice)}, under the forced HID probe policy
     * of its candidate rules. With an empty policy every HID report descriptor is read without a claim. Otherwise only
     * the named interfaces' report descriptors are read and decide completeness; every other HID interface keeps its
     * shallow metadata without a layout and never makes the snapshot incomplete. A named interface whose unclaimed
     * read fails, such as because the kernel's HID driver owns it, is claimed on the same connection when it is the
     * device's unique alternate setting 0 HID interface with an interrupt IN endpoint, read once more and released
     * before the connection closes. Nothing else is ever claimed.
     *
     * @param manager Android's USB manager.
     * @param device The device.
     * @param forcedProbe The HID interfaces whose report descriptors are required, see
     *                    {@link UsbCandidateRules#forcedProbeInterfaces}; empty for the unclaimed policy.
     * @param log Receives one diagnostic line per forced probe, or null.
     * @return The snapshot.
     */
    static UsbDeviceDescriptor describe(UsbManager manager, UsbDevice device, Set<Integer> forcedProbe, ProbeLog log) {
        boolean permitted = manager.hasPermission(device);
        UsbDeviceConnection connection = permitted ? manager.openDevice(device) : null;
        boolean complete = !permitted || connection != null;
        try {
            Map<Integer, String> names = new HashMap<>();
            Map<Integer, Integer> unions = new HashMap<>();
            Map<Integer, Integer> reportLengths = new HashMap<>();
            if (connection != null && !parseRawDescriptors(connection, names, unions, reportLengths)) {
                complete = false;
            }
            List<InterfaceDescriptor> interfaces = new ArrayList<>();
            for (int n = 0; n < device.getInterfaceCount(); n++) {
                UsbInterface descriptor = device.getInterface(n);
                String name = names.get(descriptor.getId());
                if (name == null || name.isEmpty()) {
                    name = descriptor.getName();
                }
                HidReportInfo reports = null;
                if (connection != null && descriptor.getInterfaceClass() == InterfaceDescriptor.CLASS_HID
                        && descriptor.getAlternateSetting() == 0) {
                    if (forcedProbe.isEmpty()) {
                        reports = readReports(connection, descriptor.getId(),
                                reportLengths.get(interfaceKey(descriptor.getId(), descriptor.getAlternateSetting())));
                        if (reports == null) {
                            complete = false;
                        }
                    }
                    else if (forcedProbe.contains(descriptor.getId())) {
                        ReportProbe probe = ReportProbe.run(connection, device, descriptor,
                                reportLengths.get(interfaceKey(descriptor.getId(), descriptor.getAlternateSetting())));
                        reports = probe.reports;
                        if (!probe.settled) {
                            complete = false;
                        }
                        if (log != null) {
                            log.line(probe.describe(device.getDeviceName()));
                        }
                    }
                    // Any other HID interface of a forced-probe device keeps its shallow metadata.
                }
                List<EndpointDescriptor> endpoints = new ArrayList<>();
                for (int e = 0; e < descriptor.getEndpointCount(); e++) {
                    UsbEndpoint endpoint = descriptor.getEndpoint(e);
                    endpoints.add(new EndpointDescriptor(endpoint.getAddress(), endpoint.getType(),
                            endpoint.getDirection() == UsbConstants.USB_DIR_IN, endpoint.getMaxPacketSize()));
                }
                Integer union = unions.get(descriptor.getId());
                interfaces.add(new InterfaceDescriptor(descriptor.getId(), descriptor.getAlternateSetting(),
                        descriptor.getInterfaceClass(), descriptor.getInterfaceSubclass(),
                        descriptor.getInterfaceProtocol(), name, union == null ? -1 : union, reports, endpoints));
            }
            return new UsbDeviceDescriptor(device.getDeviceName(), device.getVendorId(), device.getProductId(),
                    permitted ? safe(device::getManufacturerName) : null, safe(device::getProductName), permitted,
                    interfaces, complete);
        }
        finally {
            if (connection != null) {
                connection.close();
            }
        }
    }

    /** Reads an optional device string. */
    private interface StringSource {
        /**
         * Reads the string.
         *
         * @return The string, or null.
         */
        String get();
    }

    /**
     * Reads a device string that newer Android versions protect.
     *
     * @param source The string accessor.
     * @return The string, or null when unavailable.
     */
    private static String safe(StringSource source) {
        try {
            return source.get();
        }
        catch (SecurityException denied) {
            return null;
        }
    }

    /**
     * Walks the raw configuration descriptors for interface strings, CDC union functional descriptors and HID report
     * descriptor lengths.
     *
     * @param connection The open device.
     * @param names Receives interface strings by interface number.
     * @param unions Receives the CDC data interface by control interface number.
     * @param reportLengths Receives the HID report descriptor length by interface number and alternate setting, see
     *                      {@link #interfaceKey(int, int)}, so a later alternate setting never replaces another one's.
     * @return False when the raw descriptors could not be read.
     */
    private static boolean parseRawDescriptors(UsbDeviceConnection connection, Map<Integer, String> names,
                                               Map<Integer, Integer> unions, Map<Integer, Integer> reportLengths) {
        byte[] raw = connection.getRawDescriptors();
        if (raw == null) {
            return false;
        }
        byte[] languages = new byte[255];
        int count = connection.controlTransfer(0x80, GET_DESCRIPTOR, 0x300, 0, languages, languages.length, 300);
        int language = count >= 4 ? u16(languages, 2) : 0x0409;
        int current = -1;
        int alternate = 0;
        for (int position = 0; position + 2 <= raw.length; ) {
            int length = u(raw[position]);
            int type = u(raw[position + 1]);
            if (length < 2 || position + length > raw.length) {
                break;
            }
            if (type == 4 && length >= 9) {
                current = u(raw[position + 2]);
                alternate = u(raw[position + 3]);
                int index = u(raw[position + 8]);
                String name = readString(connection, index, language);
                if (name != null && !names.containsKey(current)) {
                    names.put(current, name);
                }
            }
            else if (type == 0x24 && length >= 5 && u(raw[position + 2]) == 6
                    && u(raw[position + 3]) == current) {
                unions.put(current, u(raw[position + 4]));
            }
            else if (type == HID_DESCRIPTOR && length >= 9 && u(raw[position + 6]) == REPORT_DESCRIPTOR) {
                reportLengths.put(interfaceKey(current, alternate), u16(raw, position + 7));
            }
            position += length;
        }
        return true;
    }

    /**
     * Returns the key of an interface's alternate setting in the raw descriptor maps.
     *
     * @param id The interface number, 0 to 255.
     * @param alternate The alternate setting, 0 to 255.
     * @return The key.
     */
    private static int interfaceKey(int id, int alternate) {
        return id << 8 | alternate;
    }

    /**
     * Reads a UTF-16LE string descriptor.
     *
     * @param connection The open device.
     * @param index The string index; zero means none.
     * @param language The language ID.
     * @return The string, or null.
     */
    private static String readString(UsbDeviceConnection connection, int index, int language) {
        if (index <= 0) {
            return null;
        }
        byte[] buffer = new byte[255];
        int count = connection.controlTransfer(0x80, GET_DESCRIPTOR, 0x300 | index, language, buffer, buffer.length, 300);
        if (count < 2) {
            return null;
        }
        int end = Math.min(count, u(buffer[0]));
        if (end < 2) {
            return null;
        }
        return new String(buffer, 2, (end - 2) & ~1, StandardCharsets.UTF_16LE);
    }

    /**
     * Reads and parses an interface's HID report descriptor.
     *
     * @param connection The open device.
     * @param interfaceId The interface number.
     * @param length The descriptor length from the HID class descriptor, or null.
     * @return The report layout, or null when unavailable.
     */
    private static HidReportInfo readReports(UsbDeviceConnection connection, int interfaceId, Integer length) {
        byte[] buffer = new byte[reportBufferSize(length)];
        int count = readReportDescriptor(connection, interfaceId, buffer);
        if (count <= 0) {
            return null;
        }
        return HidReportInfo.parse(Arrays.copyOf(buffer, count));
    }

    /**
     * Returns the buffer size of a HID report descriptor read.
     *
     * @param length The descriptor length from the HID class descriptor, or null.
     * @return The advertised length up to 4096 bytes, or 1024 bytes when unknown.
     */
    private static int reportBufferSize(Integer length) {
        return length == null || length <= 0 ? 1024 : Math.min(length, 4096);
    }

    /**
     * Requests an interface's HID report descriptor with {@code GET_DESCRIPTOR(REPORT)}.
     *
     * @param connection The open device.
     * @param interfaceId The interface number.
     * @param buffer Receives the descriptor.
     * @return The transferred byte count, or a negative value when the transfer failed.
     */
    private static int readReportDescriptor(UsbDeviceConnection connection, int interfaceId, byte[] buffer) {
        return connection.controlTransfer(0x81, GET_DESCRIPTOR, REPORT_DESCRIPTOR << 8, interfaceId, buffer,
                buffer.length, 500);
    }

    /**
     * One forced HID report probe of a required interface: the unclaimed read and, when it fails, the scoped claim,
     * the second read and the release. Records every stage for its single diagnostic line.
     */
    static final class ReportProbe {
        /** The interface number. */
        final int interfaceId;
        /** The alternate setting. */
        final int alternate;
        /** The descriptor length the HID class descriptor advertises, or -1 when unknown. */
        final int advertised;
        /** The result of the unclaimed read: the byte count, or a negative value. */
        int unclaimed;
        /**
         * The claim stage: {@code not needed}, {@code ineligible} for an interface that is not the unique alternate
         * setting 0 HID interface with an interrupt IN endpoint, {@code claimed}, {@code refused} or {@code threw}.
         */
        String claim = "not needed";
        /** The result of the read after the claim, or {@link Integer#MIN_VALUE} when none ran. */
        int claimedRead = Integer.MIN_VALUE;
        /** Whether a successful claim was released again; null when nothing was claimed. */
        Boolean released;
        /** The descriptor bytes read, or null. */
        byte[] bytes;
        /** The parsed layout, or null. */
        HidReportInfo reports;
        /**
         * Whether the probe is final: true for a complete descriptor, also a malformed one, which a repeated probe
         * would not change; false for an unreadable descriptor or a short read, which the caller probes again.
         */
        boolean settled;
        /** The outcome: {@code parsed}, {@code malformed}, {@code short} or {@code unreadable}. */
        String result = "unreadable";

        /**
         * Creates a probe record.
         *
         * @param interfaceId The interface number.
         * @param alternate The alternate setting.
         * @param advertised The advertised descriptor length, or -1.
         */
        private ReportProbe(int interfaceId, int alternate, int advertised) {
            this.interfaceId = interfaceId;
            this.alternate = alternate;
            this.advertised = advertised;
        }

        /**
         * Reads a required interface's report descriptor, claiming the interface for one more read when the unclaimed
         * read fails and the interface is eligible. A claim is released before this returns, also when the read or
         * the release throws; the caller closes the connection afterwards.
         *
         * @param connection The open device.
         * @param device The device.
         * @param intf The interface.
         * @param length The descriptor length from the HID class descriptor, or null.
         * @return The probe record.
         */
        static ReportProbe run(UsbDeviceConnection connection, UsbDevice device, UsbInterface intf, Integer length) {
            ReportProbe probe = new ReportProbe(intf.getId(), intf.getAlternateSetting(),
                    length == null || length <= 0 ? -1 : length);
            byte[] buffer = new byte[reportBufferSize(length)];
            probe.unclaimed = readReportDescriptor(connection, intf.getId(), buffer);
            int count = probe.unclaimed;
            if (count <= 0) {
                count = probe.claimAndRead(connection, device, intf, buffer);
            }
            if (count <= 0) {
                return probe;
            }
            probe.bytes = Arrays.copyOf(buffer, count);
            if (probe.advertised > 0 && count < Math.min(probe.advertised, buffer.length)) {
                // A positive read shorter than the advertised descriptor is incomplete, not a layout.
                probe.result = "short";
                return probe;
            }
            probe.settled = true;
            probe.reports = HidReportInfo.parse(probe.bytes);
            probe.result = probe.reports == null ? "malformed" : "parsed";
            return probe;
        }

        /**
         * Claims the exact interface, reads its report descriptor once more and releases it again.
         *
         * @param connection The open device.
         * @param device The device.
         * @param intf The interface.
         * @param buffer Receives the descriptor.
         * @return The transferred byte count, or a negative value.
         */
        private int claimAndRead(UsbDeviceConnection connection, UsbDevice device, UsbInterface intf, byte[] buffer) {
            if (!eligible(device, intf)) {
                claim = "ineligible";
                return -1;
            }
            boolean claimed = false;
            try {
                claimed = connection.claimInterface(intf, true);
                claim = claimed ? "claimed" : "refused";
                if (claimed) {
                    claimedRead = readReportDescriptor(connection, intf.getId(), buffer);
                }
                return claimed ? claimedRead : -1;
            }
            catch (RuntimeException error) {
                claim = "threw " + error.getClass().getSimpleName();
                return -1;
            }
            finally {
                if (claimed) {
                    try {
                        released = connection.releaseInterface(intf);
                    }
                    catch (RuntimeException error) {
                        released = false;
                    }
                }
            }
        }

        /**
         * Returns whether an interface may be claimed for a probe: the device's only interface with its number in
         * alternate setting 0, of the HID class, with an interrupt IN endpoint.
         *
         * @param device The device.
         * @param intf The interface.
         * @return True when eligible.
         */
        static boolean eligible(UsbDevice device, UsbInterface intf) {
            if (intf.getAlternateSetting() != 0 || intf.getInterfaceClass() != InterfaceDescriptor.CLASS_HID) {
                return false;
            }
            int matches = 0;
            for (int n = 0; n < device.getInterfaceCount(); n++) {
                UsbInterface candidate = device.getInterface(n);
                if (candidate.getId() == intf.getId() && candidate.getAlternateSetting() == 0) {
                    matches++;
                }
            }
            if (matches != 1) {
                return false;
            }
            for (int e = 0; e < intf.getEndpointCount(); e++) {
                UsbEndpoint endpoint = intf.getEndpoint(e);
                if (endpoint.getType() == UsbConstants.USB_ENDPOINT_XFER_INT
                        && endpoint.getDirection() == UsbConstants.USB_DIR_IN) {
                    return true;
                }
            }
            return false;
        }

        /**
         * Returns the probe's single diagnostic line.
         *
         * @param deviceName The device path, which identifies the attachment.
         * @return The line with every stage, the descriptor bytes in hex and the parsed report IDs and sizes.
         */
        String describe(String deviceName) {
            StringBuilder line = new StringBuilder(160 + (bytes == null ? 0 : bytes.length * 3));
            line.append("HID report probe ").append(deviceName).append(" IF").append(interfaceId).append("/alt")
                    .append(alternate).append(" advertised=").append(advertised).append(" unclaimed=").append(unclaimed)
                    .append(" claim=").append(claim);
            if (released != null) {
                line.append(" released=").append(released);
            }
            if (claimedRead != Integer.MIN_VALUE) {
                line.append(" claimedRead=").append(claimedRead);
            }
            line.append(" result=").append(result);
            if (reports != null) {
                line.append(" layout=").append(reports.describe());
            }
            if (bytes != null) {
                line.append(" descriptor=").append(hex(bytes));
            }
            return line.toString();
        }

        /**
         * Formats bytes as space-separated upper-case hex.
         *
         * @param data The bytes.
         * @return The hex string.
         */
        static String hex(byte[] data) {
            StringBuilder text = new StringBuilder(data.length * 3);
            for (int i = 0; i < data.length; i++) {
                if (i > 0) {
                    text.append(' ');
                }
                text.append(String.format(Locale.ROOT, "%02X", data[i] & 0xff));
            }
            return text.toString();
        }
    }

    /**
     * Finds an interface with alternate setting zero.
     *
     * @param device The device.
     * @param id The interface number.
     * @return The interface.
     * @throws IOException The interface does not exist.
     */
    private static UsbInterface byId(UsbDevice device, int id) throws IOException {
        return byId(device, id, 0);
    }

    /**
     * Finds an interface with an alternate setting.
     *
     * @param device The device.
     * @param id The interface number.
     * @param alternate The alternate setting.
     * @return The interface.
     * @throws IOException The interface does not exist.
     */
    private static UsbInterface byId(UsbDevice device, int id, int alternate) throws IOException {
        for (int n = 0; n < device.getInterfaceCount(); n++) {
            UsbInterface candidate = device.getInterface(n);
            if (candidate.getId() == id && candidate.getAlternateSetting() == alternate) {
                return candidate;
            }
        }
        throw new IOException("USB interface " + id + " not found");
    }

    /** The timeout of one CDC bulk read, in milliseconds. */
    static final int READ_TIMEOUT_MS = 200;

    /**
     * Tells a persistent CDC read error from an idle stream. Android's {@code bulkTransfer} returns a negative value
     * both when a read times out and when it fails, so a negative result counts as an error only when it returned
     * well before the timeout; zero bytes and timeouts are idle reads. A bounded run of consecutive errors ends the
     * reader, so its failure enters the retry path instead of spinning forever.
     */
    static final class ReadErrors {
        /** The number of consecutive errors that ends the reader. */
        static final int MAX_CONSECUTIVE = 5;

        /** The number of consecutive errors so far. */
        private int consecutive;

        /** Forgets earlier errors after bytes were received. */
        void reset() {
            consecutive = 0;
        }

        /**
         * Records one read that returned no bytes.
         *
         * @param count The {@code bulkTransfer} result: zero or negative.
         * @param elapsedNanos How long the read took.
         * @return True when {@link #MAX_CONSECUTIVE} errors occurred in a row.
         */
        boolean failed(int count, long elapsedNanos) {
            boolean timedOut = elapsedNanos >= TimeUnit.MILLISECONDS.toNanos(READ_TIMEOUT_MS) / 2;
            if (count >= 0 || timedOut) {
                consecutive = 0;
                return false;
            }
            consecutive++;
            return consecutive >= MAX_CONSECUTIVE;
        }
    }

    /** The line settings of a CDC-ACM port. */
    static final class LineSettings {
        /** The baud rate. */
        final int baud;
        /** The data bits. */
        final int dataBits;
        /** The stop bits: 1 or 2. */
        final int stopBits;
        /** The CDC parity type, zero for none. */
        final int parity;
        /** Whether DTR is asserted. */
        final boolean dtr;
        /** Whether RTS is asserted. */
        final boolean rts;

        /**
         * Creates line settings.
         *
         * @param baud The baud rate.
         * @param dataBits The data bits.
         * @param stopBits The stop bits: 1 or 2.
         * @param parity The CDC parity type, zero for none.
         * @param dtr Whether DTR is asserted.
         * @param rts Whether RTS is asserted.
         */
        LineSettings(int baud, int dataBits, int stopBits, int parity, boolean dtr, boolean rts) {
            this.baud = baud;
            this.dataBits = dataBits;
            this.stopBits = stopBits;
            this.parity = parity;
            this.dtr = dtr;
            this.rts = rts;
        }

        /**
         * Returns 8N1 at a baud rate with DTR and RTS asserted.
         *
         * @param baud The baud rate.
         * @return The settings.
         */
        static LineSettings eightN1(int baud) {
            return new LineSettings(baud, 8, 1, 0, true, true);
        }

        /**
         * Encodes the SET_LINE_CODING payload.
         *
         * @return Seven bytes: the little-endian baud rate, the stop-bit format, the parity and the data bits.
         */
        byte[] coding() {
            int format = stopBits == 2 ? 2 : 0;
            return new byte[]{(byte) baud, (byte) (baud >> 8), (byte) (baud >> 16), (byte) (baud >> 24),
                (byte) format, (byte) parity, (byte) dataBits};
        }

        /**
         * Returns the SET_CONTROL_LINE_STATE value.
         *
         * @return Bit 0 for DTR and bit 1 for RTS.
         */
        int controlLines() {
            return (dtr ? 1 : 0) | (rts ? 2 : 0);
        }
    }

    /** A CDC-ACM serial port with its own device handle. */
    static final class Cdc implements AutoCloseable {
        /** The device handle. */
        private final UsbDeviceConnection conn;
        /** The control and data interfaces. */
        private UsbInterface control, data;
        /** The bulk endpoints. */
        private UsbEndpoint in, out;
        /** Whether the port is open. */
        private volatile boolean open = true;
        /** The reader thread. */
        private Thread reader;

        /**
         * Opens a CDC-ACM port at 8N1 with DTR and RTS set, finding the data interface through the CDC union.
         *
         * @param manager Android's USB manager.
         * @param port The control interface.
         * @param baud The baud rate.
         * @throws IOException The port could not be opened; nothing stays open.
         */
        Cdc(UsbManager manager, Port port, int baud) throws IOException {
            this(manager, port, -1, -1, -1, LineSettings.eightN1(baud));
        }

        /**
         * Opens a CDC-ACM port.
         *
         * @param manager Android's USB manager.
         * @param port The control interface.
         * @param dataId The data interface, or -1 for the CDC union, falling back to the next interface.
         * @param inAddress The bulk IN endpoint address, or -1 for the data interface's first one.
         * @param outAddress The bulk OUT endpoint address, or -1 for the data interface's first one.
         * @param line The line settings.
         * @throws IOException The port could not be opened; nothing stays open.
         */
        Cdc(UsbManager manager, Port port, int dataId, int inAddress, int outAddress, LineSettings line)
                throws IOException {
            if (port.hid) {
                throw new IOException("Not a serial interface");
            }
            if (!manager.hasPermission(port.device)) {
                throw new IOException("USB permission missing");
            }
            conn = manager.openDevice(port.device);
            if (conn == null) {
                throw new IOException("USB device could not be opened");
            }
            try {
                control = byId(port.device, port.controlId);
                data = byId(port.device, dataId >= 0 ? dataId : unionData(conn.getRawDescriptors(), control.getId()));
                if (data.getInterfaceClass() != InterfaceDescriptor.CLASS_CDC_DATA) {
                    throw new IOException("Not a CDC data interface");
                }
                if (!conn.claimInterface(control, true) || !conn.claimInterface(data, true)) {
                    throw new IOException("CDC interface busy");
                }
                for (int n = 0; n < data.getEndpointCount(); n++) {
                    UsbEndpoint endpoint = data.getEndpoint(n);
                    if (endpoint.getType() != UsbConstants.USB_ENDPOINT_XFER_BULK) {
                        continue;
                    }
                    if (endpoint.getDirection() == UsbConstants.USB_DIR_IN) {
                        if (in == null && (inAddress < 0 || endpoint.getAddress() == inAddress)) {
                            in = endpoint;
                        }
                    }
                    else if (out == null && (outAddress < 0 || endpoint.getAddress() == outAddress)) {
                        out = endpoint;
                    }
                }
                if (in == null || out == null) {
                    throw new IOException("CDC bulk endpoints missing");
                }
                byte[] coding = line.coding();
                if (conn.controlTransfer(0x21, 0x20, 0, control.getId(), coding, coding.length, 1000) != 7) {
                    throw new IOException("CDC line coding failed");
                }
                if (conn.controlTransfer(0x21, 0x22, line.controlLines(), control.getId(), null, 0, 1000) < 0) {
                    throw new IOException("CDC DTR/RTS failed");
                }
            }
            catch (Exception error) {
                close();
                throw error instanceof IOException ? (IOException) error : new IOException(error);
            }
        }

        /**
         * Returns the data interface a CDC union functional descriptor names for a control interface.
         *
         * @param raw The raw configuration descriptors, or null.
         * @param controlId The control interface number.
         * @return The data interface, or the next interface number without a union.
         */
        static int unionData(byte[] raw, int controlId) {
            int current = -1;
            if (raw != null) {
                for (int p = 0; p + 2 <= raw.length; ) {
                    int len = u(raw[p]);
                    int type = u(raw[p + 1]);
                    if (len < 2 || p + len > raw.length) {
                        break;
                    }
                    if (type == 4 && len >= 9) {
                        current = u(raw[p + 2]);
                    }
                    if (type == 0x24 && len >= 5 && u(raw[p + 2]) == 6 && current == controlId
                            && u(raw[p + 3]) == controlId) {
                        return u(raw[p + 4]);
                    }
                    p += len;
                }
            }
            return controlId + 1;
        }

        /**
         * Starts the reader thread.
         *
         * @param callback Receives incoming bytes.
         * @param failure Receives a reader failure while the port is open.
         */
        void start(Bytes callback, Failure failure) {
            reader = new Thread(() -> {
                byte[] buffer = new byte[1024];
                ReadErrors errors = new ReadErrors();
                try {
                    while (open) {
                        long started = System.nanoTime();
                        int count = conn.bulkTransfer(in, buffer, buffer.length, READ_TIMEOUT_MS);
                        if (count > 0) {
                            errors.reset();
                            callback.accept(buffer, count);
                        }
                        else if (open && errors.failed(count, System.nanoTime() - started)) {
                            throw new IOException("CDC read failed " + ReadErrors.MAX_CONSECUTIVE + " times in a row");
                        }
                    }
                }
                catch (Exception error) {
                    if (open) {
                        failure.accept(error.toString());
                    }
                }
            }, "AndroidController-CDC-" + control.getId());
            reader.start();
        }

        /**
         * Writes bytes in packets of at most 32 bytes.
         *
         * @param bytes The bytes.
         * @throws IOException The port is closed or a transfer failed.
         */
        synchronized void write(byte[] bytes) throws IOException {
            if (!open) {
                throw new IOException("CDC port is closed");
            }
            for (int offset = 0; offset < bytes.length; ) {
                int count = Math.min(32, bytes.length - offset);
                int sent = conn.bulkTransfer(out, bytes, offset, count, 1000);
                if (sent <= 0) {
                    throw new IOException("CDC write failed at " + offset + "/" + bytes.length);
                }
                offset += sent;
            }
        }

        @Override
        public void close() {
            open = false;
            try {
                if (control != null) {
                    conn.controlTransfer(0x21, 0x22, 0, control.getId(), null, 0, 100);
                }
            }
            catch (Exception ignored) {
                // The device may already be gone.
            }
            try {
                if (data != null) {
                    conn.releaseInterface(data);
                }
                if (control != null) {
                    conn.releaseInterface(control);
                }
            }
            catch (Exception ignored) {
                // The device may already be gone.
            }
            conn.close();
            if (reader != null && Thread.currentThread() != reader) {
                try {
                    reader.join(500);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }
        }
    }

    /**
     * A HID interface with an interrupt IN reader and output through interrupt OUT or SET_REPORT. One reader thread
     * drains every completion of this handle, so an output completion never steals an input report. On API 26 and
     * later the reader waits with a timeout; on API 25 it uses the untimed request API and is unblocked by
     * cancellation and closing the handle. An output-only handle, whose plan names no IN endpoint, claims no IN
     * endpoint and runs no reader: it writes interrupt OUT with a bounded synchronous transfer, or SET_REPORT, so its
     * output never depends on input.
     */
    static final class Hid implements AutoCloseable {
        /** The longest synchronous interrupt OUT transfer of an output-only handle, in milliseconds. */
        static final int OUTPUT_ONLY_TIMEOUT_MS = 500;
        /** The device handle. */
        private final UsbDeviceConnection conn;
        /** The claimed interface. */
        private UsbInterface intf;
        /** The input request. */
        private final UsbRequest request = new UsbRequest();
        /** The interrupt output request; replaced by {@link #resetOutput()} after a failure. */
        private volatile UsbRequest outputRequest = new UsbRequest();
        /**
         * Output requests replaced after a failure. A canceled request is never reused, but it may still complete
         * late; it stays referenced, so its buffer stays valid, until the handle is closed.
         */
        private final List<UsbRequest> retiredOutputs = new CopyOnWriteArrayList<>();
        /** The interrupt OUT endpoint, or null when output uses SET_REPORT. */
        private UsbEndpoint outputEndpoint;
        /** Whether output uses the interrupt OUT endpoint. */
        private boolean interruptOutput;
        /** Whether output can never work on this handle, because its OUT endpoint could not be initialized. */
        private boolean outputUnavailable;
        /** Whether the reader thread ended; output then cannot be completed on this handle. */
        private volatile boolean readerEnded;
        /** Serializes request submission against closing. */
        private final Object submissionLock = new Object();
        /** Whether the handle is open. */
        private volatile boolean open = true;
        /** The reader thread. */
        private Thread reader;
        /** Whether {@link #close()} ran. */
        private final AtomicBoolean closed = new AtomicBoolean();
        /** Whether output is disabled on this handle after a failure. */
        private volatile boolean outputFailed;
        /** The output in flight, or null. */
        private volatile Output pendingOutput;
        /** Whether received reports get a leading zero report-ID slot. */
        private final boolean prependReportId;
        /** Whether the plan names no IN endpoint, so the handle reads nothing and writes without a reader. */
        private final boolean outputOnly;
        /** The claimed interrupt IN endpoint, or null for an output-only handle. */
        private UsbEndpoint inEndpoint;
        /** The size of each input transfer in bytes. */
        private int readCapacity;

        /** One interrupt output transfer. */
        private static final class Output {
            /** The transfer buffer. */
            final ByteBuffer buffer;
            /** The wire length. */
            final int length;
            /** Completes with the number of transferred bytes. */
            final CompletableFuture<Integer> completion = new CompletableFuture<>();

            /**
             * Creates an output transfer.
             *
             * @param report The wire bytes.
             */
            Output(byte[] report) {
                length = report.length;
                buffer = ByteBuffer.allocateDirect(Math.max(1, report.length));
                buffer.put(report).flip();
            }
        }

        /**
         * Opens a HID interface and starts its reader. Reports are delivered as received.
         *
         * @param manager Android's USB manager.
         * @param port The HID interface.
         * @param listener Receives input reports on the reader thread.
         * @param failure Receives a reader failure while the handle is open.
         * @throws IOException The interface could not be opened; nothing stays open.
         */
        Hid(UsbManager manager, Port port, Bytes listener, Failure failure) throws IOException {
            this(manager, port, false, listener, failure);
        }

        /**
         * Opens a HID interface and starts its reader.
         *
         * @param manager Android's USB manager.
         * @param port The HID interface.
         * @param prependReportId Whether the device sends unnumbered reports, which get a leading zero report-ID
         *                        slot as HidSharp delivers them.
         * @param listener Receives input reports on the reader thread.
         * @param failure Receives a reader failure while the handle is open.
         * @throws IOException The interface could not be opened; nothing stays open.
         */
        Hid(UsbManager manager, Port port, boolean prependReportId, Bytes listener, Failure failure) throws IOException {
            this(manager, port, null, prependReportId);
            start(listener, failure);
        }

        /**
         * Opens and claims the HID interface of a plan, without starting its reader: the caller announces the handle
         * first and then calls {@link #start(Bytes, Failure)}. A selection without an IN endpoint opens an output-only
         * handle, which needs an interrupt OUT endpoint or SET_REPORT and never starts a reader.
         *
         * @param manager Android's USB manager.
         * @param port The HID interface.
         * @param selection The plan's exact alternate setting, endpoints and report size.
         * @param prependReportId Whether the device sends unnumbered reports, which get a leading zero report-ID
         *                        slot as HidSharp delivers them.
         * @throws IOException The interface, its alternate setting or a planned endpoint could not be opened; nothing
         *                     stays open.
         */
        Hid(UsbManager manager, Port port, HidSelection selection, boolean prependReportId) throws IOException {
            this.prependReportId = prependReportId;
            outputOnly = selection != null && selection.in < 0;
            if (!manager.hasPermission(port.device)) {
                throw new IOException("USB permission missing");
            }
            conn = manager.openDevice(port.device);
            if (conn == null) {
                throw new IOException("USB device could not be opened");
            }
            try {
                int alternate = selection == null ? 0 : selection.alternate;
                intf = byId(port.device, port.controlId, alternate);
                if (!port.hid || !conn.claimInterface(intf, true)) {
                    throw new IOException("HID interface busy");
                }
                if (alternate != 0 && !conn.setInterface(intf)) {
                    throw new IOException("HID alternate setting failed");
                }
                UsbEndpoint outEndpoint = null;
                for (int n = 0; n < intf.getEndpointCount(); n++) {
                    UsbEndpoint endpoint = intf.getEndpoint(n);
                    if (endpoint.getType() != EndpointDescriptor.TYPE_INTERRUPT) {
                        continue;
                    }
                    boolean in = endpoint.getDirection() == UsbConstants.USB_DIR_IN;
                    if (selection == null) {
                        // Without a plan, the last interrupt endpoint of each direction is used.
                        if (in) {
                            inEndpoint = endpoint;
                        }
                        else {
                            outEndpoint = endpoint;
                        }
                    }
                    else if (in && endpoint.getAddress() == selection.in) {
                        inEndpoint = endpoint;
                    }
                    else if (!in && endpoint.getAddress() == selection.out) {
                        outEndpoint = endpoint;
                    }
                }
                if (outputOnly) {
                    // An output-only handle never claims or queues the IN endpoint.
                    inEndpoint = null;
                }
                else if (inEndpoint == null || !request.initialize(conn, inEndpoint)) {
                    throw new IOException("HID interrupt IN endpoint missing");
                }
                if (selection != null && selection.out >= 0 && outEndpoint == null) {
                    throw new IOException("HID interrupt OUT endpoint " + selection.out + " missing");
                }
                // A missing OUT endpoint uses the standard HID SET_REPORT path. Failure to initialize an existing
                // endpoint does not guess another transport. An output-only handle has no reader to drain request
                // completions, so it writes its OUT endpoint with bounded synchronous transfers instead.
                if (outEndpoint != null) {
                    outputEndpoint = outEndpoint;
                    interruptOutput = outputOnly || outputRequest.initialize(conn, outEndpoint);
                    outputUnavailable = !interruptOutput;
                    outputFailed = outputUnavailable;
                }
                if (!outputOnly) {
                    int wireLength = selection == null ? 0 : selection.inputLength - (prependReportId ? 1 : 0);
                    readCapacity = readCapacity(wireLength, inEndpoint.getMaxPacketSize());
                }
            }
            catch (Exception error) {
                close();
                throw error instanceof IOException ? (IOException) error : new IOException(error);
            }
        }

        /**
         * Starts the input reader once. Reports are delivered as received.
         *
         * @param listener Receives input reports on the reader thread.
         * @param failure Receives a reader failure while the handle is open.
         * @throws IOException The handle is already closed, its reader runs, or it is output-only.
         */
        void start(Bytes listener, Failure failure) throws IOException {
            synchronized (submissionLock) {
                if (!open || closed.get() || reader != null) {
                    throw new IOException("HID handle is closed or already reading");
                }
                if (outputOnly) {
                    throw new IOException("HID handle is output-only");
                }
                final int capacity = readCapacity;
                reader = new Thread(() -> read(capacity, listener, failure), "AndroidController-HID");
                reader.start();
            }
        }

        /**
         * Returns the size of each input transfer: the planned report rounded up to whole packets, so a report that
         * spans several packets arrives in one transfer and a report of exactly one packet completes it, or 64 bytes
         * and at least one packet without a planned size.
         *
         * @param wireLength The longest input report on the wire, or zero when unknown.
         * @param maxPacket The endpoint's maximum packet size.
         * @return The transfer size in bytes.
         */
        static int readCapacity(int wireLength, int maxPacket) {
            int packet = Math.max(1, maxPacket);
            if (wireLength <= 0) {
                return Math.max(64, packet);
            }
            return (wireLength + packet - 1) / packet * packet;
        }

        /**
         * Returns the address of the claimed interrupt IN endpoint.
         *
         * @return The address, or -1 for an output-only handle.
         */
        int inAddress() {
            return inEndpoint == null ? -1 : inEndpoint.getAddress();
        }

        /**
         * Returns whether the handle is output-only: it claims no IN endpoint and runs no reader.
         *
         * @return True when the plan named no IN endpoint.
         */
        boolean outputOnly() {
            return outputOnly;
        }

        /**
         * Returns the address of the interrupt OUT endpoint.
         *
         * @return The address, or -1 when output uses SET_REPORT.
         */
        int outAddress() {
            return outputEndpoint == null ? -1 : outputEndpoint.getAddress();
        }

        /**
         * Returns the size of each input transfer.
         *
         * @return The size in bytes; zero for an output-only handle.
         */
        int readCapacity() {
            return readCapacity;
        }

        /**
         * Returns whether the timed request API is available.
         *
         * @return True on API 26 and later.
         */
        static boolean timedRequests() {
            return Build.VERSION.SDK_INT >= TIMED_REQUEST_API;
        }

        /**
         * The reader loop. Reader thread.
         *
         * @param capacity The input buffer size.
         * @param listener Receives input reports.
         * @param failure Receives a failure while open.
         */
        private void read(int capacity, Bytes listener, Failure failure) {
            boolean timed = timedRequests();
            ByteBuffer buffer = ByteBuffer.allocateDirect(capacity);
            boolean queued = false;
            try {
                while (open) {
                    if (!queued) {
                        synchronized (submissionLock) {
                            if (!open) {
                                break;
                            }
                            buffer.clear();
                            boolean accepted = timed ? request.queue(buffer) : queueUntimed(request, buffer, capacity);
                            if (!accepted) {
                                throw new IOException("HID input queue failed");
                            }
                            queued = true;
                        }
                    }
                    UsbRequest done;
                    if (timed) {
                        try {
                            done = conn.requestWait(1000);
                        }
                        catch (TimeoutException timeout) {
                            continue;
                        }
                    }
                    else {
                        done = waitUntimed(conn);
                    }
                    if (!open) {
                        break;
                    }
                    if (done == null) {
                        throw new IOException("HID connection closed");
                    }
                    if (done == outputRequest) {
                        Output output = pendingOutput;
                        if (output != null) {
                            // Both request APIs leave the transferred length in the buffer position.
                            output.completion.complete(output.buffer.position());
                        }
                        continue;
                    }
                    if (retiredOutputs.contains(done)) {
                        // A late completion of an output request replaced after a failure.
                        continue;
                    }
                    if (done != request) {
                        throw new IOException("HID connection ended");
                    }
                    queued = false;
                    // Both request APIs leave the transferred length in the buffer position, so a short report never
                    // publishes stale bytes from an earlier, longer one.
                    int count = buffer.position();
                    if (count <= 0) {
                        continue;
                    }
                    int offset = prependReportId ? 1 : 0;
                    byte[] bytes = new byte[count + offset];
                    buffer.position(0);
                    buffer.get(bytes, offset, count);
                    listener.accept(bytes, bytes.length);
                }
            }
            catch (Exception error) {
                readerEnded = true;
                outputFailed = true;
                Output output = pendingOutput;
                if (output != null) {
                    output.completion.completeExceptionally(error);
                }
                if (open) {
                    failure.accept(error.toString());
                }
            }
            readerEnded = true;
        }

        /**
         * Queues a request with the API 25 call. Android reads {@code length} bytes from the start of the buffer and,
         * when the request completes, sets the buffer position to the number of bytes actually transferred.
         *
         * @param target The request.
         * @param buffer The buffer.
         * @param length The transfer length.
         * @return True when queued.
         */
        @SuppressWarnings("deprecation")
        private static boolean queueUntimed(UsbRequest target, ByteBuffer buffer, int length) {
            return target.queue(buffer, length);
        }

        /**
         * Waits for a completion with the API 25 call, which blocks until a completion or until the handle closes.
         *
         * @param connection The device handle.
         * @return The completed request, or null after the handle closed.
         */
        private static UsbRequest waitUntimed(UsbDeviceConnection connection) {
            return connection.requestWait();
        }

        /**
         * Writes one output report. Blocking and bounded: call from a worker, never the UI or input thread. An output
         * error disables further writes on this handle without closing input.
         *
         * @param report The report, starting with its report ID; zero for an unnumbered report.
         * @param numbered Whether the device uses report IDs; an unnumbered report is sent without its ID slot.
         * @throws IOException Output is unavailable, failed or timed out.
         */
        synchronized void write(byte[] report, boolean numbered) throws IOException {
            if (Thread.currentThread() == reader) {
                throw new IOException("HID output cannot run on its input reader");
            }
            if (!open || closed.get()) {
                throw new IOException("HID handle is closed");
            }
            if (outputFailed) {
                throw new IOException("HID output unavailable");
            }
            if (report == null || report.length == 0) {
                throw new IOException("Empty HID output report");
            }
            int reportId = numbered ? u(report[0]) : 0;
            byte[] wire = numbered ? report : Arrays.copyOfRange(report, 1, report.length);
            if (!interruptOutput) {
                int sent;
                synchronized (submissionLock) {
                    if (!open || closed.get()) {
                        throw new IOException("HID handle is closed");
                    }
                    try {
                        sent = conn.controlTransfer(0x21, 0x09, 0x0200 | reportId, intf.getId(), wire, wire.length, 300);
                    }
                    catch (RuntimeException error) {
                        outputFailed = true;
                        throw new IOException("HID SET_REPORT failed", error);
                    }
                }
                if (sent != wire.length) {
                    outputFailed = true;
                    throw new IOException("HID SET_REPORT incomplete");
                }
                if (!open) {
                    throw new IOException("HID output canceled");
                }
                return;
            }
            if (outputOnly) {
                writeOutputOnly(wire);
                return;
            }
            Output output = new Output(wire);
            try {
                synchronized (submissionLock) {
                    if (!open || closed.get()) {
                        throw new IOException("HID handle is closed");
                    }
                    pendingOutput = output;
                    boolean accepted = timedRequests()
                            ? outputRequest.queue(output.buffer)
                            : queueUntimed(outputRequest, output.buffer, output.length);
                    if (!accepted) {
                        throw new IOException("HID output queue failed");
                    }
                }
                if (output.completion.get(500, TimeUnit.MILLISECONDS) != wire.length) {
                    throw new IOException("HID output report incomplete");
                }
                if (!open) {
                    throw new IOException("HID output canceled");
                }
                pendingOutput = null;
            }
            catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
                disableOutput();
                throw new IOException("HID output interrupted", interrupted);
            }
            catch (ExecutionException | TimeoutException error) {
                disableOutput();
                throw new IOException("HID output did not complete", error);
            }
            catch (IOException | RuntimeException error) {
                disableOutput();
                throw error instanceof IOException ? (IOException) error : new IOException(error);
            }
        }

        /**
         * Writes one interrupt OUT report of an output-only handle with a bounded synchronous transfer, which needs no
         * reader to complete. A failure disables further writes until {@link #resetOutput()}.
         *
         * @param wire The wire bytes.
         * @throws IOException The handle is closed, or the transfer failed or was incomplete.
         */
        private void writeOutputOnly(byte[] wire) throws IOException {
            int sent;
            synchronized (submissionLock) {
                if (!open || closed.get()) {
                    throw new IOException("HID handle is closed");
                }
                try {
                    sent = conn.bulkTransfer(outputEndpoint, wire, 0, wire.length, OUTPUT_ONLY_TIMEOUT_MS);
                }
                catch (RuntimeException error) {
                    outputFailed = true;
                    throw new IOException("HID interrupt OUT failed", error);
                }
            }
            if (sent != wire.length) {
                outputFailed = true;
                throw new IOException("HID interrupt OUT incomplete: " + sent + " of " + wire.length + " bytes");
            }
            if (!open) {
                throw new IOException("HID output canceled");
            }
        }

        /**
         * Re-arms output after a failure, so a caller can retry on its own backoff without reopening input. An
         * interrupt OUT channel gets a fresh request; the failed one is retired, never reused. An output-only handle
         * only allows its synchronous writes again. Blocking: call from the output worker.
         *
         * @return True when output may be written again; false when the handle is closed, its reader ended or its OUT
         *         endpoint can never be used.
         */
        synchronized boolean resetOutput() {
            synchronized (submissionLock) {
                if (!open || closed.get() || readerEnded || outputUnavailable) {
                    return false;
                }
                if (!outputFailed) {
                    return true;
                }
                if (interruptOutput && !outputOnly) {

                    UsbRequest fresh = new UsbRequest();
                    if (!fresh.initialize(conn, outputEndpoint)) {
                        return false;
                    }
                    pendingOutput = null;
                    retiredOutputs.add(outputRequest);
                    outputRequest = fresh;
                }
                outputFailed = false;
                return true;
            }
        }

        /** Disables output after a failure without reusing the canceled request. */
        private void disableOutput() {
            outputFailed = true;
            // Never reuse a canceled request: a late completion can still reach requestWait. Its buffer stays
            // strongly referenced until this handle is closed.
            try {
                outputRequest.cancel();
            }
            catch (Exception ignored) {
                // Already completed or closed.
            }
        }

        @Override
        public void close() {
            if (!closed.compareAndSet(false, true)) {
                return;
            }
            synchronized (submissionLock) {
                open = false;
                Output output = pendingOutput;
                if (output != null) {
                    output.completion.completeExceptionally(new IOException("HID handle closed"));
                }
                try {
                    outputRequest.cancel();
                }
                catch (Exception ignored) {
                    // Not queued.
                }
            }
            try {
                request.cancel();
            }
            catch (Exception ignored) {
                // Not queued.
            }
            // A control transfer may already be running. Do not close its descriptor underneath it.
            synchronized (this) {
                conn.close();
            }
            // Never joined on the UI thread: closing unblocks the API 25 untimed wait.
            if (reader != null && Thread.currentThread() != reader) {
                try {
                    reader.join(500);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }
            try {
                request.close();
            }
            catch (Exception ignored) {
                // Already closed.
            }
            try {
                outputRequest.close();
            }
            catch (Exception ignored) {
                // Already closed.
            }
            for (UsbRequest retired : retiredOutputs) {
                try {
                    retired.cancel();
                    retired.close();
                }
                catch (Exception ignored) {
                    // Already closed.
                }
            }
            retiredOutputs.clear();
            pendingOutput = null;
        }
    }

    /**
     * Descriptor-selected raw bulk or interrupt endpoints of one claimed interface: an optional IN reader and an
     * optional OUT endpoint, each transfer bounded.
     */
    static final class Raw implements AutoCloseable {
        /** The device handle. */
        private final UsbDeviceConnection conn;
        /** The claimed interface. */
        private UsbInterface intf;
        /** The IN endpoint, or null. */
        private UsbEndpoint in;
        /** The OUT endpoint, or null. */
        private UsbEndpoint out;
        /** Whether the handle is open. */
        private volatile boolean open = true;
        /** The reader thread, or null. */
        private Thread reader;

        /**
         * Opens raw endpoints of an interface.
         *
         * @param manager Android's USB manager.
         * @param port The interface.
         * @param alternate The alternate setting.
         * @param inAddress The IN endpoint address, or -1.
         * @param outAddress The OUT endpoint address, or -1.
         * @throws IOException The interface could not be opened; nothing stays open.
         */
        Raw(UsbManager manager, Port port, int alternate, int inAddress, int outAddress) throws IOException {
            if (!manager.hasPermission(port.device)) {
                throw new IOException("USB permission missing");
            }
            conn = manager.openDevice(port.device);
            if (conn == null) {
                throw new IOException("USB device could not be opened");
            }
            try {
                intf = byId(port.device, port.controlId, alternate);
                if (!conn.claimInterface(intf, true)) {
                    throw new IOException("Raw interface busy");
                }
                if (alternate != 0 && !conn.setInterface(intf)) {
                    throw new IOException("Raw alternate setting failed");
                }
                for (int n = 0; n < intf.getEndpointCount(); n++) {
                    UsbEndpoint endpoint = intf.getEndpoint(n);
                    if (endpoint.getAddress() == inAddress && endpoint.getDirection() == UsbConstants.USB_DIR_IN) {
                        in = endpoint;
                    }
                    else if (endpoint.getAddress() == outAddress && endpoint.getDirection() == UsbConstants.USB_DIR_OUT) {
                        out = endpoint;
                    }
                }
                if ((inAddress >= 0 && in == null) || (outAddress >= 0 && out == null)) {
                    throw new IOException("Raw endpoints missing");
                }
            }
            catch (Exception error) {
                close();
                throw error instanceof IOException ? (IOException) error : new IOException(error);
            }
        }

        /**
         * Starts the IN reader when the channel has an IN endpoint.
         *
         * @param callback Receives incoming bytes.
         * @param failure Receives a reader failure while open.
         */
        void start(Bytes callback, Failure failure) {
            if (in == null) {
                return;
            }
            reader = new Thread(() -> {
                byte[] buffer = new byte[Math.max(64, in.getMaxPacketSize())];
                ReadErrors errors = new ReadErrors();
                try {
                    while (open) {
                        long started = System.nanoTime();
                        int count = conn.bulkTransfer(in, buffer, buffer.length, READ_TIMEOUT_MS);
                        if (count > 0) {
                            errors.reset();
                            callback.accept(buffer, count);
                        }
                        else if (open && errors.failed(count, System.nanoTime() - started)) {
                            throw new IOException("Raw read failed " + ReadErrors.MAX_CONSECUTIVE + " times in a row");
                        }
                    }
                }
                catch (Exception error) {
                    if (open) {
                        failure.accept(error.toString());
                    }
                }
            }, "AndroidController-Raw-" + intf.getId());
            reader.start();
        }

        /**
         * Writes bytes to the OUT endpoint.
         *
         * @param bytes The bytes.
         * @throws IOException The channel has no OUT endpoint, is closed, or the transfer failed.
         */
        synchronized void write(byte[] bytes) throws IOException {
            if (!open || out == null) {
                throw new IOException("Raw output unavailable");
            }
            int sent = conn.bulkTransfer(out, bytes, bytes.length, 1000);
            if (sent != bytes.length) {
                throw new IOException("Raw write incomplete: " + sent + "/" + bytes.length);
            }
        }

        @Override
        public void close() {
            open = false;
            try {
                if (intf != null) {
                    conn.releaseInterface(intf);
                }
            }
            catch (Exception ignored) {
                // The device may already be gone.
            }
            synchronized (this) {
                conn.close();
            }
            if (reader != null && Thread.currentThread() != reader) {
                try {
                    reader.join(500);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }
        }
    }

    /**
     * Bounded control transfers on one claimed interface. A payload is an eight-byte setup packet followed by the OUT
     * data; an IN transfer returns the bytes the device sent.
     */
    static final class Control implements AutoCloseable {
        /** The setup packet length. */
        static final int SETUP_LENGTH = 8;
        /** The timeout of one control transfer in milliseconds. */
        static final int TIMEOUT_MS = 500;

        /** The device handle. */
        private final UsbDeviceConnection conn;
        /** The claimed interface. */
        private UsbInterface intf;

        /**
         * Claims an interface for control transfers.
         *
         * @param manager Android's USB manager.
         * @param port The interface.
         * @throws IOException The interface could not be claimed; nothing stays open.
         */
        Control(UsbManager manager, Port port) throws IOException {
            if (!manager.hasPermission(port.device)) {
                throw new IOException("USB permission missing");
            }
            conn = manager.openDevice(port.device);
            if (conn == null) {
                throw new IOException("USB device could not be opened");
            }
            try {
                intf = byId(port.device, port.controlId);
                if (!conn.claimInterface(intf, true)) {
                    throw new IOException("Control interface busy");
                }
            }
            catch (Exception error) {
                close();
                throw error instanceof IOException ? (IOException) error : new IOException(error);
            }
        }

        /**
         * Runs one control transfer.
         *
         * @param payload The setup packet (request type, request, little-endian value, index and length), then the OUT
         *                data.
         * @return The bytes an IN transfer returned, or an empty array for an OUT transfer.
         * @throws IOException The payload is malformed or the transfer failed.
         */
        synchronized byte[] transfer(byte[] payload) throws IOException {
            if (payload == null || payload.length < SETUP_LENGTH) {
                throw new IOException("A control transfer needs its setup packet");
            }
            int type = u(payload[0]);
            int request = u(payload[1]);
            int value = u16(payload, 2);
            int index = u16(payload, 4);
            int length = u16(payload, 6);
            boolean in = (type & UsbConstants.USB_DIR_IN) != 0;
            byte[] buffer = in ? new byte[length] : Arrays.copyOfRange(payload, SETUP_LENGTH, payload.length);
            int count = conn.controlTransfer(type, request, value, index, buffer, buffer.length, TIMEOUT_MS);
            if (count < 0 || (!in && count != buffer.length)) {
                throw new IOException("Control transfer failed: " + count);
            }
            return in ? Arrays.copyOf(buffer, count) : new byte[0];
        }

        @Override
        public void close() {
            try {
                if (intf != null) {
                    conn.releaseInterface(intf);
                }
            }
            catch (Exception ignored) {
                // The device may already be gone.
            }
            synchronized (this) {
                conn.close();
            }
        }
    }
}
