package net.majdata.majdataplay.androidcontroller;

/**
 * A verified match of one attached device to one controller profile: the device, the interfaces assigned to each
 * transport role and the profile's immutable defaults. Bindings are created by profiles and never open handles.
 */
final class ControllerBinding {
    /** The touch sensor stream (CDC). */
    static final int ROLE_TOUCH = 0;
    /** The IO4 button board (HID). */
    static final int ROLE_IO4 = 1;
    /** The LED board (CDC). */
    static final int ROLE_LED = 2;
    /** A raw HID input and output report channel decoded in Unity. */
    static final int ROLE_RAW_HID = 3;
    /** A USB keyboard interface whose keys Android delivers as key events. */
    static final int ROLE_KEYBOARD = 4;
    /** The number of roles. */
    private static final int ROLE_COUNT = 5;

    /** The profile identifier. */
    final String profileId;
    /** The bound device. */
    final UsbDeviceDescriptor device;
    /** The interfaces by role; null for an unused role. */
    private final InterfaceDescriptor[] roles = new InterfaceDescriptor[ROLE_COUNT];

    /**
     * Creates a binding without roles.
     *
     * @param profileId The profile identifier.
     * @param device The bound device.
     */
    ControllerBinding(String profileId, UsbDeviceDescriptor device) {
        this.profileId = profileId;
        this.device = device;
    }

    /**
     * Assigns an interface to a role.
     *
     * @param role The role.
     * @param descriptor The interface.
     * @return This binding.
     */
    ControllerBinding with(int role, InterfaceDescriptor descriptor) {
        roles[role] = descriptor;
        return this;
    }

    /**
     * Returns the interface of a role.
     *
     * @param role The role.
     * @return The interface, or null when the role is unused.
     */
    InterfaceDescriptor role(int role) {
        return roles[role];
    }

    /**
     * Returns whether a role is used.
     *
     * @param role The role.
     * @return True when an interface is assigned.
     */
    boolean has(int role) {
        return roles[role] != null;
    }
}
