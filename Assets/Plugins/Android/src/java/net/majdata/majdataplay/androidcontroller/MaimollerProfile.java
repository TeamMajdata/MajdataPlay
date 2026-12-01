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

    @Override
    ControllerConnection open(ControllerBinding binding, UsbTransports transports, ControllerSink sink)
            throws IOException {
        InterfaceDescriptor hidInterface = binding.role(ControllerBinding.ROLE_RAW_HID);
        boolean numbered = hidInterface.hidReports.numbered;
        UsbIo.Hid hid = new UsbIo.Hid(transports.manager, transports.port(hidInterface, "dao"),
                !numbered, sink::hidReport, sink::inputFailed);
        return new Connection(hid, numbered, acceptsOutput(hidInterface));
    }

    /** The open HID handle of one Maimoller controller. */
    private static final class Connection extends ControllerConnection {
        /** The HID handle. */
        private final UsbIo.Hid hid;
        /** Whether the device uses report IDs. */
        private final boolean numbered;
        /** Whether the device accepts LED output reports. */
        private final boolean output;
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
         * @param output Whether the device accepts LED output reports.
         */
        Connection(UsbIo.Hid hid, boolean numbered, boolean output) {
            this.hid = hid;
            this.numbered = numbered;
            this.output = output;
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
            if (!output || report == null || report.length == 0 || writer.isShutdown()) {
                return false;
            }
            if (pendingOutput.getAndSet(report.clone()) == null) {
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
