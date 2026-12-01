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

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * The Activity-owned USB host of the Android controller feature. It exists only while the feature is enabled: it
 * registers its USB receiver on creation and unregisters it on {@link #destroy()}. Devices are prefiltered by the
 * profile registry before any handle is opened; the selected controller's transports are opened per connection
 * generation, so a failed reader or a detach closes only that generation's handles.
 */
final class UsbControllerHost implements DashboardInputSource, InputManager.InputDeviceListener {
    /** The log tag. */
    private static final String TAG = "AndroidControllerUsb";

    /** The owning Activity. */
    private final Activity activity;
    /** The UI thread handler. */
    private final Handler main;
    /** Android's USB manager. */
    private final UsbManager usb;
    /** Android's input manager, for the controller keyboard. */
    private final InputManager inputManager;
    /** The supported profiles. */
    private final ControllerProfileRegistry registry = ControllerProfileRegistry.createDefault();
    /** The input state shared by USB readers, key events and Unity. */
    private final InputSnapshot state = new InputSnapshot();
    /** The controller keyboard state in keyboard button mode. */
    private final KeyboardState keyboard = new KeyboardState();
    /** Raw HID reports for profiles decoded in Unity. */
    private final HidReportQueue hidReports = new HidReportQueue(HidReportQueue.DEFAULT_CAPACITY);
    /** Opens and closes transports off the UI thread. */
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    /** The connection generation and its connected flag. */
    private final UsbRecovery.InputGeneration generation = new UsbRecovery.InputGeneration();
    /** The handles of the current generation. */
    private final UsbRecovery.ActiveInputs activeInputs = new UsbRecovery.ActiveInputs();
    /** The backoff for reopening failed inputs. */
    private final UsbRecovery.InputRetry inputRetry = new UsbRecovery.InputRetry();
    /** USB permission requests per attachment. */
    private final UsbRecovery.PermissionRequests permissions = new UsbRecovery.PermissionRequests();
    /** The package-scoped permission reply action. */
    private final String permissionAction;
    /** Devices whose permission the user denied during their attachment. UI thread. */
    private final Set<String> denied = new HashSet<>();
    /** The attached devices by name, from the latest enumeration. UI thread. */
    private Map<String, UsbDevice> attached = Collections.emptyMap();
    /** The binding of the selected controller, or null. */
    private volatile ControllerBinding binding;
    /** The open connection of the current generation, or null. */
    private volatile ControllerConnection connection;
    /** The controller status code. */
    private volatile int status = ControllerStatus.WAITING_FOR_CONTROLLER;
    /** Whether the Activity is resumed. */
    private volatile boolean resumed;
    /** Whether {@link #destroy()} ran. */
    private volatile boolean destroyed;
    /** Whether a Unity text field has focus. */
    private volatile boolean textFocused;
    /** Whether the controller keyboard is attached in keyboard button mode. */
    private volatile boolean keyboardPresent;
    /** Whether a connection attempt is running. UI thread. */
    private boolean connecting;
    /** The scheduled input retry, or null. UI thread. */
    private Runnable pendingRetry;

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
                permissions.replied(name);
                if (device != null && !usb.hasPermission(device)) {
                    denied.add(name);
                    status = ControllerStatus.PERMISSION_DENIED;
                }
                refresh();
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
        state.enabled(true);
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
     * Applies the Activity's resumed state: enumerates on resume and releases held input on pause. UI thread.
     *
     * @param value Whether the Activity is resumed.
     */
    void resume(boolean value) {
        if (destroyed) {
            return;
        }
        resumed = value;
        state.foreground(value);
        ControllerConnection current = connection;
        if (current != null) {
            current.foreground(value);
        }
        if (value) {
            updateKeyboardConnection();
            refresh();
        }
        else {
            cancelRetry();
            clearKeys();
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
        state.foreground(value);
    }

    /**
     * Records whether a Unity text field has focus; held controller keys are released for the game meanwhile.
     *
     * @param value Whether a text field has focus.
     */
    void textInputFocused(boolean value) {
        textFocused = value;
        if (value) {
            synchronized (keyboard) {
                keyboard.muteHeld();
                state.keyboardMuted(keyboard.mask(), keyboardPresent);
            }
        }
    }

    /** Enumerates attached devices off the UI thread, then reconciles the selection on the UI thread. */
    void refresh() {
        if (destroyed) {
            return;
        }
        io.execute(() -> {
            Map<String, UsbDevice> devices = new HashMap<>();
            List<UsbDeviceDescriptor> descriptors = new ArrayList<>();
            try {
                for (UsbDevice device : usb.getDeviceList().values()) {
                    devices.put(device.getDeviceName(), device);
                    UsbDeviceDescriptor shallow = UsbIo.shallow(device);
                    // Devices no profile prefilters are never opened.
                    if (!registry.candidate(shallow)) {
                        continue;
                    }
                    descriptors.add(usb.hasPermission(device) ? UsbIo.describe(usb, device) : shallow);
                }
            }
            catch (RuntimeException error) {
                Log.w(TAG, "USB enumeration failed: " + error);
            }
            main.post(() -> reconcile(devices, descriptors));
        });
    }

    /**
     * Selects and connects a controller, or requests the permission it needs. UI thread.
     *
     * @param devices Every attached device by name.
     * @param descriptors The prefiltered candidates.
     */
    private void reconcile(Map<String, UsbDevice> devices, List<UsbDeviceDescriptor> descriptors) {
        if (destroyed) {
            return;
        }
        attached = devices;
        denied.retainAll(devices.keySet());
        if (!resumed || connecting || generation.connected()) {
            return;
        }
        ControllerBinding current = binding;
        ControllerBinding selected = registry.select(descriptors, current == null ? null : current.device.deviceName);
        if (selected != null && selected.device.permitted) {
            connect(selected);
            return;
        }
        UsbDeviceDescriptor needsPermission = selected != null ? selected.device : null;
        if (needsPermission == null) {
            for (UsbDeviceDescriptor descriptor : descriptors) {
                if (!descriptor.permitted && registry.match(descriptor).kind != ControllerMatch.UNSUPPORTED) {
                    needsPermission = descriptor;
                    break;
                }
            }
        }
        if (needsPermission != null) {
            if (denied.contains(needsPermission.deviceName)) {
                status = ControllerStatus.PERMISSION_DENIED;
                return;
            }
            requestPermission(devices.get(needsPermission.deviceName));
            status = ControllerStatus.PERMISSION_REQUIRED;
            return;
        }
        status = registry.unmatchedStatus(descriptors);
    }

    /**
     * Requests the USB permission of a device once per attachment. UI thread.
     *
     * @param device The device, or null when it disappeared meanwhile.
     */
    private void requestPermission(UsbDevice device) {
        if (device == null || !permissions.mayAsk(device.getDeviceName())) {
            return;
        }
        permissions.asked(device.getDeviceName());
        int flags = PendingIntent.FLAG_UPDATE_CURRENT;
        if (Build.VERSION.SDK_INT >= 31) {
            // UsbManager adds the device and grant extras to the reply.
            flags |= PendingIntent.FLAG_MUTABLE;
        }
        Intent reply = new Intent(permissionAction).setPackage(activity.getPackageName());
        usb.requestPermission(device, PendingIntent.getBroadcast(activity, device.getDeviceId(), reply, flags));
    }

    /**
     * Opens the transports of a binding in a new connection generation. UI thread.
     *
     * @param selected The verified binding.
     */
    private void connect(ControllerBinding selected) {
        ControllerProfile profile = registry.profile(selected.profileId);
        UsbDevice device = attached.get(selected.device.deviceName);
        if (profile == null || device == null) {
            return;
        }
        cancelRetry();
        binding = selected;
        connecting = true;
        int gen = generation.begin();
        clearKeys();
        state.disconnect();
        hidReports.restart();
        state.awaitStreams(selected.has(ControllerBinding.ROLE_TOUCH), selected.has(ControllerBinding.ROLE_IO4));
        status = ControllerStatus.CONNECTING;
        io.execute(() -> {
            UsbRecovery.InputHandles handles = new UsbRecovery.InputHandles();
            try {
                activeInputs.open(handles);
                if (!generation.current(gen) || destroyed) {
                    return;
                }
                ControllerConnection opened = profile.open(selected, new UsbTransports(usb, device), sink(gen, handles));
                handles.add(() -> {
                    if (connection == opened) {
                        connection = null;
                    }
                    opened.close();
                });
                opened.foreground(resumed);
                // A reader that failed meanwhile ended this generation; the scheduled retry reopens it instead.
                if (destroyed || !generation.publish(gen)) {
                    activeInputs.closeFailed(handles);
                    return;
                }
                connection = opened;
                status = ControllerStatus.CONNECTED;
                Log.i(TAG, "Controller connected: " + selected.profileId);
                main.post(() -> {
                    inputRetry.reset();
                    updateKeyboardConnection();
                });
            }
            catch (Exception error) {
                activeInputs.closeFailed(handles);
                if (generation.current(gen)) {
                    state.disconnect();
                    status = ControllerStatus.INPUT_ERROR;
                    Log.w(TAG, "Controller open failed: " + error);
                    main.post(() -> scheduleRetry(gen));
                }
            }
            finally {
                main.post(() -> connecting = false);
            }
        });
    }

    /**
     * Creates the input sink of one connection generation; reports of an ended generation are dropped.
     *
     * @param gen The generation.
     * @param handles The generation's handles.
     * @return The sink.
     */
    private ControllerSink sink(int gen, UsbRecovery.InputHandles handles) {
        return new ControllerSink() {
            @Override
            public void touch(long mask) {
                if (generation.current(gen)) {
                    state.touch(mask, SystemClock.uptimeMillis());
                }
            }

            @Override
            public void buttons(int mask) {
                if (generation.current(gen)) {
                    state.hid(mask, SystemClock.uptimeMillis());
                }
            }

            @Override
            public void hidReport(byte[] report, int length) {
                if (generation.current(gen)) {
                    hidReports.offer(report, length);
                }
            }

            @Override
            public void inputFailed(String message) {
                failed(gen, handles, message);
            }
        };
    }

    /**
     * Ends a generation after one of its readers failed and closes only that generation's handles. Any thread.
     *
     * @param gen The generation.
     * @param handles The generation's handles.
     * @param message A diagnostic message.
     */
    private void failed(int gen, UsbRecovery.InputHandles handles, String message) {
        if (!generation.fail(gen)) {
            return;
        }
        state.disconnect();
        hidReports.restart();
        status = ControllerStatus.RETRYING;
        Log.w(TAG, "Controller input failed: " + message);
        if (!destroyed) {
            io.execute(() -> activeInputs.closeFailed(handles));
            main.post(() -> scheduleRetry(gen + 1));
        }
    }

    /**
     * Schedules a bounded reopen of the failed inputs. The retry belongs to {@code scheduled}: any later connect,
     * detach or destruction changes the generation and cancels it. UI thread.
     *
     * @param scheduled The generation the retry belongs to.
     */
    private void scheduleRetry(int scheduled) {
        if (destroyed || !generation.current(scheduled)) {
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
                ControllerBinding current = binding;
                boolean present = current != null && attached.containsKey(current.device.deviceName);
                if (UsbRecovery.InputRetry.due(scheduled, generation.get(),
                        !destroyed && resumed && AndroidControllerBridge.enabled() && present)) {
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
        ControllerBinding current = binding;
        if (current == null) {
            refresh();
            return;
        }
        Set<String> bound = Collections.singleton(current.device.deviceName);
        if (!UsbRecovery.affects(name, bound, live)) {
            return;
        }
        // Release held controls first; the neutral gate also applies to the next connection.
        cancelRetry();
        generation.begin();
        state.disconnect();
        hidReports.restart();
        clearKeys();
        binding = null;
        connection = null;
        status = ControllerStatus.DISCONNECTED;
        io.execute(activeInputs::closeAll);
        refresh();
    }

    /**
     * Routes a key from the controller's keyboard interface in keyboard button mode. Keys of other devices, and any
     * key while a Unity text field has focus, keep reaching Unity.
     *
     * @param event The key event.
     * @return True when the key became a game button.
     */
    boolean handleKey(KeyEvent event) {
        ControllerBinding current = binding;
        if (destroyed || current == null || !current.has(ControllerBinding.ROLE_KEYBOARD)) {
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
        synchronized (keyboard) {
            boolean consumed = keyboard.route(event.getDeviceId(), event.getKeyCode(), action == KeyEvent.ACTION_DOWN,
                    event.getRepeatCount(), true, textFocused);
            state.keyboard(keyboard.mask(), true);
            return consumed;
        }
    }

    /**
     * Returns whether an input device is the bound controller's keyboard.
     *
     * @param device The input device.
     * @param current The binding.
     * @return True when the vendor and product IDs match.
     */
    private static boolean ownKeyboard(InputDevice device, ControllerBinding current) {
        return device.getVendorId() == current.device.vendorId && device.getProductId() == current.device.productId
                && device.getKeyboardType() != InputDevice.KEYBOARD_TYPE_NONE;
    }

    /** Releases every held controller key. */
    private void clearKeys() {
        synchronized (keyboard) {
            keyboard.clear();
            state.keyboard(0, keyboardPresent);
        }
    }

    /** Re-reads whether the bound controller's keyboard is attached. UI thread. */
    private void updateKeyboardConnection() {
        ControllerBinding current = binding;
        boolean found = false;
        if (current != null && current.has(ControllerBinding.ROLE_KEYBOARD)) {
            for (int id : InputDevice.getDeviceIds()) {
                InputDevice device = InputDevice.getDevice(id);
                if (device != null && !device.isVirtual() && ownKeyboard(device, current)) {
                    found = true;
                }
            }
        }
        keyboardPresent = found;
        synchronized (keyboard) {
            if (!found) {
                keyboard.clear();
            }
            state.keyboard(keyboard.mask(), found);
        }
    }

    @Override
    public void onInputDeviceAdded(int deviceId) {
        updateKeyboardConnection();
    }

    @Override
    public void onInputDeviceChanged(int deviceId) {
        clearKeys();
        updateKeyboardConnection();
    }

    @Override
    public void onInputDeviceRemoved(int deviceId) {
        clearKeys();
        updateKeyboardConnection();
    }

    /**
     * Reads and consumes one input frame for Unity.
     *
     * @return Held-or-pulsed buttons, held-or-pulsed touch, button edges, touch edges, status flags, held buttons and
     *         held touch.
     */
    long[] poll() {
        return state.read(SystemClock.uptimeMillis());
    }

    /**
     * Takes the raw HID reports received since the previous call.
     *
     * @return The batch described by {@link HidReportQueue#drain()}.
     */
    byte[] pollHidReports() {
        return hidReports.drain();
    }

    /**
     * Sends one raw HID output report.
     *
     * @param report The report, starting with its report ID.
     * @return True when queued for the bound controller.
     */
    boolean submitHidOutput(byte[] report) {
        ControllerConnection current = connection;
        return current != null && current.hidOutput(report);
    }

    /**
     * Submits one lighting frame.
     *
     * @param rgb Eight ring colors followed by the cabinet light.
     */
    void lights(int[] rgb) {
        ControllerConnection current = connection;
        if (current != null) {
            current.lights(rgb);
        }
    }

    /**
     * Returns the bound profile's identifier.
     *
     * @return The identifier, or an empty string.
     */
    String profileId() {
        ControllerBinding current = binding;
        return current == null ? "" : current.profileId;
    }

    @Override
    public long[] diagnostic(long now) {
        return state.diagnostic(now);
    }

    @Override
    public int status() {
        int current = status;
        if (current == ControllerStatus.CONNECTED) {
            long[] observed = state.diagnostic(SystemClock.uptimeMillis());
            if (observed[2] != 0) {
                return ControllerStatus.RELEASE_INPUTS;
            }
            ControllerConnection open = connection;
            if (open != null && open.lightsFailed()) {
                return ControllerStatus.LED_ERROR;
            }
        }
        return current;
    }

    @Override
    public boolean lightsConnected() {
        ControllerConnection current = connection;
        return current != null && current.lightsConnected();
    }

    /**
     * Unregisters the receivers and closes every handle off the UI thread. UI thread.
     */
    void destroy() {
        if (destroyed) {
            return;
        }
        destroyed = true;
        generation.begin();
        state.disconnect();
        hidReports.restart();
        cancelRetry();
        try {
            activity.unregisterReceiver(receiver);
        }
        catch (IllegalArgumentException alreadyUnregistered) {
            // Not registered.
        }
        inputManager.unregisterInputDeviceListener(this);
        binding = null;
        connection = null;
        io.execute(activeInputs::closeAll);
        io.shutdown();
    }
}
