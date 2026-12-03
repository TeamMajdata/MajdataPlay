package net.majdata.majdataplay.androidcontroller;

import android.util.Log;

import java.util.Collections;
import java.util.Map;
import java.util.function.Supplier;
import java.util.function.ToIntFunction;

/**
 * Decides whether a key event's Android input device is the keyboard of the bound USB attachment, and routes the
 * keys of one binding's keyboard by that decision. No Android dependencies beyond the log, so the rules can be tested
 * without a device.
 *
 * <p>Android's public {@code InputDevice} API exposes no USB location on API 25 to 36: its vendor and product IDs
 * are the only link to a {@code UsbDevice}. A keyboard therefore belongs to the bound attachment only while that
 * attachment is the single attached USB device with those IDs. With two identical controllers attached, the keys of
 * either could come from the unselected one, so neither is routed: an unselected controller never presses buttons on
 * the selected one.
 *
 * <p>A binding's instance reads the attached USB devices right when a key is pressed, never from an older
 * enumeration, so an identical controller attached a moment ago presses no button even while its enumeration is still
 * queued. Every topology change is checked at once too. Whenever the bound attachment's keyboard can no longer be told
 * apart, every held key is released, so no button stays held after its key-up stopped being routed.
 *
 * @param <D> The USB device type.
 */
final class UsbKeyboardOwnership<D> {
    /** The log tag. */
    private static final String TAG = "MajdataUsbController";

    /** Receives the game button changes of the bound attachment's keyboard. */
    interface Keys {
        /**
         * Reports a button change.
         *
         * @param slot The managed button slot.
         * @param down Whether the button is now held.
         */
        void key(int slot, boolean down);
    }

    /** The USB device path of the bound attachment. */
    private final String boundPath;
    /** The keyboard router of the binding; also the lock of every key change. */
    private final KeyboardState router;
    /** Reads the attached USB devices by path right now. */
    private final Supplier<Map<String, D>> topology;
    /** Reads the vendor ID of a USB device. */
    private final ToIntFunction<D> vendorOf;
    /** Reads the product ID of a USB device. */
    private final ToIntFunction<D> productOf;
    /** Receives the button changes. */
    private final Keys keys;
    /** The attached USB devices read last, for key-ups and repeats; null before the first read. */
    private Map<String, D> attached;
    /** Whether keys that could come from another attachment were reported. */
    private boolean ambiguityLogged;

    /**
     * Creates the keyboard ownership of one binding.
     *
     * @param boundPath The USB device path of the bound attachment.
     * @param router The keyboard router of the binding.
     * @param topology Reads the attached USB devices by path right now; called without a lock held.
     * @param vendorOf Reads the vendor ID of a USB device.
     * @param productOf Reads the product ID of a USB device.
     * @param keys Receives the button changes, with the router's lock held.
     */
    UsbKeyboardOwnership(String boundPath, KeyboardState router, Supplier<Map<String, D>> topology,
            ToIntFunction<D> vendorOf, ToIntFunction<D> productOf, Keys keys) {
        this.boundPath = boundPath;
        this.router = router;
        this.topology = topology;
        this.vendorOf = vendorOf;
        this.productOf = productOf;
        this.keys = keys;
    }

    /**
     * Returns the keyboard router of the binding; callers changing it hold its lock.
     *
     * @return The router.
     */
    KeyboardState router() {
        return router;
    }

    /**
     * Routes one key event. A key-down is checked against the attached USB devices read right now; a key-up and a
     * repeat against the devices read last. A key of an input device that is not the bound attachment's keyboard is
     * never routed, and when the bound attachment's keyboard cannot be told apart, every held key is released.
     *
     * @param vendor The vendor ID of the event's input device.
     * @param product The product ID of the event's input device.
     * @param keyboard Whether the event's input device reports a keyboard.
     * @param virtual Whether the event's input device is virtual, such as the on-screen keyboard.
     * @param device The Android input device ID of the event.
     * @param code The Android key code.
     * @param down Whether this is a key-down.
     * @param repeat The repeat count of a key-down.
     * @param textFocused Whether a Unity text field has focus.
     * @return True when the key became a game button and is consumed; false passes it to Unity.
     */
    boolean route(int vendor, int product, boolean keyboard, boolean virtual, int device, int code, boolean down,
            int repeat, boolean textFocused) {
        Map<String, D> fresh = down && repeat == 0 ? read() : null;
        synchronized (router) {
            if (fresh != null || attached == null) {
                attached = fresh != null ? fresh : read();
            }
            if (!owns(vendor, product, keyboard, virtual, boundPath, attached, vendorOf, productOf)) {
                if (!distinct()) {
                    release();
                    if (keyboard && !ambiguityLogged && sharesBoundIds(vendor, product)) {
                        ambiguityLogged = true;
                        Log.w(TAG, "Ignoring keys of input device " + device + ": "
                                + identical(boundPath, attached, vendorOf, productOf)
                                + " other attached USB device(s) share the IDs of " + boundPath);
                    }
                }
                return false;
            }
            int before = router.mask();
            boolean consumed = router.route(device, code, down, repeat, true, textFocused);
            emit(before, router.mask());
            return consumed;
        }
    }

