package net.majdata.majdataplay.androidcontroller;

import java.util.LinkedHashMap;
import java.util.Map;

/**
 * Checks that only the bound attachment's keyboard presses game buttons: an unselected controller with the same vendor
 * and product IDs never sets a button of the bound one, while a single attached controller keeps its keys.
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
        System.out.println("UsbKeyboardOwnership: " + checks + " checks passed");
    }
}
