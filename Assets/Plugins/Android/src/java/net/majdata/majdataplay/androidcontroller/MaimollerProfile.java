package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicReference;

/**
 * The Maimoller (Dao) controller. Java only transports raw HID reports: Unity decodes input and encodes output with
 * the same {@code DaoProtocol} codec the Windows HidSharp device uses. Every input report is normalized so that byte 0
 * holds the report ID, zero for an unnumbered report, as HidSharp delivers it.
 */
final class MaimollerProfile extends ControllerProfile {
    /** The profile identifier. */
    static final String ID = "maimoller";
    /** The default Dao vendor ID. */
    static final int VENDOR_ID = 0x0E8F;
    /** The default Dao product ID. */
    static final int PRODUCT_ID = 0x1224;
    /** The shortest compatible input report payload, excluding the report-ID byte. */
    static final int MIN_INPUT_PAYLOAD = 7;
    /** The shortest compatible output report payload, excluding the report-ID byte. */
    static final int MIN_OUTPUT_PAYLOAD = 25;

    @Override
    String id() {
        return ID;
    }

    @Override
    boolean candidate(UsbDeviceDescriptor descriptor) {
        return descriptor.vendorId == VENDOR_ID && descriptor.productId == PRODUCT_ID;
    }

    @Override
    ControllerMatch match(UsbDeviceDescriptor descriptor) {
        if (!candidate(descriptor)) {
            return ControllerMatch.NONE;
        }
        if (!descriptor.permitted) {
            // HID report descriptors are only readable with the USB permission.
            return ControllerMatch.PERMISSION;
        }
        InterfaceDescriptor found = null;
        for (InterfaceDescriptor candidate : descriptor.interfaces) {
            if (!compatible(candidate)) {
                continue;
            }
            if (found != null) {
                return ControllerMatch.AMBIGUITY;
            }
            found = candidate;
        }
        if (found == null) {
            return ControllerMatch.NONE;
        }
        return ControllerMatch.of(new ControllerBinding(ID, descriptor).with(ControllerBinding.ROLE_RAW_HID, found));
    }

    /**
     * Returns whether a HID interface carries Dao input reports: an interrupt IN endpoint and an input report with at
     * least {@link #MIN_INPUT_PAYLOAD} payload bytes. Output reports are optional, as for the standalone device.
     *
     * @param descriptor The interface.
     * @return True for a compatible interface.
     */
    static boolean compatible(InterfaceDescriptor descriptor) {
        if (!descriptor.isHid() || descriptor.hidReports == null) {
            return false;
        }
        if (descriptor.endpoint(EndpointDescriptor.TYPE_INTERRUPT, true) == null) {
            return false;
        }
        for (int size : descriptor.hidReports.inputSizes.values()) {
            if (size >= MIN_INPUT_PAYLOAD) {
                return true;
            }
        }
        return false;
    }

    /**
     * Returns whether a HID interface accepts Dao output reports.
     *
     * @param descriptor The interface.
     * @return True when an output report has at least {@link #MIN_OUTPUT_PAYLOAD} payload bytes.
     */
    static boolean acceptsOutput(InterfaceDescriptor descriptor) {
        if (descriptor.hidReports == null) {
            return false;
        }
        for (Map.Entry<Integer, Integer> entry : descriptor.hidReports.outputSizes.entrySet()) {
            if (entry.getValue() >= MIN_OUTPUT_PAYLOAD) {
                return true;
            }
        }
        return false;
    }

    /**
     * Returns the ID of the first output report that can carry a Dao LED frame.
     *
     * @param descriptor The interface.
     * @return The report ID (zero when unnumbered), or -1 when no output report has {@link #MIN_OUTPUT_PAYLOAD} bytes.
     */
    static int outputReportId(InterfaceDescriptor descriptor) {
        if (descriptor.hidReports == null) {
            return -1;
        }
        int selected = -1;
        for (Map.Entry<Integer, Integer> entry : descriptor.hidReports.outputSizes.entrySet()) {
            if (entry.getValue() >= MIN_OUTPUT_PAYLOAD && (selected < 0 || entry.getKey() < selected)) {
                selected = entry.getKey();
            }
        }
        return selected;
    }

