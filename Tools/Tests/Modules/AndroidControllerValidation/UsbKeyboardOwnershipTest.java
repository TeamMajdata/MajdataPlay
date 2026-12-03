package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Checks that only the bound attachment's keyboard presses game buttons: an unselected controller with the same vendor
 * and product IDs never sets a button of the bound one, while a single attached controller keeps its keys. A newly
 * attached identical controller presses no button while its enumeration is still queued, and its attachment releases
 * every button the bound controller held, so none stays held once its key-up is no longer routed.
 */
public final class UsbKeyboardOwnershipTest {
    /** The number of passed checks. */
    private static int checks;
    /** The vendor ID of the identical controllers. */
    private static final int VENDOR = 0x0CA3;
    /** The product ID of the identical controllers. */
    private static final int PRODUCT = 0x0021;
    /** The Android key code routed to A1. */
    private static final int KEY_A1 = 51;

    /**
     * Records one check.
     *
     * @param ok Whether the check passed.
     * @param message The failure message.
     */
    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /** A substitute attached USB device. */
    private static final class Device {
        /** The vendor ID. */
        final int vendor;
        /** The product ID. */
        final int product;

        /**
         * Creates a device.
         *
         * @param vendor The vendor ID.
         * @param product The product ID.
         */
        Device(int vendor, int product) {
            this.vendor = vendor;
            this.product = product;
        }
    }

    /**
     * Routes one key press the way {@code UsbControllerHost.handleKey} does.
     *
     * @param router The bound controller's keyboard router.
     * @param inputDevice The Android input device ID of the event.
     * @param vendor The vendor ID of the event's input device.
     * @param product The product ID of the event's input device.
     * @param attached The attached USB devices by path.
     * @return True when the host consumed the key as a game button.
     */
    private static boolean press(KeyboardState router, int inputDevice, int vendor, int product,
            Map<String, Device> attached) {
        if (!UsbKeyboardOwnership.owns(vendor, product, true, false, "/dev/bus/usb/001/004", attached,
                device -> device.vendor, device -> device.product)) {
            return false;
        }
        return router.route(inputDevice, KEY_A1, true, 0, true, false);
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        Map<String, Device> attached = new LinkedHashMap<>();
        attached.put("/dev/bus/usb/001/004", new Device(VENDOR, PRODUCT));
        KeyboardState router = new KeyboardState(new int[]{KEY_A1}, new int[]{0});
        check(press(router, 7, VENDOR, PRODUCT, attached) && router.mask() == 1,
            "the single attached controller's keyboard presses A1");
        router.clear();

        // An identical controller at 001/005 is attached but not selected; its key events carry the same IDs.
        attached.put("/dev/bus/usb/001/005", new Device(VENDOR, PRODUCT));
        check(UsbKeyboardOwnership.identical("/dev/bus/usb/001/004", attached, device -> device.vendor,
            device -> device.product) == 1, "the unselected controller shares the bound attachment's IDs");
        check(!press(router, 8, VENDOR, PRODUCT, attached), "a key that may come from 001/005 is not consumed");
        check(router.mask() == 0, "a key from 001/005 never sets A1 on the bound 001/004");
        check(!press(router, 7, VENDOR, PRODUCT, attached) && router.mask() == 0,
            "while the two cannot be told apart, no keyboard with those IDs presses buttons");

        attached.remove("/dev/bus/usb/001/005");
        check(press(router, 7, VENDOR, PRODUCT, attached) && router.mask() == 1,
            "once 001/005 is detached the bound controller's keys route again");
        router.clear();

        check(!UsbKeyboardOwnership.owns(0x1234, PRODUCT, true, false, "/dev/bus/usb/001/004", attached,
            device -> device.vendor, device -> device.product), "a keyboard with other IDs is not owned");
        check(!UsbKeyboardOwnership.owns(VENDOR, PRODUCT, true, true, "/dev/bus/usb/001/004", attached,
            device -> device.vendor, device -> device.product), "a virtual keyboard is not owned");
        check(!UsbKeyboardOwnership.owns(VENDOR, PRODUCT, false, false, "/dev/bus/usb/001/004", attached,
            device -> device.vendor, device -> device.product), "an input device without a keyboard is not owned");
        attached.clear();
        attached.put("/dev/bus/usb/001/005", new Device(VENDOR, PRODUCT));
        check(!UsbKeyboardOwnership.owns(VENDOR, PRODUCT, true, false, "/dev/bus/usb/001/004", attached,
            device -> device.vendor, device -> device.product),
            "an identical controller never owns the keys of a bound attachment that is no longer attached");
        hotPluggedDuplicate();
        System.out.println("UsbKeyboardOwnership: " + checks + " checks passed");
    }

