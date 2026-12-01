package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;
import java.util.Map;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.ScheduledThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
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

    /**
     * The open HID handle of one Maimoller controller. The latest LED output report is kept until it was written: a
     * failed write is retried with the newest report on the output channel's own backoff, without touching input.
     * Closing leaves the LEDs dark before the handle closes: a pending blackout, such as Unity's final one, is written,
     * and when the last written report still lit any LED, for example because the Activity is torn down without
     * Unity's blackout, a blackout report is written instead.
     */
    static final class Connection extends ControllerConnection {
        /** The first delay before an output write is retried, in milliseconds. */
        static final long FIRST_OUTPUT_RETRY_MS = 250;
        /** The longest delay between output write retries, in milliseconds. */
        static final long MAX_OUTPUT_RETRY_MS = 4000;
        /** How long closing waits for a pending report to be written, in milliseconds. */
        static final long CLOSE_FLUSH_MS = 1000;

        /** The HID handle. */
        private final UsbIo.Hid hid;
        /** Whether the device uses report IDs. */
        private final boolean numbered;
        /** The output report ID used for LED frames, or -1 when the device accepts none. */
        private final int outputReportId;
        /** The declared payload size of the LED output report in bytes. */
        private final int outputPayload;
        /** The latest output report not written yet; a newer frame replaces it. */
        private final AtomicReference<byte[]> pendingOutput = new AtomicReference<>();
        /** Writes output reports off the Unity and UI threads; delayed retries are dropped when it shuts down. */
        private final ScheduledThreadPoolExecutor writer = new ScheduledThreadPoolExecutor(1);
        /** The delay of the next output retry. Writer thread. */
        private long retryDelay = FIRST_OUTPUT_RETRY_MS;
        /** The {@link System#nanoTime()} before which no write is retried after a failure, or zero. */
        private volatile long retryAt;
        /** Whether a write is scheduled and has not started yet. */
        private final AtomicBoolean flushScheduled = new AtomicBoolean();
        /** Whether the last output write failed. */
        private volatile boolean outputFailed;
        /** Whether an output report was delivered. */
        private volatile boolean outputDelivered;
        /** Whether the last written output report lit any LED, so closing must write a blackout. Writer thread. */
        private boolean lit;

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
            writer.setExecuteExistingDelayedTasksAfterShutdownPolicy(false);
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
            pendingOutput.set(sizeOutput(report, outputReportId, outputPayload));
            // After a failure a newer frame waits for the backoff instead of retrying at the frame rate.
            long wait = retryAt == 0 ? 0 : TimeUnit.NANOSECONDS.toMillis(retryAt - System.nanoTime());
            scheduleFlush(Math.max(0, wait));
            return true;
        }

        /**
         * Schedules a write of the pending report unless one is already scheduled or running.
         *
         * @param delay The delay in milliseconds.
         */
        private void scheduleFlush(long delay) {
            if (!flushScheduled.compareAndSet(false, true)) {
                return;
            }
            try {
                writer.schedule(this::flushOutput, delay, TimeUnit.MILLISECONDS);
            }
            catch (RejectedExecutionException closed) {
                flushScheduled.set(false);
            }
        }

        /** Writes the latest pending report and keeps it for a retry when the write fails. Writer thread. */
        private void flushOutput() {
            flushScheduled.set(false);
            byte[] report = pendingOutput.get();
            if (report == null) {
                return;
            }
            if (write(report)) {
                // A newer report submitted during the write stays pending and is written next.
                pendingOutput.compareAndSet(report, null);
                retryDelay = FIRST_OUTPUT_RETRY_MS;
                retryAt = 0;
                if (pendingOutput.get() != null) {
                    scheduleFlush(0);
                }
                return;
            }
            long delay = retryDelay;
            retryDelay = Math.min(MAX_OUTPUT_RETRY_MS, retryDelay * 2);
            retryAt = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(delay);
            scheduleFlush(delay);
        }

        /**
         * Writes one report, re-arming the handle's output channel after an earlier failure. Writer thread.
         *
         * @param report The sized report.
         * @return True when the report was written.
         */
        private boolean write(byte[] report) {
            try {
                if (outputFailed && !hid.resetOutput()) {
                    return false;
                }
                hid.write(report, numbered);
                outputFailed = false;
                outputDelivered = true;
                lit = !dark(report);
                return true;
            }
            catch (IOException | RuntimeException error) {
                // A failed LED write leaves input running.
                outputFailed = true;
                return false;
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

        /**
         * Returns whether a sized output report leaves every LED dark: every RGB channel and the cabinet brightness are
         * zero.
         *
         * @param report The sized report; byte 0 is the report ID.
         * @return True when every payload byte is zero.
         */
        private static boolean dark(byte[] report) {
            for (int i = 1; i < report.length; i++) {
                if (report[i] != 0) {
                    return false;
                }
            }
            return true;
        }

        /**
         * Leaves the LEDs dark before the handle closes. A pending blackout is written; a lit pending report is
         * skipped, since it would be blacked out at once. Writer thread.
         */
        private void writeFinalBlackout() {
            byte[] report = pendingOutput.getAndSet(null);
            if (report != null && dark(report)) {
                write(report);
            }
            if (lit) {
                write(sizeOutput(new byte[1], outputReportId, outputPayload));
            }
        }

        @Override
        void close() {
            if (!writer.isShutdown()) {
                try {
                    writer.execute(this::writeFinalBlackout);
                }
                catch (RejectedExecutionException alreadyClosed) {
                    // Closed concurrently.
                }
                writer.shutdown();
                try {
                    if (!writer.awaitTermination(CLOSE_FLUSH_MS, TimeUnit.MILLISECONDS)) {
                        writer.shutdownNow();
                    }
                }
                catch (InterruptedException interrupted) {
                    writer.shutdownNow();
                    Thread.currentThread().interrupt();
                }
            }
            hid.close();
        }
    }
}
