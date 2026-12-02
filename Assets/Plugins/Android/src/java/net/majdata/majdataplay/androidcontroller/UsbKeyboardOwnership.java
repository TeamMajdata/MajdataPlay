package net.majdata.majdataplay.androidcontroller;

import java.util.Map;
import java.util.function.ToIntFunction;

/**
 * Decides whether a key event's Android input device is the keyboard of the bound USB attachment. No Android
 * dependencies, so the rules can be tested without a device.
 *
 * <p>Android's public {@code InputDevice} API exposes no USB location on API 25 to 36: its vendor and product IDs
 * are the only link to a {@code UsbDevice}. A keyboard therefore belongs to the bound attachment only while that
 * attachment is the single attached USB device with those IDs. With two identical controllers attached, the keys of
 * either could come from the unselected one, so neither is routed: an unselected controller never presses buttons on
 * the selected one.
 */
final class UsbKeyboardOwnership {
    private UsbKeyboardOwnership() {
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