    /** The bound attachment's path. */
    private static final String BOUND = "/dev/bus/usb/001/004";
    /** The path of the identical controller attached later. */
    private static final String DUPLICATE = "/dev/bus/usb/001/005";

    /**
     * Creates the keyboard ownership of a binding to {@link #BOUND} that routes {@link #KEY_A1} to A1.
     *
     * @param live The USB devices attached right now, which the ownership reads.
     * @param events Receives each button change as the slot, negated plus one for a release.
     * @return The ownership.
     */
    private static UsbKeyboardOwnership<Device> bind(Map<String, Device> live, List<Integer> events) {
        // Like UsbManager.getDeviceList(), every read returns a new map of the devices attached right then.
        return new UsbKeyboardOwnership<>(BOUND, new KeyboardState(new int[]{KEY_A1}, new int[]{0}),
                () -> new LinkedHashMap<>(live),
                device -> device.vendor, device -> device.product, (slot, down) -> events.add(down ? slot : -slot - 1));
    }

    /**
     * Routes one A1 key event of a keyboard with the identical controllers' IDs.
     *
     * @param owner The binding's keyboard ownership.
     * @param inputDevice The Android input device ID of the event.
     * @param down Whether this is a key-down.
     * @return True when the key was consumed as a game button.
     */
    private static boolean key(UsbKeyboardOwnership<Device> owner, int inputDevice, boolean down) {
        return owner.route(VENDOR, PRODUCT, true, false, inputDevice, KEY_A1, down, 0, false);
    }

    /** Codex round 12 case: an identical controller is attached while the bound one is in use. */
    private static void hotPluggedDuplicate() {
        // 001/004 is bound; 001/005 is attached, but the host's enumeration that would list it is still queued.
        Map<String, Device> enumerated = new LinkedHashMap<>();
        enumerated.put(BOUND, new Device(VENDOR, PRODUCT));
        Map<String, Device> live = new LinkedHashMap<>(enumerated);
        List<Integer> events = new ArrayList<>();
        UsbKeyboardOwnership<Device> owner = bind(live, events);
        check(key(owner, 7, true) && owner.router().mask() == 1 && events.equals(List.of(0)),
            "the single attached controller presses A1");
        check(key(owner, 7, false) && owner.router().mask() == 0 && events.equals(List.of(0, -1)),
            "its key-up releases A1");
        events.clear();

        live.put(DUPLICATE, new Device(VENDOR, PRODUCT));
        check(UsbKeyboardOwnership.owns(VENDOR, PRODUCT, true, false, BOUND, enumerated, device -> device.vendor,
            device -> device.product), "the queued enumeration alone would still route the duplicate's keys");
        check(!key(owner, 8, true), "a key-down from 001/005 is not consumed");
        check(owner.router().mask() == 0 && events.isEmpty(), "a key-down from 001/005 presses no A1: " + events);
        check(!key(owner, 8, false) && owner.router().mask() == 0 && events.isEmpty(),
            "its key-up changes nothing");

        // A1 is held on 001/004 when 001/005 attaches: the attach releases it at once.
        live.remove(DUPLICATE);
        check(owner.recheck(), "the detach of 001/005 makes the bound keyboard distinct again");
        check(key(owner, 7, true) && owner.router().mask() == 1 && events.equals(List.of(0)),
            "001/004 holds A1");
        live.put(DUPLICATE, new Device(VENDOR, PRODUCT));
        check(!owner.recheck(), "the attach of 001/005 makes the bound keyboard ambiguous");
        check(owner.router().mask() == 0 && events.equals(List.of(0, -1)), "the held A1 is released at once");
        check(!key(owner, 7, false) && owner.router().mask() == 0 && events.equals(List.of(0, -1)),
            "the later key-up of 001/004 changes nothing");

        // Without a recheck, such as before the attach broadcast arrives, the next key-down releases the held A1.
        live.remove(DUPLICATE);
        owner.recheck();
        events.clear();
        check(key(owner, 7, true) && events.equals(List.of(0)), "001/004 holds A1 again");
        live.put(DUPLICATE, new Device(VENDOR, PRODUCT));
        check(!key(owner, 8, true), "a key-down from 001/005 is not consumed");
        check(owner.router().mask() == 0 && events.equals(List.of(0, -1)),
            "the first key-down after the attach releases the held A1: " + events);

        // A failed read of the attached devices routes no key.
        UsbKeyboardOwnership<Device> failing = new UsbKeyboardOwnership<>(BOUND,
            new KeyboardState(new int[]{KEY_A1}, new int[]{0}), () -> {
                throw new IllegalStateException("binder failed");
            }, device -> device.vendor, device -> device.product, (slot, down) -> events.add(slot));
        check(!failing.route(VENDOR, PRODUCT, true, false, 7, KEY_A1, true, 0, false)
            && failing.router().mask() == 0, "a failed read of the attached devices routes no key");
    }
}
