package net.majdata.majdataplay.androidcontroller;

import android.app.Activity;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.hardware.input.InputManager;
import android.hardware.usb.UsbDevice;
import android.hardware.usb.UsbManager;
import android.os.Build;
import android.os.Handler;
import android.os.SystemClock;
import android.util.Log;
import android.view.InputDevice;
import android.view.KeyEvent;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicLong;

/**
 * The Activity-owned generic USB byte transport of the Android controller feature. It exists only while the feature
 * is enabled: it registers its USB receiver on creation and unregisters it on {@link #destroy()}. It knows no
 * controller: Unity's candidate rules decide which devices are enumerated and asked for the permission, Unity selects
 * a controller from the published descriptor catalogue, and Java executes the open plan Unity returns. Java owns the
 * handles, the permission requests, the synchronous routing of the controller keyboard, and the ordered shutdown that
 * runs the prearmed terminal steps before a handle is released.
 */
final class UsbControllerHost implements InputManager.InputDeviceListener {
    /** The log tag. */
    private static final String TAG = "AndroidControllerUsb";
    /** Logs the diagnostic line of every forced HID report probe. */
    private static final UsbIo.ProbeLog PROBE_LOG = message -> Log.i(TAG, message);
    /** The permission reply extra that carries the request token of {@link UsbRecovery.PermissionRequests}. */
    private static final String EXTRA_PERMISSION_TOKEN = "net.majdata.majdataplay.androidcontroller.PERMISSION_TOKEN";
    /** {@code Context.RECEIVER_NOT_EXPORTED} (API 33), which compileSdk 30 does not declare. */
    private static final int RECEIVER_NOT_EXPORTED = 0x00000004;
    /** {@code PendingIntent.FLAG_MUTABLE} (API 31), which compileSdk 30 does not declare. */
    private static final int PENDING_INTENT_FLAG_MUTABLE = 0x02000000;
    /** The selection action that waits. */
    static final int ACTION_WAIT = 0;
    /** The selection action of attached but unsupported candidates. */
    static final int ACTION_UNSUPPORTED = 1;
    /** The selection action of an ambiguous controller. */
    static final int ACTION_AMBIGUOUS = 2;
    /** The selection action that requests the USB permission. */
    static final int ACTION_REQUEST_PERMISSION = 3;
    /** The selection action that opens a controller with a plan. */
    static final int ACTION_OPEN = 4;
    /** The submission kind that writes a payload to a channel's output. */
    static final int SUBMIT_WRITE = 1;
    /** The submission kind that opens a new handle of an optional output channel. */
    static final int SUBMIT_OPEN = 2;
    /** The submission kind that renews the latest frame of a channel whose frames expire. */
    static final int SUBMIT_RENEW = 3;
    /**
     * The submission kind with which the managed worker of an acknowledged channel declares that every reply it waited
     * for arrived, so a terminal action need not fence the reply of its latest command.
     */
    static final int SUBMIT_SETTLED = 4;
    /**
     * The submission kind that writes a latest frame which expires by the game's renewal time: the payload is the
     * game's 64-bit little-endian renewal uptime of the frame, then the frame bytes.
     */
    static final int SUBMIT_FRAME = 5;
    /**
     * The submission kind that writes an acknowledged command whose reply is known: the payload is the length of the
     * expected reply as one unsigned byte, the expected reply, then the command bytes. Only that exact reply completes
     * the command before terminal steps.
     */
    static final int SUBMIT_COMMAND = 6;
    /** The longest wait for terminal steps beyond their own deadlines, in milliseconds. */
    private static final long TERMINAL_MARGIN_MS = 1000;
    /** The ownership of attached devices across every host of the process. */
    private static final UsbDeviceOwnership OWNERSHIP = UsbDeviceOwnership.PROCESS;

    /** The source of binding generations; process-wide, so a replacement host never reuses one. */
    private static final AtomicLong NEXT_BINDING = new AtomicLong();
    /** The source of handle incarnations; process-wide, so a reopened channel never reuses one. */
    private static final AtomicLong NEXT_HANDLE = new AtomicLong();

    /** The owning Activity. */
    private final Activity activity;
    /** The UI thread handler. */
    private final Handler main;
    /** Android's USB manager. */
    private final UsbManager usb;
    /** Android's input manager, for the controller keyboard. */
    private final InputManager inputManager;
    /** Everything Unity drains with {@code pollUsb()}. */
    private final UsbBatchQueue queue = new UsbBatchQueue();
    /** The published descriptor catalogue. */
    private final UsbCatalogue catalogue = new UsbCatalogue();
    /** The dashboard diagnostics Unity publishes. */
    private final DashboardDiagnostics diagnostics = new DashboardDiagnostics(queue::binding, queue::status);
    /** Enumerates and opens off the UI thread. */
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    /** The backoff for reopening after an input failure. */
    private final UsbRecovery.InputRetry inputRetry = new UsbRecovery.InputRetry();
    /** USB permission requests per attachment. */
    private final UsbRecovery.PermissionRequests permissions = new UsbRecovery.PermissionRequests();
    /** Whether input reaches the game: the Activity is resumed and its window has focus. UI thread. */
    private final UsbRecovery.Foreground foreground = new UsbRecovery.Foreground();
    /** The package-scoped permission reply action. */
    private final String permissionAction;
    /** Devices whose permission the user denied during their attachment. */
    private final Set<String> denied = Collections.synchronizedSet(new HashSet<>());
    /** The full descriptors read with the permission, by attachment token; I/O thread. */
    private final UsbDescriptorProbes probes = new UsbDescriptorProbes();
    /** The owner with which this host's descriptor probes claim a device. */
    private final Object prober = new Object();
    /** Enumerates again when an incomplete descriptor probe is due. UI thread. */
    private final Runnable probeRefresh = this::probeAgain;
    /** Serializes binding changes across the UI, I/O, reader and Unity threads. */
    private final Object bindingLock = new Object();
    /** The attached devices by path, from the latest enumeration. */
    private volatile Map<String, UsbDevice> attached = Collections.emptyMap();
    /**
     * The current binding with its keyboard ownership and router, which is null when its plan routes no key; both are
     * published and retired together under {@link #bindingLock}.
     */
    private final UsbBindingSlot<Binding, UsbKeyboardOwnership<UsbDevice>> bindingSlot =
        new UsbBindingSlot<>(bindingLock);
    /** Whether the Activity is resumed. */
    private volatile boolean resumed;
    /** Whether {@link #destroy()} ran. */
    private volatile boolean destroyed;
    /** Whether a Unity text field has focus. */
    private volatile boolean textFocused;
    /** The scheduled input retry, or null. UI thread. */
    private Runnable pendingRetry;

