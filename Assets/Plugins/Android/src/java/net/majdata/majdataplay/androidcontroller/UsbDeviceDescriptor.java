package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/**
 * A plain snapshot of one attached USB device, built from Android's USB host API or directly by tests. Profiles match
 * descriptors without opening handles.
 */
final class UsbDeviceDescriptor {
    /** The device path, such as {@code /dev/bus/usb/001/004}, which identifies the attachment. */
    final String deviceName;
    /** The USB vendor ID. */
    final int vendorId;
    /** The USB product ID. */
    final int productId;
    /** The manufacturer string, or null while it cannot be read. */
    final String manufacturer;
    /** The product string, or null while it cannot be read. */
    final String product;
    /** Whether the app holds the USB permission, so strings and HID report descriptors were readable. */
    final boolean permitted;
    /** The interfaces of the active configuration. */
    final List<InterfaceDescriptor> interfaces;
    /**
     * Whether everything the permission makes readable was read. False for a permitted probe whose device could not
     * be opened or whose HID report descriptors could not be read; such a probe is repeated.
     */
    final boolean complete;

    /**
     * Creates a complete descriptor.
     *
     * @param deviceName The device path.
     * @param vendorId The USB vendor ID.
     * @param productId The USB product ID.
     * @param manufacturer The manufacturer string, or null.
     * @param product The product string, or null.
     * @param permitted Whether the USB permission is granted.
     * @param interfaces The interfaces of the active configuration.
     */
    UsbDeviceDescriptor(String deviceName, int vendorId, int productId, String manufacturer, String product,
                        boolean permitted, List<InterfaceDescriptor> interfaces) {
        this(deviceName, vendorId, productId, manufacturer, product, permitted, interfaces, true);
    }

    /**
     * Creates a descriptor.
     *
     * @param deviceName The device path.
     * @param vendorId The USB vendor ID.
     * @param productId The USB product ID.
     * @param manufacturer The manufacturer string, or null.
     * @param product The product string, or null.
     * @param permitted Whether the USB permission is granted.
     * @param interfaces The interfaces of the active configuration.
     * @param complete Whether everything the permission makes readable was read.
     */
    UsbDeviceDescriptor(String deviceName, int vendorId, int productId, String manufacturer, String product,
                        boolean permitted, List<InterfaceDescriptor> interfaces, boolean complete) {
        this.deviceName = deviceName;
        this.vendorId = vendorId;
        this.productId = productId;
        this.manufacturer = manufacturer;
        this.product = product;
        this.permitted = permitted;
        this.interfaces = Collections.unmodifiableList(new ArrayList<>(interfaces));
        this.complete = complete;
    }

    /**
     * Returns the interfaces with alternate setting zero and the given interface number.
     *
     * @param id The interface number.
     * @return The matching interfaces; more than one means a malformed or ambiguous descriptor.
     */
    List<InterfaceDescriptor> byId(int id) {
        List<InterfaceDescriptor> result = new ArrayList<>();
        for (InterfaceDescriptor descriptor : interfaces) {
            if (descriptor.id == id && descriptor.alternateSetting == 0) {
                result.add(descriptor);
            }
        }
        return result;
    }
}
