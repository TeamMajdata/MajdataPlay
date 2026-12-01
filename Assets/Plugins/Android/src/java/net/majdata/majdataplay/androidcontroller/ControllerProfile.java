package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;

/**
 * A supported controller family: its recognition rules, transports, protocol and immutable defaults. Recognition is a
 * pure function of a {@link UsbDeviceDescriptor}; opening handles is separate. New controllers are added by
 * registering another profile in {@link ControllerProfileRegistry} without changing the host.
 */
abstract class ControllerProfile {
    /**
     * Returns the stable profile identifier reported to Unity.
     *
     * @return The identifier, such as {@code oniimai}.
     */
    abstract String id();

    /**
     * Returns whether a device is worth inspecting further, before its descriptors are read with permission. Devices
     * that no profile prefilters are never opened.
     *
     * @param descriptor The device, possibly without strings.
     * @return True when the device may be this profile's controller.
     */
    abstract boolean candidate(UsbDeviceDescriptor descriptor);

    /**
     * Matches a device descriptor.
     *
     * @param descriptor The device.
     * @return The match result; never null.
     */
    abstract ControllerMatch match(UsbDeviceDescriptor descriptor);

    /**
     * Opens the transports of a binding.
     *
     * @param binding The verified binding of this profile.
     * @param transports Opens USB transports for the bound device.
     * @param sink Receives input and failures from reader threads.
     * @return The open connection.
     * @throws IOException An input transport could not be opened; nothing stays open.
     */
    abstract ControllerConnection open(ControllerBinding binding, UsbTransports transports, ControllerSink sink)
            throws IOException;
}