    /** One executed open plan. */
    private final class Binding {
        /** The binding generation. */
        final long generation;
        /** The plan. */
        final UsbOpenPlan plan;
        /** The device path. */
        final String path;
        /** The device. */
        final UsbDevice device;
        /** The channels by slot. */
        final Map<Integer, Channel> channels = new ConcurrentHashMap<>();
        /**
         * The newest incarnation of each channel and the one before it, for the managed worker's lookups; retired
         * incarnations are removed, so their requests find no channel. Every incarnation is also announced in the
         * binding's batch records, so the managed device always learns the newest handle of a channel and replaces a
         * worker whose address was retired.
         */
        final Map<Long, Channel> handles = new ConcurrentHashMap<>();
        /** Whether the binding's teardown began; no channel of it opens from then on. */
        volatile boolean released;
        /** The ordered open under the device ownership, deferred while the host is paused. */
        final UsbBindingOpen opening;

        /**
         * Creates a binding.
         *
         * @param generation The binding generation.
         * @param plan The plan.
         * @param path The device path.
         * @param device The device.
         */
        Binding(long generation, UsbOpenPlan plan, String path, UsbDevice device) {
            this.generation = generation;
            this.plan = plan;
            this.path = path;
            this.device = device;
            opening = new UsbBindingOpen(OWNERSHIP, path, this, new Opener(this));
        }
    }

    /** The host operations of one binding's open. */
    private final class Opener implements UsbBindingOpen.Host {
        /** The binding. */
        private final Binding next;

        /**
         * Creates the host operations of a binding's open.
         *
         * @param next The binding.
         */
        Opener(Binding next) {
            this.next = next;
        }

        @Override
        public boolean current() {
            return bindingSlot.binding() == next && !destroyed;
        }

        @Override
        public boolean resumed() {
            return resumed;
        }

        @Override
        public void later(Runnable task) {
            background(task);
        }

        @Override
        public boolean revalidate() {
            return UsbControllerHost.this.revalidate(next);
        }

        @Override
        public void open() {
            openChannels(next);
        }

        @Override
        public void fail(String message) {
            UsbControllerHost.this.fail(next, ControllerStatus.INPUT_ERROR, message);
            if (!next.released) {
                // The binding was no longer current, so its failure path did not run: it still releases its device.
                release(next);
            }
        }
    }


    /**
     * One channel of a binding and its current handle. Its handle lifecycle, including the permanent retirement of a
     * released binding, is {@link UsbChannelLifecycle}; this class supplies the Android transports.
     */
    private final class Channel extends UsbChannelLifecycle {
        /** The binding. */
        final Binding binding;
        /** The channel plan. */
        final UsbOpenPlan.Channel plan;
        /** The I/O records of an acknowledged channel, or null. */
        final UsbChannelIo replies;
        /** The open transport, or null. */
        private AutoCloseable transport;
        /** The CDC transport, or null. */
        private UsbIo.Cdc cdc;
        /** The output worker, or null. */
        private volatile UsbOutputWorker worker;

        /**
         * Creates a channel.
         *
         * @param binding The binding.
         * @param plan The channel plan.
         */
        Channel(Binding binding, UsbOpenPlan.Channel plan) {
            super(!plan.requiredInput);
            this.binding = binding;
            this.plan = plan;
            replies = plan.outputPolicy == UsbOpenPlan.OUTPUT_ACKNOWLEDGED ? new UsbChannelIo(plan.slot) : null;
        }

        @Override
        protected long nextHandle() {
            return NEXT_HANDLE.incrementAndGet();
        }

        @Override
        protected void addressable(long opened, long retiredHandle) {
            binding.handles.put(opened, this);
            if (retiredHandle != 0) {
                binding.handles.remove(retiredHandle);
            }
        }

        @Override
        protected boolean released() {
            return binding.released;
        }

        @Override
        protected boolean resumable() {
            return resumed && !destroyed && bindingSlot.binding() == binding;
        }

        /**
         * Opens the transport of the plan's kind, creates its output worker, announces the handle, then starts the
         * reader and writes the startup bytes. The output worker exists and the opened record is queued before any
         * reader starts, so no record of the handle precedes its opened record and the first submission after it is
         * accepted.
         *
         * @param h The handle incarnation.
         * @throws IOException The transport could not be opened.
         */
        @Override
        protected void openTransport(long h) throws IOException {
            UsbOpenPlan.Channel c = plan;
            UsbDevice device = binding.device;
            String name = binding.plan.profile + "#" + c.slot;
            UsbOutputWorker.Writer writer;
            Runnable startReader = () -> {
            };
            switch (c.kind) {
                case UsbOpenPlan.KIND_CDC_ACM: {
                    UsbIo.Cdc port = new UsbIo.Cdc(usb, new UsbIo.Port(device, c.interfaceId, false, name),
                            c.dataInterface, c.in, c.out,
                            new UsbIo.LineSettings(c.baud, c.dataBits, c.stopBits, c.parity, c.dtr, c.rts));
                    transport = port;
                    cdc = port;
                    startReader = () -> port.start((data, length) -> received(h, data, length),
                            message -> failed(h, message));
                    writer = writer(payload -> {
                        port.write(payload);
                        return null;
                    }, () -> true);
                    break;
                }
                case UsbOpenPlan.KIND_HID: {
                    // Claims the plan's exact alternate setting and endpoints; the reader starts only after the
                    // handle was announced, so a failed claim is never announced.
                    UsbIo.Hid hid = new UsbIo.Hid(usb, new UsbIo.Port(device, c.interfaceId, true, name),
                            new UsbIo.HidSelection(c.alternate, c.in, c.out, c.hidInputLength), !c.hidNumbered);
                    transport = hid;
                    // An output-only channel, such as a banner light whose interface's input the plan does not use,
                    // runs no reader: no input report reaches Unity and its output never depends on input.
                    startReader = hid.outputOnly() ? startReader : () -> {
                        try {
                            hid.start((data, length) -> queue.hidReport(binding.generation, c.slot, h,
                                    SystemClock.uptimeMillis(), data, length), message -> failed(h, message));
                        }
                        catch (IOException closed) {
                            failed(h, closed.getMessage());
                        }
                    };
                    writer = writer(payload -> {
                        hid.write(payload, c.hidNumbered);
                        return null;
                    }, hid::resetOutput);
                    break;
                }
                case UsbOpenPlan.KIND_RAW_BULK:
                case UsbOpenPlan.KIND_RAW_INTERRUPT: {
                    UsbIo.Raw raw = new UsbIo.Raw(usb, new UsbIo.Port(device, c.interfaceId, false, name), c.alternate,
                            c.in, c.out);
                    transport = raw;
                    startReader = () -> raw.start((data, length) -> received(h, data, length),
                            message -> failed(h, message));
                    writer = writer(payload -> {
                        raw.write(payload);
                        return null;
                    }, () -> true);
                    break;
                }
                default: {
                    UsbIo.Control control = new UsbIo.Control(usb, new UsbIo.Port(device, c.interfaceId, false, name));
                    transport = control;
                    writer = writer(control::transfer, () -> true);
                    break;
                }
            }
            if (c.outputPolicy != UsbOpenPlan.OUTPUT_NONE || c.kind == UsbOpenPlan.KIND_CONTROL) {
                int policy = c.outputPolicy == UsbOpenPlan.OUTPUT_LATEST_FRAME
                        ? UsbOutputWorker.LATEST_FRAME : UsbOutputWorker.ACKNOWLEDGED;
                // The worker's reply matching is bound to this handle, so bytes of a retired handle never fence or
                // confirm its terminal steps.
                worker = new UsbOutputWorker("AndroidController-Out-" + c.slot, policy, writer, listener(h),
                        replies == null ? null : replies.forHandle(h), c.retryFirstMs, c.retryMaxMs, c.pauseSteps,
                        c.closeSteps, c.frameLifetimeMs, c.refreshIntervalMs);

            }
            announce(h);
            // The reader runs before the startup bytes, so their first reply is never missed.
            startReader.run();
            if (cdc != null && c.startup.length > 0) {
                cdc.write(c.startup);
            }
        }