    /**
     * Sizes an output report encoded by Unity to the descriptor, like the standalone HID path does: the report-ID slot
     * receives the descriptor's output report ID, the payload is truncated or zero-padded to the declared size.
     *
     * @param report The encoded report; byte 0 is the report-ID slot.
     * @param reportId The descriptor's output report ID, zero when unnumbered.
     * @param payload The declared payload size in bytes.
     * @return A new report of {@code payload + 1} bytes.
     */
    static byte[] sizeOutput(byte[] report, int reportId, int payload) {
        byte[] sized = new byte[payload + 1];
        sized[0] = (byte) reportId;
        System.arraycopy(report, 1, sized, 1, Math.min(payload, report.length - 1));
        return sized;
    }

    @Override
    ControllerConnection open(ControllerBinding binding, UsbTransports transports, ControllerSink sink)
            throws IOException {
        InterfaceDescriptor hidInterface = binding.role(ControllerBinding.ROLE_RAW_HID);
        boolean numbered = hidInterface.hidReports.numbered;
        UsbIo.Hid hid = new UsbIo.Hid(transports.manager, transports.port(hidInterface, "dao"),
                !numbered, sink::hidReport, sink::inputFailed);
        int reportId = outputReportId(hidInterface);
        int payload = reportId < 0 ? 0 : hidInterface.hidReports.outputSizes.get(reportId);
        return new Connection(hid, numbered, reportId, payload);
    }

    /** The open HID handle of one Maimoller controller. */
    private static final class Connection extends ControllerConnection {
        /** The HID handle. */
        private final UsbIo.Hid hid;
        /** Whether the device uses report IDs. */
        private final boolean numbered;
        /** The output report ID used for LED frames, or -1 when the device accepts none. */
        private final int outputReportId;
        /** The declared payload size of the LED output report in bytes. */
        private final int outputPayload;
        /** The latest output report waiting for the writer; superseded frames are dropped. */
        private final AtomicReference<byte[]> pendingOutput = new AtomicReference<>();
        /** Writes output reports off the Unity and UI threads. */
        private final ExecutorService writer = Executors.newSingleThreadExecutor();
        /** Whether the last output write failed. */
        private volatile boolean outputFailed;
        /** Whether an output report was delivered. */
        private volatile boolean outputDelivered;

        /**
         * Creates the connection.
         *
         * @param hid The open HID handle.
         * @param numbered Whether the device uses report IDs.
         * @param outputReportId The LED output report ID, or -1 when the device accepts no LED output.
         * @param outputPayload The declared payload size of the LED output report in bytes.
         */
        Connection(UsbIo.Hid hid, boolean numbered, int outputReportId, int outputPayload) {
            this.hid = hid;
            this.numbered = numbered;
            this.outputReportId = outputReportId;
            this.outputPayload = outputPayload;
        }

        @Override
        boolean touchStream() {
            return false;
        }

        @Override
        boolean buttonStream() {
            return false;
        }

        @Override
        boolean hidOutput(byte[] report) {
            if (outputReportId < 0 || report == null || report.length == 0 || writer.isShutdown()) {
                return false;
            }
            if (pendingOutput.getAndSet(sizeOutput(report, outputReportId, outputPayload)) == null) {
                writer.execute(this::flushOutput);
            }
            return true;
        }

        /** Writes the latest pending output report. Writer thread. */
        private void flushOutput() {
            byte[] report = pendingOutput.getAndSet(null);
            if (report == null) {
                return;
            }
            try {
                hid.write(report, numbered);
                outputFailed = false;
                outputDelivered = true;
            }
            catch (IOException | RuntimeException error) {
                // A failed LED write leaves input running.
                outputFailed = true;
            }
        }

        @Override
        boolean lightsConnected() {
            return outputDelivered && !outputFailed;
        }

        @Override
        boolean lightsFailed() {
            return outputFailed;
        }

        @Override
        void close() {
            writer.shutdownNow();
            hid.close();
        }
    }
}
