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
    /** The permission reply extra that carries the request token of {@link UsbRecovery.PermissionRequests}. */
    private static final String EXTRA_PERMISSION_TOKEN = "net.majdata.majdataplay.androidcontroller.PERMISSION_TOKEN";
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
    /** The longest wait for terminal steps beyond their own deadlines, in milliseconds. */
    private static final long TERMINAL_MARGIN_MS = 1000;
    /** The longest wait of a new binding for the handles a retired host still releases, in milliseconds. */
    private static final long RELEASE_WAIT_MS = 5000;
    /** Guards {@link #releasing} and every host's {@link #ownReleases}. */
    private static final Object RELEASES = new Object();
    /** The number of bindings of any host whose handles are still being released. */
    private static int releasing;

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
    /** Enumerates again when an incomplete descriptor probe is due. UI thread. */
    private final Runnable probeRefresh = this::probeAgain;
    /** Serializes binding changes across the UI, I/O, reader and Unity threads. */
    private final Object bindingLock = new Object();
    /** The attached devices by path, from the latest enumeration. */
    private volatile Map<String, UsbDevice> attached = Collections.emptyMap();
    /** The current binding, or null. */
    private volatile Binding binding;
    /** The keyboard router of the current binding, or null when its plan routes no key. */
    private volatile KeyboardState keyboard;
    /** Whether the Activity is resumed. */
    private volatile boolean resumed;
    /** Whether {@link #destroy()} ran. */
    private volatile boolean destroyed;
    /** Whether a Unity text field has focus. */
    private volatile boolean textFocused;
    /** The number of this host's bindings still being released; guarded by {@link #RELEASES}. */
    private int ownReleases;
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
         * incarnations are removed, so their requests find no channel.
         */

        final Map<Long, Channel> handles = new ConcurrentHashMap<>();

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
        }
    }

    /** One channel of a binding and its current handle. */
    private final class Channel {
        /** The binding. */
        final Binding binding;
        /** The channel plan. */
        final UsbOpenPlan.Channel plan;
        /** The I/O records of an acknowledged channel, or null. */
        final UsbChannelIo replies;
        /** The handle incarnations and pause state; guarded by the channel lock. */
        private final UsbChannelState state = new UsbChannelState();
        /** The open handle incarnation, or zero while closed; mirrors {@link #state} for lock-free reads. */
        volatile long handle;
        /** The open transport, or null. */
        private AutoCloseable transport;
        /** The CDC transport, or null. */
        private UsbIo.Cdc cdc;
        /** The output worker, or null. */
        private volatile UsbOutputWorker worker;
        /** Whether the handle being opened was announced with its opened record. */
        private boolean announced;

        /**
         * Creates a channel.
         *
         * @param binding The binding.
         * @param plan The channel plan.
         */
        Channel(Binding binding, UsbOpenPlan.Channel plan) {
            this.binding = binding;
            this.plan = plan;
            replies = plan.outputPolicy == UsbOpenPlan.OUTPUT_ACKNOWLEDGED ? new UsbChannelIo(plan.slot) : null;
        }

        /**
         * Opens a new handle. The output worker exists and the opened record is queued before any reader starts, so
         * no record of the handle precedes its opened record and the first submission after it is accepted. A handle
         * whose transport never opened is never announced; for an optional channel its failure record still names
         * the new incarnation, so the channel's managed owner retries it even when its first open failed. Only the
         * new incarnation and the one before it stay addressable.
         *
         * @throws IOException The transport could not be opened; an announced handle, and every handle of an optional
         *                     channel, is followed by a failure record.
         */
        synchronized void open() throws IOException {
            long h = NEXT_HANDLE.incrementAndGet();
            long retired = state.opening(h);
            handle = h;
            announced = false;
            binding.handles.put(h, this);
            if (retired != 0) {
                binding.handles.remove(retired);
            }
            try {
                openTransport(h);
            }
            catch (IOException | RuntimeException error) {
                state.closed(h);
                handle = 0;
                closeTransport();
                if (announced || !plan.requiredInput) {
                    record(UsbBatch.KIND_FAILED, h);
                }
                throw error instanceof IOException ? (IOException) error : new IOException(error);
            }
        }

        /**
         * Opens the transport of the plan's kind, creates its output worker, announces the handle, then starts the
         * reader and writes the startup bytes.
         *
         * @param h The handle incarnation.
         * @throws IOException The transport could not be opened.
         */
        private void openTransport(long h) throws IOException {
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
                    startReader = () -> {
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
                worker = new UsbOutputWorker("AndroidController-Out-" + c.slot, policy, writer, listener(h), replies,
                        c.retryFirstMs, c.retryMaxMs, c.pauseSteps, c.closeSteps, c.frameLifetimeMs);
            }
            announce(h);
            // The reader runs before the startup bytes, so their first reply is never missed.
            startReader.run();
            if (cdc != null && c.startup.length > 0) {
                cdc.write(c.startup);
            }
        }

        /**
         * Queues the opened record of the handle being opened once.
         *
         * @param h The handle incarnation.
         */
        private void announce(long h) {
            if (!announced) {
                announced = true;
                record(UsbBatch.KIND_OPENED, h);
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
         * Runs the pause steps. An acknowledged channel then closes its handle until {@link #resume()}; the handle of
         * a latest-frame channel stays open for its input, with output suspended. An optional channel whose handle is
         * already closed is paused as well, so no pending retry reopens it in the background.
         */
        synchronized void pause() {
            if (handle == 0) {
                if (!plan.requiredInput) {
                    state.suspend();
                }
                return;
            }
            if (worker == null) {
                return;
            }
            worker.terminate(false, deadline(plan.pauseSteps));
            if (replies != null) {
                long h = handle;
                handle = 0;
                state.closed(h);
                closeTransport();
                state.suspend();
                record(UsbBatch.KIND_CLOSED, h);
            }
        }

        /** Ends a pause: reopens a paused channel whose handle was closed, or resumes latest-frame output. */
        synchronized void resume() {
            if (state.resume() && handle == 0) {
                try {
                    open();
                }
                catch (IOException error) {
                    Log.w(TAG, "Slot " + plan.slot + " could not reopen after the pause: " + error.getMessage());
                }
                return;
            }
            if (worker != null && handle != 0) {
                worker.resume();
            }
        }

        /**
         * Reopens an optional output channel for the managed worker, closing its previous handle without steps. Only
         * the newest incarnation, or the one before it while the channel is closed, may ask: a request of a retired
         * handle never closes a newer transport, and a paused channel never reopens before its resume.
         *
         * @param requested The handle the request names.
         * @return True when a new handle opened; its opened record precedes anything else of the handle.
         */
        synchronized boolean reopen(long requested) {
            if (plan.requiredInput || !state.mayReopen(requested)) {
                return false;
            }
            long previous = handle;
            if (previous != 0) {
                handle = 0;
                state.closed(previous);
                closeTransport();
                record(UsbBatch.KIND_CLOSED, previous);
            }
            try {
                open();
                return true;
            }
            catch (IOException error) {
                Log.w(TAG, "Slot " + plan.slot + " could not reopen: " + error.getMessage());
                return false;
            }
        }

        /**
         * Closes a handle: optionally runs the close steps, then the closing bytes, then releases the transport.
         *
         * @param h The handle to close, or zero for whichever is open.
         * @param steps Whether the prearmed close steps run first.
         * @param kind The lifecycle record: {@link UsbBatch#KIND_CLOSED} or {@link UsbBatch#KIND_FAILED}.
         * @return True when the handle was open.
         */
        synchronized boolean close(long h, boolean steps, int kind) {
            long current = handle;
            if (current == 0 || (h != 0 && h != current)) {
                return false;
            }
            if (worker != null && steps) {
                worker.terminate(true, deadline(plan.closeSteps));
            }
            if (cdc != null && plan.closing.length > 0) {
                try {
                    cdc.write(plan.closing);
                }
                catch (IOException | RuntimeException ignored) {
                    // The device may already be gone.
                }
            }
            handle = 0;
            state.closed(current);
            closeTransport();
            record(kind, current);
            return true;
        }

        /** Stops the output worker and releases the transport. */
        private void closeTransport() {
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
        private void record(int kind, long h) {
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
            activity.registerReceiver(receiver, filter, Context.RECEIVER_NOT_EXPORTED);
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
        Binding current = binding;
        if (value) {
            if (current != null) {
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
        KeyboardState router = keyboard;
        if (!value || router == null) {
            return;
        }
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
     * bounded backoff. The open plan is rechecked against a fresh descriptor before anything opens.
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
                probes.retain(attachmentsOf(devices.keySet()));
                long retryIn = 0;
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
                    long now = SystemClock.uptimeMillis();
                    UsbDeviceDescriptor full = probes.cached(attachment, now);
                    if (full == null) {
                        full = UsbIo.describe(usb, device);
                        long delay = probes.record(attachment, full, now);
                        if (delay > 0) {
                            retryIn = retryIn == 0 ? delay : Math.min(retryIn, delay);
                        }
                    }
                    candidates.add(full);
                }
                if (retryIn > 0) {
                    long delay = retryIn;
                    main.post(() -> {
                        main.removeCallbacks(probeRefresh);
                        if (!destroyed) {
                            main.postDelayed(probeRefresh, delay);
                        }
                    });
                }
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
     * Returns the attachment tokens of attached paths.

     *
     * @param paths The paths.
     * @return The tokens.
     */
    private Set<Long> attachmentsOf(Set<String> paths) {
        Set<Long> tokens = new HashSet<>();
        for (String path : paths) {
            tokens.add(catalogue.attachment(path));
        }
        return tokens;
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
     * Applies a selection on the UI thread. While a binding is connecting or connected, nothing else opens.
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
        Binding current = binding;
        if (current != null) {
            // Opening the bound attachment again comes from a managed consumer without a driver for its generation,
            // such as a new device instance: a new generation replays every opened record for it.
            if (action == ACTION_OPEN && current.plan.attachment == attachment) {
                rebind(current, plan);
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
            flags |= PendingIntent.FLAG_MUTABLE;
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
        synchronized (bindingLock) {
            binding = next;
            queue.bind(next.generation, plan.attachment);
            queue.status(ControllerStatus.CONNECTING);
        }
        clearKeys();
        keyboard = plan.keyboardInterface >= 0 ? new KeyboardState(plan.keyCodes, plan.keySlots) : null;
        background(() -> open(next));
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
            if (binding != current) {
                return;
            }
            binding = null;
            queue.unbind();
        }
        keyboard = null;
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
     * Rechecks a plan against the device's current descriptor and opens its channels in order. A required input
     * channel that fails rolls back the channels opened so far; an optional output channel that fails only records
     * its failure. Waits first, bounded, until no host of the process still releases the handles of an earlier
     * binding, such as the host of a replaced Activity or of a session switched off and on again. I/O thread.
     *
     * @param next The binding.
     */
    private void open(Binding next) {
        if (binding != next || destroyed) {
            return;
        }
        awaitReleases();
        if (binding != next || destroyed) {
            return;
        }
        String invalid = usb.hasPermission(next.device)
                ? next.plan.validate(UsbIo.describe(usb, next.device)) : "the USB permission is missing";
        if (invalid != null) {
            Log.w(TAG, "Rejected open plan of " + next.plan.profile + ": " + invalid);
            fail(next, ControllerStatus.INPUT_ERROR, invalid);
            return;
        }
        for (UsbOpenPlan.Channel planned : next.plan.channels) {
            if (binding != next || destroyed) {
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
            if (binding != next || destroyed) {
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
        if (binding != channel.binding || channel.handle != h) {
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
            if (binding != failed) {
                return;
            }
            binding = null;
            queue.unbind();
            queue.status(status);
        }
        keyboard = null;
        Log.w(TAG, "Controller input failed: " + message);
        release(failed);
        if (!destroyed) {
            main.post(this::scheduleRetry);
        }
    }

    /**
     * Closes every channel of a binding off the calling thread with the close steps. Until they are closed, a new
     * binding of another host waits before it opens; this host's own bindings open after them on its I/O thread
     * anyway. Any thread.
     *
     * @param closing The binding.
     */
    private void release(Binding closing) {
        synchronized (RELEASES) {
            releasing++;
            ownReleases++;
        }
        Runnable close = () -> {
            try {
                closeAll(closing);
            }
            finally {
                synchronized (RELEASES) {
                    releasing--;
                    ownReleases--;
                    RELEASES.notifyAll();
                }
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

    /** Waits, bounded, until no binding of another host is still being released. I/O thread. */
    private void awaitReleases() {
        long deadline = SystemClock.uptimeMillis() + RELEASE_WAIT_MS;
        synchronized (RELEASES) {
            while (releasing - ownReleases > 0) {

                long left = deadline - SystemClock.uptimeMillis();
                if (left <= 0) {
                    Log.w(TAG, "Opening while an earlier binding still releases its handles");
                    return;
                }
                try {
                    RELEASES.wait(left);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                    return;
                }
            }
        }
    }

    /**
     * Closes every channel of a binding, newest first, with the close steps, and wakes its managed waiters. I/O
     * thread.
     *
     * @param closing The binding.
     */
    private void closeAll(Binding closing) {
        List<Channel> channels = new ArrayList<>(closing.channels.values());
        for (int i = channels.size() - 1; i >= 0; i--) {
            Channel channel = channels.get(i);
            try {
                channel.close(0, true, UsbBatch.KIND_CLOSED);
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
        Binding current = binding;
        if (current != null && UsbRecovery.affects(name, Collections.singleton(current.path), live)) {
            cancelRetry();
            synchronized (bindingLock) {
                if (binding == current) {
                    binding = null;
                    queue.unbind();
                    queue.status(ControllerStatus.DISCONNECTED);
                }
            }
            keyboard = null;
            release(current);
        }
        refresh();
    }

    /**
     * Routes a key from the bound controller's keyboard synchronously. Keys of other devices, unrouted keys, and any
     * key while a Unity text field has focus keep reaching Unity.
     *
     * @param event The key event.
     * @return True when the key became a game button.
     */
    boolean handleKey(KeyEvent event) {
        Binding current = binding;
        KeyboardState router = keyboard;
        if (destroyed || current == null || router == null) {
            return false;
        }
        InputDevice device = event.getDevice();
        if (device == null || device.isVirtual() || !ownKeyboard(device, current)) {
            return false;
        }
        int action = event.getAction();
        if (action != KeyEvent.ACTION_DOWN && action != KeyEvent.ACTION_UP) {
            return false;
        }
        synchronized (router) {
            int before = router.mask();
            boolean consumed = router.route(event.getDeviceId(), event.getKeyCode(), action == KeyEvent.ACTION_DOWN,
                    event.getRepeatCount(), true, textFocused);
            emitKeys(before, router.mask());
            return consumed;
        }
    }

    /**
     * Queues the owned key changes between two masks.
     *
     * @param before The previous mask.
     * @param after The new mask.
     */
    private void emitKeys(int before, int after) {
        int changed = before ^ after;
        if (changed == 0) {
            return;
        }
        long now = SystemClock.uptimeMillis();
        for (int slot = 0; slot < 32; slot++) {
            if ((changed & (1 << slot)) != 0) {
                queue.key(slot, (after & (1 << slot)) != 0, now);
            }
        }
    }

    /**
     * Returns whether an input device is the bound controller's keyboard.
     *
     * @param device The input device.
     * @param current The binding.
     * @return True when the vendor and product IDs match a keyboard.
     */
    private static boolean ownKeyboard(InputDevice device, Binding current) {
        return device.getVendorId() == current.device.getVendorId()
                && device.getProductId() == current.device.getProductId()
                && device.getKeyboardType() != InputDevice.KEYBOARD_TYPE_NONE;
    }

    /** Releases every held controller key. */
    private void clearKeys() {
        KeyboardState router = keyboard;
        if (router == null) {
            return;
        }
        synchronized (router) {
            int before = router.mask();
            router.clear();
            emitKeys(before, 0);
        }
    }

    @Override
    public void onInputDeviceAdded(int deviceId) {
    }

    @Override
    public void onInputDeviceChanged(int deviceId) {
        clearKeys();
    }

    @Override
    public void onInputDeviceRemoved(int deviceId) {
        clearKeys();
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
     * Submits a payload, renews a latest frame, or opens a new handle of a channel. Never blocks on a device write.
     *
     * @param generation The binding generation Unity encoded for.
     * @param handle A handle of the channel; for {@link #SUBMIT_WRITE} and {@link #SUBMIT_RENEW} the current one, for
     *               {@link #SUBMIT_OPEN} the newest one, or the one before it while the channel is closed.
     * @param operation The operation, reported with the write result.
     * @param kind {@link #SUBMIT_WRITE}, {@link #SUBMIT_OPEN} or {@link #SUBMIT_RENEW}.
     * @param payload The payload; for {@link #SUBMIT_RENEW} the game's 64-bit little-endian renewal uptime.
     * @return True when accepted.
     */
    boolean submit(long generation, long handle, long operation, int kind, byte[] payload) {
        Binding current = binding;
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
        Binding current = binding;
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
        Binding current = binding;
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
            current = binding;
            binding = null;
            queue.unbind();
        }
        keyboard = null;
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
        io.shutdown();

    }
}