        /**
         * Accepts bytes a stream reader received: gameplay input goes to the batch, acknowledged replies to the
         * managed worker.
         *
         * @param h The handle incarnation of the reader.
         * @param data The reader's buffer.
         * @param length The number of valid bytes.
         */
        private void received(long h, byte[] data, int length) {
            long now = SystemClock.uptimeMillis();
            if (replies != null) {
                replies.data(h, now, data, 0, length);
            }
            else if (plan.batchInput()) {
                queue.stream(binding.generation, plan.slot, h, now, data, 0, length);
            }
        }

        /**
         * Handles a reader failure of a handle.
         *
         * @param h The handle incarnation.
         * @param message A diagnostic message.
         */
        private void failed(long h, String message) {
            channelFailed(this, h, message);
        }

        /**
         * Creates the output listener of a handle.
         *
         * @param h The handle incarnation.
         * @return The listener.
         */
        private UsbOutputWorker.Listener listener(long h) {
            return new UsbOutputWorker.Listener() {
                @Override
                public void completed(long operation, int status, byte[] returned) {
                    long now = SystemClock.uptimeMillis();
                    if (replies != null) {
                        replies.completed(h, now, operation, status, returned);
                    }
                    else {
                        queue.completed(binding.generation, plan.slot, h, now, operation, status, returned);
                    }
                }

                @Override
                public void terminal(boolean confirmed, String detail) {
                    if (confirmed) {
                        Log.i(TAG, "Slot " + plan.slot + ": " + detail);
                    }
                    else {
                        Log.w(TAG, "Slot " + plan.slot + " blackout unconfirmed: " + detail);
                    }
                }
            };
        }

        /**
         * Accepts one payload for the current handle.
         *
         * @param h The handle the payload was encoded for.
         * @param operation The operation.
         * @param payload The payload.
         * @return True when the output worker accepted it.
         */
        boolean submit(long h, long operation, byte[] payload) {
            // Never takes the channel lock, which a terminal action may hold for seconds.
            UsbOutputWorker output = worker;
            return h != 0 && h == handle && output != null && output.submit(operation, payload);
        }

        /**
         * Accepts one latest frame for the current handle that expires by the game's renewal time of the frame, so a
         * frame that was already old when Unity submitted it stays lit only for the rest of its lifetime.
         *
         * @param h The handle the frame was encoded for.
         * @param operation The operation.
         * @param payload The game's 64-bit little-endian renewal uptime, then the frame.
         * @return True when the output worker accepted it.
         */
        boolean submitFrame(long h, long operation, byte[] payload) {
            UsbOutputWorker output = worker;
            if (h == 0 || h != handle || output == null || payload == null || payload.length <= 8) {
                return false;
            }
            long ageMs = SystemClock.uptimeMillis() - UsbBatch.getLong(payload, 0);
            return output.submitFrame(operation, Arrays.copyOfRange(payload, 8, payload.length), ageMs);
        }

        /**
         * Accepts one acknowledged command for the current handle together with its exact expected reply, which alone
         * completes the command's reply before terminal steps.
         *
         * @param h The handle the command was encoded for.
         * @param operation The operation; the managed worker settles the command with it.
         * @param payload The reply length as one unsigned byte, the expected reply, then the command.
         * @return True when the output worker accepted it.
         */
        boolean submitCommand(long h, long operation, byte[] payload) {
            UsbOutputWorker output = worker;
            if (h == 0 || h != handle || output == null || payload == null || payload.length < 2) {
                return false;
            }
            int replyLength = payload[0] & 0xFF;
            if (replyLength == 0 || payload.length <= 1 + replyLength) {
                return false;
            }
            byte[] expected = Arrays.copyOfRange(payload, 1, 1 + replyLength);
            byte[] command = Arrays.copyOfRange(payload, 1 + replyLength, payload.length);
            return output.submitCommand(operation, command, expected);
        }

        /**
         * Renews the shown latest frame of the current handle without writing it.
         *
         * @param h The handle the renewal was made for.
         * @param payload The game's 64-bit little-endian renewal uptime.
         * @return True when the output worker renewed its frame.
         */
        boolean renew(long h, byte[] payload) {
            UsbOutputWorker output = worker;
            if (h == 0 || h != handle || output == null || payload == null || payload.length < 8) {
                return false;
            }
            return output.renew(SystemClock.uptimeMillis() - UsbBatch.getLong(payload, 0));
        }

        /**
         * Accepts the managed worker's declaration that every reply it waited for on the current handle arrived, up to
         * and including the command it names.
         *
         * @param h The handle the managed worker writes to.
         * @param operation The operation of the latest command the managed worker wrote to the handle; only the
         *                  outstanding command with this operation is settled.
         * @return True for the current handle of an acknowledged channel.
         */
        boolean settled(long h, long operation) {
            if (replies == null || h == 0 || h != handle) {
                return false;
            }
            replies.settled(h, operation);
            return true;
        }

        @Override
        protected boolean runSteps(boolean close) {
            UsbOutputWorker output = worker;
            if (output == null) {
                return false;
            }
            output.terminate(close, deadline(close ? plan.closeSteps : plan.pauseSteps));
            return true;
        }

