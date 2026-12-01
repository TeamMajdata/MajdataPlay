package net.majdata.majdataplay.androidcontroller;

import android.hardware.usb.UsbDevice;
import android.hardware.usb.UsbManager;

/** Opens USB transports for one bound device. */
final class UsbTransports {
    /** Android's USB manager. */
    final UsbManager manager;
    /** The bound device. */
    final UsbDevice device;

    /**
     * Creates the transport factory of a device.
     *
     * @param manager Android's USB manager.
     * @param device The bound device.
     */
    UsbTransports(UsbManager manager, UsbDevice device) {
        this.manager = manager;
        this.device = device;
    }

    /**
     * Returns the port of a bound interface.
     *
     * @param descriptor The interface.
     * @param name A diagnostic name.
     * @return The port.
     */
    UsbIo.Port port(InterfaceDescriptor descriptor, String name) {
        return new UsbIo.Port(device, descriptor.id, descriptor.isHid(), name);
    }
}