    /**
     * Reads the attached USB devices again after an attach, a detach or an input device change, and releases every
     * held key at once when the bound attachment's keyboard can no longer be told apart.
     *
     * @return True when the bound attachment is attached and no other attached USB device shares its IDs.
     */
    boolean recheck() {
        Map<String, D> fresh = read();
        synchronized (router) {
            attached = fresh;
            if (distinct()) {
                return true;
            }
            release();
            return false;
        }
    }

    /** Releases every held key and forgets every key, after focus loss, a binding change or an ambiguity. */
    void release() {
        synchronized (router) {
            int before = router.mask();
            router.clear();
            emit(before, 0);
        }
    }

    /**
     * Reads the attached USB devices; a failed read is treated as no attached device, so no key is routed on it.
     *
     * @return The attached USB devices by path.
     */
    private Map<String, D> read() {
        try {
            Map<String, D> devices = topology.get();
            return devices != null ? devices : Collections.emptyMap();
        }
        catch (RuntimeException error) {
            Log.w(TAG, "Reading the attached USB devices failed: " + error);
            return Collections.emptyMap();
        }
    }

    /**
     * Returns whether the bound attachment's keyboard can be told apart in the devices read last. Caller holds the
     * router's lock.
     *
     * @return True when the bound attachment is attached and no other attached USB device shares its IDs.
     */
    private boolean distinct() {
        return attached.containsKey(boundPath) && identical(boundPath, attached, vendorOf, productOf) == 0;
    }

    /**
     * Returns whether IDs are the bound attachment's. Caller holds the router's lock.
     *
     * @param vendor The vendor ID.
     * @param product The product ID.
     * @return True when the bound attachment is attached with those IDs.
     */
    private boolean sharesBoundIds(int vendor, int product) {
        D bound = attached.get(boundPath);
        return bound != null && vendorOf.applyAsInt(bound) == vendor && productOf.applyAsInt(bound) == product;
    }

    /**
     * Reports the button changes between two masks. Caller holds the router's lock.
     *
     * @param before The previous mask.
     * @param after The new mask.
     */
    private void emit(int before, int after) {
        int changed = before ^ after;
        for (int slot = 0; slot < 32 && changed != 0; slot++) {
            if ((changed & (1 << slot)) != 0) {
                keys.key(slot, (after & (1 << slot)) != 0);
            }
        }
    }

    /**
     * Returns whether a key event's input device is the bound attachment's keyboard.
     *
     * @param vendor The vendor ID of the input device.
     * @param product The product ID of the input device.
     * @param keyboard Whether the input device reports a keyboard.
     * @param virtual Whether the input device is virtual, such as the on-screen keyboard.
     * @param boundPath The USB device path of the bound attachment.
     * @param attached The attached USB devices by path, from the latest enumeration.
     * @param vendorOf Reads the vendor ID of a USB device.
     * @param productOf Reads the product ID of a USB device.
     * @param <D> The USB device type.
     * @return True when the input device is a physical keyboard with the bound attachment's IDs and no other attached
     *         USB device shares those IDs.
     */
    static <D> boolean owns(int vendor, int product, boolean keyboard, boolean virtual, String boundPath,
            Map<String, D> attached, ToIntFunction<D> vendorOf, ToIntFunction<D> productOf) {
        D bound = boundPath == null ? null : attached.get(boundPath);
        if (!keyboard || virtual || bound == null
                || vendorOf.applyAsInt(bound) != vendor || productOf.applyAsInt(bound) != product) {
            return false;
        }
        return identical(boundPath, attached, vendorOf, productOf) == 0;
    }

    /**
     * Returns the number of other attached USB devices with the bound attachment's vendor and product IDs.
     *
     * @param boundPath The USB device path of the bound attachment.
     * @param attached The attached USB devices by path.
     * @param vendorOf Reads the vendor ID of a USB device.
     * @param productOf Reads the product ID of a USB device.
     * @param <D> The USB device type.
     * @return The number of attached devices other than the bound one that share its IDs; zero when it is not attached.
     */
    static <D> int identical(String boundPath, Map<String, D> attached, ToIntFunction<D> vendorOf,
            ToIntFunction<D> productOf) {
        D bound = boundPath == null ? null : attached.get(boundPath);
        if (bound == null) {
            return 0;
        }
        int vendor = vendorOf.applyAsInt(bound);
        int product = productOf.applyAsInt(bound);
        int count = 0;
        for (Map.Entry<String, D> entry : attached.entrySet()) {
            D other = entry.getValue();
            if (!entry.getKey().equals(boundPath) && vendorOf.applyAsInt(other) == vendor
                    && productOf.applyAsInt(other) == product) {
                count++;
            }
        }
        return count;
    }
}