        @Override
        protected void writeClosing() {
            if (cdc != null && plan.closing.length > 0) {
                try {
                    cdc.write(plan.closing);
                }
                catch (IOException | RuntimeException ignored) {
                    // The device may already be gone.
                }
            }
        }

        @Override
        protected boolean closesOnPause() {
            return replies != null;
        }

        @Override
        protected void resumeOutput() {
            UsbOutputWorker output = worker;
            if (output != null) {
                output.resume();
            }
        }

        @Override
        protected void openFailed(String context, IOException error) {
            Log.w(TAG, "Slot " + plan.slot + " " + context + ": " + error.getMessage());
        }

        /** Stops the output worker and releases the transport. */
        @Override
        protected void closeTransport() {
            if (worker != null) {
                worker.stop();
                worker = null;
            }
            AutoCloseable open = transport;
            transport = null;
            cdc = null;
            if (open != null) {
                try {
                    open.close();
                }
                catch (Exception ignored) {
                    // The device may already be gone.
                }
            }
        }

        /**
         * Records a lifecycle event for Unity's batch and, for an acknowledged channel, for its managed worker.
         *
         * @param kind The record kind.
         * @param h The handle incarnation.
         */
        @Override
        protected void record(int kind, long h) {
            long now = SystemClock.uptimeMillis();
            queue.lifecycle(binding.generation, kind, plan.slot, h, now);
            if (replies != null) {
                replies.event(kind, h, now);
            }
        }
    }

    /** Writes one payload; blocking. */
    private interface Transfer {
        /**
         * Writes a payload.
         *
         * @param payload The payload.
         * @return Bytes returned by the transfer, or null.
         * @throws IOException The transfer failed.
         */
        byte[] run(byte[] payload) throws IOException;
    }

    /** Re-arms output. */
    private interface Rearm {
        /**
         * Re-arms output.
         *
         * @return False when output can never succeed again on the handle.
         */
        boolean run();
    }

    /**
     * Adapts a transfer and a re-arm action to an output writer.
     *
     * @param transfer The transfer.
     * @param rearm The re-arm action.
     * @return The writer.
     */
    private static UsbOutputWorker.Writer writer(Transfer transfer, Rearm rearm) {
        return new UsbOutputWorker.Writer() {
            @Override
            public byte[] write(byte[] payload) throws IOException {
                return transfer.run(payload);
            }

            @Override
            public boolean rearm() {
                return rearm.run();
            }
        };
    }

    /**
     * Returns the longest wait of terminal steps.
     *
     * @param steps The steps.
     * @return The sum of their deadlines plus a margin, in milliseconds.
     */
    private static long deadline(List<UsbOpenPlan.Step> steps) {
        long total = TERMINAL_MARGIN_MS;
        for (UsbOpenPlan.Step step : steps) {
            total += Math.max(0, step.deadlineMs);
        }
        return total;
    }

    /** Receives USB attach, detach and permission broadcasts while the feature is enabled. */
    private final BroadcastReceiver receiver = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            String action = intent.getAction();
            UsbDevice device = intent.getParcelableExtra(UsbManager.EXTRA_DEVICE);
            String name = device == null ? null : device.getDeviceName();
            if (UsbManager.ACTION_USB_DEVICE_DETACHED.equals(action)) {
                detached(name);
            }
            else if (UsbManager.ACTION_USB_DEVICE_ATTACHED.equals(action)) {
                // Checked before the queued enumeration: an identical controller attached now presses no button and
                // releases every held one at once.
                recheckKeyboard();
                refresh();
            }
            else if (permissionAction.equals(action)) {
                permissionReplied(device, intent.getIntExtra(EXTRA_PERMISSION_TOKEN,
                        UsbRecovery.PermissionRequests.NO_REQUEST));
            }
        }
    };

    /**
     * Creates the host and registers its receivers. UI thread.
     *
     * @param activity The owning Activity.
     * @param main The UI thread handler.
     */
    UsbControllerHost(Activity activity, Handler main) {
        this.activity = activity;
        this.main = main;
        usb = (UsbManager) activity.getSystemService(Context.USB_SERVICE);
        inputManager = (InputManager) activity.getSystemService(Context.INPUT_SERVICE);
        permissionAction = activity.getPackageName() + ".ANDROID_CONTROLLER_USB_PERMISSION";
        queue.foreground(false);
        queue.status(ControllerStatus.WAITING_FOR_CONTROLLER);
        IntentFilter filter = new IntentFilter(permissionAction);
        filter.addAction(UsbManager.ACTION_USB_DEVICE_ATTACHED);
        filter.addAction(UsbManager.ACTION_USB_DEVICE_DETACHED);
        if (Build.VERSION.SDK_INT >= 33) {
            activity.registerReceiver(receiver, filter, RECEIVER_NOT_EXPORTED);
        }
        else {
            activity.registerReceiver(receiver, filter);
        }
        inputManager.registerInputDeviceListener(this, main);
    }

    /**
     * Returns the dashboard diagnostics of this host.
     *
     * @return The diagnostics the external dashboard observes.
     */
    DashboardInputSource diagnostics() {
        return diagnostics;
    }

    /**
     * Handles a USB permission reply. Only the reply to the outstanding request counts. UI thread.
     *
     * @param device The device the reply names, or null.
     * @param token The request token the reply carries.
     */
    private void permissionReplied(UsbDevice device, int token) {
        String answered = permissions.replied(device == null ? null : device.getDeviceName(), token);
        if (answered == null) {
            return;
        }
        UsbDevice target = device != null ? device : attached.get(answered);
        if (target != null && !usb.hasPermission(target)) {
            denied.add(answered);
        }
        refresh();
    }

    /**
     * Applies the Activity's resumed state: enumerates on resume and pauses output on pause. Input reaches the game
     * again only once the window has focus as well. UI thread.
     *
     * @param value Whether the Activity is resumed.
     */
    void resume(boolean value) {
        if (destroyed) {
            return;
        }
        resumed = value;
        queue.foreground(foreground.resumed(value));
        Binding current = bindingSlot.binding();
        if (value) {
            if (current != null) {
                // An open deferred while paused, also one whose parked claim was released meanwhile, runs now.
                current.opening.resume();
                // Each channel rechecks the resumed state and the binding under its lock, so a resume queued behind a
                // blocked pause and overtaken by a newer pause opens nothing.
                background(() -> {
                    for (Channel channel : current.channels.values()) {
                        channel.resume();
                    }
                });
            }
            refresh();
        }
        else {
            cancelRetry();
            clearKeys();
            if (current != null) {
                background(() -> {
                    for (Channel channel : current.channels.values()) {
                        channel.pause();
                    }
                });
            }
        }
    }

    /**
     * Applies the window focus: input is released while another window has focus. UI thread.
     *
     * @param value Whether the Activity window has focus.
     */
    void focus(boolean value) {
        if (destroyed) {
            return;
        }
        if (!value) {
            clearKeys();
        }
        queue.foreground(foreground.focused(value));
    }

    /**
     * Records whether a Unity text field has focus; held controller keys are released for the game meanwhile.
     *
     * @param value Whether a text field has focus.
     */
    void textInputFocused(boolean value) {
        textFocused = value;
        UsbKeyboardOwnership<UsbDevice> owner = bindingSlot.keyboard();
        if (!value || owner == null) {
            return;
        }
        KeyboardState router = owner.router();
        synchronized (router) {
            int before = router.mask();
            router.muteHeld();
            int released = before & ~router.mask();
            long now = SystemClock.uptimeMillis();
            for (int slot = 0; slot < 32; slot++) {
                if ((released & (1 << slot)) != 0) {
                    queue.keyMuted(slot, now);
                }
            }
        }
    }

    /**
     * Enumerates the attached candidates off the UI thread and publishes a new catalogue revision. Full descriptors
     * are read only for permitted candidates and kept for the attachment once complete; an incomplete read, such as a
     * device that could not be opened right after the permission was granted, is published and read again on a
     * bounded backoff. A device a binding of any host owns is never opened for a probe: its latest descriptor is
     * published, or none before its first probe, and the probe runs once the binding released the device. A paused
     * host opens no device for a probe either, also not when a release wakes a parked probe: the probe runs from the
     * enumeration of the resume. A parked probe never arms the retry callback, so it never enumerates in a loop. The
     * open plan is rechecked against a fresh descriptor before anything opens.
     */
    void refresh() {
        if (destroyed) {
            return;
        }
        background(() -> {
            if (destroyed) {
                return;
            }
            UsbCandidateRules rules = AndroidControllerBridge.candidateRules();
            Map<String, UsbDevice> devices = new HashMap<>();
            List<UsbDeviceDescriptor> candidates = new ArrayList<>();
            try {
                for (UsbDevice device : usb.getDeviceList().values()) {
                    devices.put(device.getDeviceName(), device);
                }
                catalogue.retain(devices.keySet());
                Set<Long> probed = new HashSet<>();
                for (UsbDevice device : devices.values()) {
                    UsbDeviceDescriptor shallow = UsbIo.shallow(device);
                    // Devices no rule accepts are never opened.
                    if (!rules.candidate(shallow)) {
                        continue;
                    }
                    long attachment = catalogue.attachment(device.getDeviceName());
                    if (!usb.hasPermission(device)) {
                        candidates.add(shallow);
                        continue;
                    }
                    probed.add(attachment);
                    // Only an exact-device rule may let the probe claim a HID interface the kernel driver owns.
                    Set<Integer> forced = rules.forcedProbeInterfaces(shallow);
                    // A probe opens the device, so it runs only while this host is resumed and no binding of any
                    // host owns the device, also not one still running its terminal steps; a probe parked on the
                    // owner enumerates again on the release, one parked on the pause on the resume.
                    UsbDeviceDescriptor full = probes.probe(OWNERSHIP, device.getDeviceName(), prober, attachment,
                            SystemClock.uptimeMillis(), resumed, () -> UsbIo.describe(usb, device, forced, PROBE_LOG),
                            this::refresh);
                    if (full != null) {
                        candidates.add(full);
                    }
                }
                // The single callback always follows the earliest retry deadline of every incomplete probe still
                // attached, so a probe that settles never strands another one in its backoff.
                probes.retain(probed);
                long delay = probes.nextRetryDelay(SystemClock.uptimeMillis());
                main.post(() -> {
                    main.removeCallbacks(probeRefresh);
                    if (!destroyed && delay > 0) {
                        main.postDelayed(probeRefresh, delay);
                    }
                });
            }
            catch (RuntimeException error) {
                Log.w(TAG, "USB enumeration failed: " + error);
            }
            denied.retainAll(devices.keySet());
            attached = devices;
            long revision;
            synchronized (denied) {
                revision = catalogue.publish(candidates, new HashSet<>(denied), permissions.pendingDevice());
            }
            queue.catalogue(revision);
        });
    }

    /** Enumerates again for a descriptor probe that is due, while the feature runs. UI thread. */
    private void probeAgain() {
        if (!destroyed && AndroidControllerBridge.enabled()) {
            refresh();
        }
    }

    /**
     * Returns the descriptor snapshot of a catalogue revision.
     *
     * @param revision The revision.
     * @return The JSON, or null once superseded.
     */
    String descriptors(long revision) {
        return catalogue.snapshot(revision);
    }

    /**
     * Applies Unity's selection for a catalogue revision. The revision is checked now; the action runs on the UI
     * thread, which rechecks the attachment and permission. Any thread.
     *
     * @param revision The revision Unity selected from.
     * @param attachment The attachment token of the selected device, or zero.
     * @param action One of the {@code ACTION_*} constants.
     * @param planJson The open plan for {@link #ACTION_OPEN}, otherwise null or {@code {"status":n}}.
     * @return True when accepted for the current revision.
     */
    boolean select(long revision, long attachment, int action, String planJson) {
        if (destroyed || revision != catalogue.revision() || action < ACTION_WAIT || action > ACTION_OPEN) {
            return false;
        }
        UsbOpenPlan plan = null;
        int status = ControllerStatus.WAITING_FOR_CONTROLLER;
        try {
            if (action == ACTION_OPEN) {
                plan = UsbOpenPlan.parse(planJson);
                if (plan.attachment != attachment) {
                    return false;
                }
            }
            else if (planJson != null) {
                status = UsbJson.int32(UsbJson.parse(planJson), "status", status);
            }
        }
        catch (IllegalArgumentException malformed) {
            Log.w(TAG, "Rejected USB selection: " + malformed.getMessage());
            return false;
        }
        UsbOpenPlan accepted = plan;
        int selectionStatus = status;
        main.post(() -> applySelection(revision, attachment, action, accepted, selectionStatus));
        return true;
    }

    /**
     * Applies a selection on the UI thread. While a binding is connecting or connected, nothing else opens; an
     * unsupported selection that names the bound attachment, which Unity sends when the user's controller choices no
     * longer accept it, releases the binding with its close steps.
     *
     * @param revision The revision.
     * @param attachment The attachment token.
     * @param action The action.
     * @param plan The plan of {@link #ACTION_OPEN}, or null.
     * @param status The status of a selection without a binding.
     */
    private void applySelection(long revision, long attachment, int action, UsbOpenPlan plan, int status) {
        if (destroyed || !resumed || revision != catalogue.revision()) {
            return;
        }
        Binding current = bindingSlot.binding();
        if (current != null) {
            // Opening the bound attachment again comes from a managed consumer without a driver for its generation,
            // such as a new device instance: a new generation replays every opened record for it.
            if (action == ACTION_OPEN && current.plan.attachment == attachment) {
                rebind(current, plan);
            }
            else if (action == ACTION_UNSUPPORTED && current.plan.attachment == attachment) {
                unbind(current, status);
            }
            return;
        }
        String path = catalogue.path(attachment);
        UsbDevice device = path == null ? null : attached.get(path);
        switch (action) {
            case ACTION_REQUEST_PERMISSION:
                if (device != null && !denied.contains(path)) {
                    requestPermission(device);
                }
                queue.status(ControllerStatus.PERMISSION_REQUIRED);
                break;
            case ACTION_OPEN:
                if (device == null || !usb.hasPermission(device) || denied.contains(path)) {
                    refresh();
                    return;
                }
                connect(plan, path, device);
                break;
            default:
                queue.status(status);
                break;
        }
    }

    /**
     * Requests the USB permission of a device once per attachment. UI thread.
     *
     * @param device The device.
     */
    private void requestPermission(UsbDevice device) {
        if (!permissions.mayAsk(device.getDeviceName())) {
            return;
        }
        int token = permissions.asked(device.getDeviceName());
        int flags = PendingIntent.FLAG_UPDATE_CURRENT;
        if (Build.VERSION.SDK_INT >= 31) {
            // UsbManager adds the device and grant extras to the reply.
            flags |= PENDING_INTENT_FLAG_MUTABLE;
        }
        // The token binds the reply to this request of this attachment.
        Intent reply = new Intent(permissionAction).setPackage(activity.getPackageName())
                .putExtra(EXTRA_PERMISSION_TOKEN, token);
        usb.requestPermission(device, PendingIntent.getBroadcast(activity, token, reply, flags));
        // The catalogue now names the outstanding request, so Unity does not ask for another one.
        refresh();
    }

    /**
     * Starts a binding generation for a plan and opens its channels off the UI thread. UI thread.
     *
     * @param plan The plan.
     * @param path The device path.
     * @param device The device.
     */
    private void connect(UsbOpenPlan plan, String path, UsbDevice device) {
        cancelRetry();
        Binding next = new Binding(NEXT_BINDING.incrementAndGet(), plan, path, device);
        UsbKeyboardOwnership<UsbDevice> owner = plan.keyboardInterface >= 0 ? new UsbKeyboardOwnership<>(path,
                new KeyboardState(plan.keyCodes, plan.keySlots), this::liveDevices, UsbDevice::getVendorId,
                UsbDevice::getProductId, (key, down) -> queue.key(key, down, SystemClock.uptimeMillis())) : null;
        clearKeys();
        synchronized (bindingLock) {
            // The keyboard owner belongs to this binding: only the retirement of this binding removes it.
            bindingSlot.publish(next, owner);
            // Every batch of the generation names the plan that created it, also across a transient unbind.
            queue.bind(next.generation, plan.attachment, plan.planId);
            queue.status(ControllerStatus.CONNECTING);
        }
        background(next.opening::start);
    }

    /**
     * Replaces the binding of an attachment with a new generation for a new plan: the old channels close with their
     * close steps, then the plan opens again. UI thread.
     *
     * @param current The current binding.
     * @param plan The new plan.
     */
    private void rebind(Binding current, UsbOpenPlan plan) {
        synchronized (bindingLock) {
            if (!bindingSlot.retire(current)) {
                return;
            }
            queue.unbind();
        }
        Log.i(TAG, "Rebinding " + plan.profile + " for a new managed consumer");
        release(current);
        String path = catalogue.path(plan.attachment);
        UsbDevice device = path == null ? null : attached.get(path);
        if (device == null || !usb.hasPermission(device) || denied.contains(path)) {
            refresh();
            return;
        }
        connect(plan, path, device);
    }

    /**
     * Releases the binding Unity no longer supports, such as after the user chose another controller profile: the
     * channels close with their close steps, the status reports why, and the devices are enumerated again so that
     * Unity selects under its new choices. The device stays attached and permitted. UI thread.
     *
     * @param current The current binding.
     * @param status The controller status to report.
     */
    private void unbind(Binding current, int status) {
        cancelRetry();
        synchronized (bindingLock) {
            if (!bindingSlot.retire(current)) {
                return;
            }
            queue.unbind();
            queue.status(status);
        }
        Log.i(TAG, "Releasing " + current.plan.profile + ": Unity no longer selects it");
        release(current);
        refresh();
    }

    /**
     * Rechecks a plan against the device's current descriptor, which blocks while the descriptor is read, while the
     * binding owns its device through {@link UsbBindingOpen}. The descriptor is read under the same forced HID probe
     * policy as discovery, so a planned HID layout is checked against the device's current report descriptor; an
     * unreadable required layout fails like any transient open failure and is retried. A rejected plan ends the
     * binding, and a complete read that rejected it replaces the attachment's kept descriptor, so the retry's selection
     * plans for the changed layout, see {@link UsbDescriptorProbes#recheck}. An exception, such as a failed permission query, ends the binding through {@link UsbBindingOpen}, which
     * releases the device. I/O thread.
     *
     * @param next The binding.
     * @return True when the plan still fits the device.
     */
    private boolean revalidate(Binding next) {
        String invalid;
        if (usb.hasPermission(next.device)) {
            Set<Integer> forced = AndroidControllerBridge.candidateRules().forcedProbeInterfaces(
                    UsbIo.shallow(next.device));
            invalid = probes.recheck(next.plan, UsbIo.describe(usb, next.device, forced, PROBE_LOG), forced);
        }
        else {
            invalid = "the USB permission is missing";
        }
        if (invalid != null) {
            Log.w(TAG, "Rejected open plan of " + next.plan.profile + ": " + invalid);
            fail(next, ControllerStatus.INPUT_ERROR, invalid);
            return false;
        }
        return true;
    }

    /**
     * Opens the channels of a rechecked plan in order, while the binding owns its device through
     * {@link UsbBindingOpen}: that claim is parked while another binding of any host still owns the device, such as
     * the binding of a replaced Activity still running its terminal steps, and the open is deferred while this host is
     * paused, also when the pause arrived during the blocking recheck. A required input channel that fails rolls back
     * the channels opened so far; an optional output channel that fails only records its failure. I/O thread.
     *
     * @param next The binding.
     */
    private void openChannels(Binding next) {
        for (UsbOpenPlan.Channel planned : next.plan.channels) {
            if (bindingSlot.binding() != next || destroyed) {
                return;
            }
            Channel channel = new Channel(next, planned);
            next.channels.put(planned.slot, channel);
            try {
                channel.open();
            }
            catch (IOException error) {
                if (planned.requiredInput) {
                    fail(next, ControllerStatus.INPUT_ERROR, "slot " + planned.slot + ": " + error.getMessage());
                    return;
                }
                Log.w(TAG, "Optional slot " + planned.slot + " failed to open: " + error.getMessage());
            }
        }
        synchronized (bindingLock) {
            if (bindingSlot.binding() != next || destroyed) {
                return;
            }
            queue.status(ControllerStatus.CONNECTED);
        }
        Log.i(TAG, "Controller connected: " + next.plan.profile);
        main.post(inputRetry::reset);
    }

    /**
     * Handles a reader failure. A required input channel ends the binding and schedules a retry; an optional channel
     * only closes its own handle. Any thread.
     *
     * @param channel The channel.
     * @param h The handle incarnation of the failed reader.
     * @param message A diagnostic message.
     */
    private void channelFailed(Channel channel, long h, String message) {
        if (bindingSlot.binding() != channel.binding || channel.handle != h) {
            return;
        }
        if (channel.plan.requiredInput) {
            fail(channel.binding, ControllerStatus.RETRYING, "slot " + channel.plan.slot + ": " + message);
            return;
        }
        Log.w(TAG, "Optional slot " + channel.plan.slot + " failed: " + message);
        background(() -> channel.close(h, false, UsbBatch.KIND_FAILED));
    }

    /**
     * Ends a binding after a failure: releases the held state at once, closes its channels with their close steps
     * off the calling thread, and schedules a new selection on the backoff. Any thread.
     *
     * @param failed The binding.
     * @param status The status to report.
     * @param message A diagnostic message.
     */
    private void fail(Binding failed, int status, String message) {
        synchronized (bindingLock) {
            // A delayed failure of a replaced binding fails this check, so it never touches the replacement or its
            // keyboard owner.
            if (!bindingSlot.retire(failed)) {
                return;
            }
            queue.unbind();
            queue.status(status);
        }
        Log.w(TAG, "Controller input failed: " + message);
        release(failed);
        if (!destroyed) {
            main.post(this::scheduleRetry);
        }
    }

    /**
     * Retires a binding at once, so none of its channels opens again, also not from a reopen or resume that already
     * passed the host's checks, then closes every channel off the calling thread with the close steps. The binding owns
     * its device until every handle is closed: only then may a binding of any host open it, without a time limit. Any
     * thread.
     *
     * @param closing The binding.
     */
    private void release(Binding closing) {
        closing.released = true;
        Runnable close = () -> {
            try {
                closeAll(closing);
            }
            finally {
                // Resumes the parked claim of a replacement binding, also one of another host.
                OWNERSHIP.release(closing.path, closing);
            }
        };
        try {
            io.execute(close);
        }
        catch (RejectedExecutionException stopped) {
            // The executor stopped after a destroy; the handles still close, on a thread of their own.
            new Thread(close, "AndroidController-Release").start();
        }
    }

    /**
     * Retires every channel of a binding, newest first, closing it with the close steps, and wakes its managed
     * waiters. I/O thread.
     *
     * @param closing The binding.
     */
    private void closeAll(Binding closing) {
        List<Channel> channels = new ArrayList<>(closing.channels.values());
        for (int i = channels.size() - 1; i >= 0; i--) {
            Channel channel = channels.get(i);
            try {
                channel.retire();
            }
            catch (RuntimeException error) {
                Log.w(TAG, "Closing slot " + channel.plan.slot + " failed: " + error);
            }
            if (channel.replies != null) {
                channel.replies.close();
            }
        }
    }

    /**
     * Runs a task on the I/O thread unless the host was destroyed and its executor stopped.
     *
     * @param task The task.
     */
    private void background(Runnable task) {
        try {
            io.execute(task);
        }
        catch (RejectedExecutionException stopped) {
            // The host was destroyed; its handles are already closing.
        }
    }

    /** Schedules a new enumeration after a failure on the bounded backoff. UI thread. */
    private void scheduleRetry() {
        if (destroyed) {
            return;
        }
        cancelRetry();
        long delay = inputRetry.failed();
        Runnable retry = new Runnable() {
            @Override
            public void run() {
                if (pendingRetry == this) {
                    pendingRetry = null;
                }
                if (!destroyed && resumed && AndroidControllerBridge.enabled()) {
                    refresh();
                }
            }
        };
        pendingRetry = retry;
        main.postDelayed(retry, delay);
        Log.i(TAG, "Controller retry in " + delay + " ms");
    }

    /** Cancels a scheduled retry. UI thread. */
    private void cancelRetry() {
        if (pendingRetry != null) {
            main.removeCallbacks(pendingRetry);
            pendingRetry = null;
        }
    }

    /**
     * Handles a detach broadcast. An unrelated device leaves handles, permission bookkeeping and backoff untouched; an
     * unnamed broadcast is reconciled against the devices still attached. UI thread.
     *
     * @param name The detached device, or null when the broadcast named none.
     */
    private void detached(String name) {
        Set<String> live = new HashSet<>(usb.getDeviceList().keySet());
        permissions.detached(name, live);
        if (name != null) {
            denied.remove(name);
        }
        else {
            denied.retainAll(live);
        }
        Binding current = bindingSlot.binding();
        if (current != null && UsbRecovery.affects(name, Collections.singleton(current.path), live)) {
            cancelRetry();
            synchronized (bindingLock) {
                if (bindingSlot.retire(current)) {
                    queue.unbind();
                    queue.status(ControllerStatus.DISCONNECTED);
                }
            }
            release(current);
        }
        else {
            recheckKeyboard();
        }
        refresh();
    }

    /**
     * Routes a key from the bound controller's keyboard synchronously. Keys of other devices, unrouted keys, and any
     * key while a Unity text field has focus keep reaching Unity. An input device only names vendor and product IDs,
     * so while another attached USB device shares the bound attachment's IDs, no key is routed and every held key is
     * released; a key press is checked against the USB devices attached right now, not the latest enumeration.
     *
     * @param event The key event.
     * @return True when the key became a game button.
     */
    boolean handleKey(KeyEvent event) {
        UsbKeyboardOwnership<UsbDevice> owner = bindingSlot.keyboard();
        if (destroyed || owner == null) {
            return false;
        }
        InputDevice device = event.getDevice();
        int action = event.getAction();
        if (device == null || (action != KeyEvent.ACTION_DOWN && action != KeyEvent.ACTION_UP)) {
            return false;
        }
        boolean hasKeyboard = device.getKeyboardType() != InputDevice.KEYBOARD_TYPE_NONE;
        return owner.route(device.getVendorId(), device.getProductId(), hasKeyboard, device.isVirtual(),
                event.getDeviceId(), event.getKeyCode(), action == KeyEvent.ACTION_DOWN, event.getRepeatCount(),
                textFocused);
    }

    /**
     * Reads the attached USB devices right now for the keyboard ownership.
     *
     * @return The attached USB devices by path.
     */
    private Map<String, UsbDevice> liveDevices() {
        return usb.getDeviceList();
    }

    /**
     * Checks the keyboard ownership again after a USB or input device change; every held key is released at once when
     * the bound attachment's keyboard can no longer be told apart. UI thread.
     */
    private void recheckKeyboard() {
        UsbKeyboardOwnership<UsbDevice> owner = bindingSlot.keyboard();
        if (!destroyed && owner != null) {
            owner.recheck();
        }
    }

    /** Releases every held controller key. */
    private void clearKeys() {
        UsbKeyboardOwnership<UsbDevice> owner = bindingSlot.keyboard();
        if (owner != null) {
            owner.release();
        }
    }

    @Override
    public void onInputDeviceAdded(int deviceId) {
        recheckKeyboard();
    }

    @Override
    public void onInputDeviceChanged(int deviceId) {
        clearKeys();
        recheckKeyboard();
    }

    @Override
    public void onInputDeviceRemoved(int deviceId) {
        clearKeys();
        recheckKeyboard();
    }

    /**
     * Takes everything queued since the previous call as one batch.
     *
     * @return The batch.
     */
    byte[] poll() {
        return queue.drain(SystemClock.uptimeMillis(), diagnostics.token());
    }

    /**
     * Submits a payload, renews a latest frame, opens a new handle of a channel, or records that the managed worker
     * received every reply it waited for. Never blocks on a device write. A reopen that passed these checks before the
     * binding's teardown began never leaves a connection open: the channel's lifecycle refuses it, or closes the new
     * transport again and returns false.
     *
     * @param generation The binding generation Unity encoded for.
     * @param handle A handle of the channel; for {@link #SUBMIT_OPEN} the newest one, or the one before it while the
     *               channel is closed, otherwise the current one.

     * @param operation The operation, reported with the write result; for {@link #SUBMIT_SETTLED} the operation of the
     *                  latest command the managed worker wrote to the handle.
     * @param kind {@link #SUBMIT_WRITE}, {@link #SUBMIT_OPEN}, {@link #SUBMIT_RENEW}, {@link #SUBMIT_SETTLED},
     *             {@link #SUBMIT_FRAME} or {@link #SUBMIT_COMMAND}.
     * @param payload The payload; for {@link #SUBMIT_RENEW} the game's 64-bit little-endian renewal uptime; for
     *                {@link #SUBMIT_FRAME} that uptime, then the frame; for {@link #SUBMIT_COMMAND} the reply length
     *                byte, the expected reply, then the command; ignored for {@link #SUBMIT_OPEN} and
     *                {@link #SUBMIT_SETTLED}.
     * @return True when accepted.
     */
    boolean submit(long generation, long handle, long operation, int kind, byte[] payload) {
        Binding current = bindingSlot.binding();
        if (destroyed || current == null || current.generation != generation) {
            return false;
        }
        Channel channel = current.handles.get(handle);
        if (channel == null) {
            return false;
        }
        switch (kind) {
            case SUBMIT_OPEN:
                return channel.reopen(handle);
            case SUBMIT_RENEW:
                return channel.renew(handle, payload);
            case SUBMIT_WRITE:
                return channel.submit(handle, operation, payload);
            case SUBMIT_FRAME:
                return channel.submitFrame(handle, operation, payload);
            case SUBMIT_COMMAND:
                return channel.submitCommand(handle, operation, payload);
            case SUBMIT_SETTLED:
                return channel.settled(handle, operation);
            default:
                return false;
        }
    }

    /**
     * Waits for the I/O records of an acknowledged channel.
     *
     * @param generation The binding generation.
     * @param handle A handle of the channel.
     * @param timeoutMs The longest wait in milliseconds.
     * @return The records as a batch, or null when the binding or channel is gone.
     */
    byte[] waitIo(long generation, long handle, int timeoutMs) {
        Binding current = bindingSlot.binding();
        if (current == null || current.generation != generation) {
            return null;
        }
        Channel channel = current.handles.get(handle);
        if (channel == null || channel.replies == null) {
            return null;
        }
        return channel.replies.take(generation, timeoutMs, SystemClock.uptimeMillis());
    }

    /**
     * Fails a channel handle Unity found broken, such as after a malformed report or a missing reply. A required
     * input channel ends the binding; an optional one closes only that handle, without terminal steps.
     *
     * @param generation The binding generation.
     * @param handle The handle.
     * @return True when the handle was current.
     */
    boolean failChannel(long generation, long handle) {
        Binding current = bindingSlot.binding();
        if (current == null || current.generation != generation) {
            return false;
        }
        Channel channel = current.handles.get(handle);
        if (channel == null || channel.handle != handle) {
            return false;
        }
        if (channel.plan.requiredInput) {
            fail(current, ControllerStatus.RETRYING, "Unity failed slot " + channel.plan.slot);
            return true;
        }
        background(() -> channel.close(handle, false, UsbBatch.KIND_CLOSED));
        return true;
    }

    /**
     * Accepts Unity's diagnostic snapshot for the live dashboard.
     *
     * @param dashboard The dashboard token.
     * @param generation The binding generation.
     * @param touch The held touch sensors.
     * @param buttons The held buttons by slot.
     * @param flags The diagnostic flags.
     * @param status The controller status.
     * @param touchUntil The touch deadline.
     * @param buttonsUntil The button deadline.
     */
    void publishDiagnostics(long dashboard, long generation, long touch, int buttons, int flags, int status,
                            long touchUntil, long buttonsUntil) {
        if (!destroyed) {
            diagnostics.publish(dashboard, generation, touch, buttons, flags, status, touchUntil, buttonsUntil);
        }
    }

    /**
     * Unregisters the receivers and closes every handle off the UI thread, running the close steps first. UI thread.
     */
    void destroy() {
        if (destroyed) {
            return;
        }
        destroyed = true;
        Binding current;
        synchronized (bindingLock) {
            current = bindingSlot.binding();
            bindingSlot.retire(current);
            queue.unbind();
        }
        cancelRetry();
        main.removeCallbacks(probeRefresh);
        try {
            activity.unregisterReceiver(receiver);
        }
        catch (IllegalArgumentException alreadyUnregistered) {
            // Not registered.
        }
        inputManager.unregisterInputDeviceListener(this);
        if (current != null) {
            release(current);
        }
        OWNERSHIP.abandon(prober);
        io.shutdown();
    }

}
