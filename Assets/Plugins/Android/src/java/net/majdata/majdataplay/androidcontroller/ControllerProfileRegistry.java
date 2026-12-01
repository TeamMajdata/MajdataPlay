package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/**
 * The supported controller profiles. Recognition is deterministic and independent of opening handles; adding a
 * controller means registering another {@link ControllerProfile} here. maipico is not implemented: no verified
 * protocol description or device fixture is available yet.
 */
final class ControllerProfileRegistry {
    /** The registered profiles in priority order. */
    private final List<ControllerProfile> profiles;

    /**
     * Creates a registry.
     *
     * @param profiles The profiles in priority order.
     */
    ControllerProfileRegistry(List<ControllerProfile> profiles) {
        this.profiles = Collections.unmodifiableList(new ArrayList<>(profiles));
    }

    /**
     * Creates the registry of every supported controller.
     *
     * @return The default registry.
     */
    static ControllerProfileRegistry createDefault() {
        List<ControllerProfile> profiles = new ArrayList<>();
        profiles.add(new OniimaiProfile());
        profiles.add(new MaimollerProfile());
        return new ControllerProfileRegistry(profiles);
    }

    /**
     * Returns whether any profile may claim a device, before its descriptors are read with permission.
     *
     * @param descriptor The device.
     * @return True when the device is worth inspecting; other devices are never opened.
     */
    boolean candidate(UsbDeviceDescriptor descriptor) {
        for (ControllerProfile profile : profiles) {
            if (profile.candidate(descriptor)) {
                return true;
            }
        }
        return false;
    }

    /**
     * Returns the profile with an identifier.
     *
     * @param id The profile identifier.
     * @return The profile, or null.
     */
    ControllerProfile profile(String id) {
        for (ControllerProfile profile : profiles) {
            if (profile.id().equals(id)) {
                return profile;
            }
        }
        return null;
    }

    /**
     * Matches one device against every profile. A match wins; otherwise an ambiguous result, then a pending
     * permission, then unsupported.
     *
     * @param descriptor The device.
     * @return The combined result; never null.
     */
    ControllerMatch match(UsbDeviceDescriptor descriptor) {
        ControllerMatch best = ControllerMatch.NONE;
        for (ControllerProfile profile : profiles) {
            ControllerMatch result = profile.match(descriptor);
            if (result.kind == ControllerMatch.MATCH) {
                return result;
            }
            if (result.kind > best.kind) {
                best = result;
            }
        }
        return best;
    }

    /**
     * Selects the controller to use among the attached devices. The current verified controller is kept while it is
     * attached and still matches; otherwise the matching device with the lowest device path wins, so the choice does
     * not depend on enumeration order.
     *
     * @param devices The attached devices.
     * @param currentDevice The device path of the controller in use, or null.
     * @return The selected binding, or null when no device matches.
     */
    ControllerBinding select(List<UsbDeviceDescriptor> devices, String currentDevice) {
        ControllerBinding selected = null;
        for (UsbDeviceDescriptor device : devices) {
            ControllerMatch result = match(device);
            if (result.kind != ControllerMatch.MATCH) {
                continue;
            }
            if (device.deviceName.equals(currentDevice)) {
                return result.binding;
            }
            if (selected == null || device.deviceName.compareTo(selected.device.deviceName) < 0) {
                selected = result.binding;
            }
        }
        return selected;
    }

    /**
     * Summarizes why no controller was selected, as a status code for the dashboard.
     *
     * @param devices The attached devices.
     * @return {@link ControllerStatus#AMBIGUOUS_DEVICE}, {@link ControllerStatus#PERMISSION_REQUIRED},
     *         {@link ControllerStatus#UNSUPPORTED_DEVICE} for a prefiltered candidate that no profile accepts, or
     *         {@link ControllerStatus#WAITING_FOR_CONTROLLER}.
     */
    int unmatchedStatus(List<UsbDeviceDescriptor> devices) {
        int status = ControllerStatus.WAITING_FOR_CONTROLLER;
        for (UsbDeviceDescriptor device : devices) {
            if (!candidate(device)) {
                continue;
            }
            ControllerMatch result = match(device);
            if (result.kind == ControllerMatch.AMBIGUOUS) {
                return ControllerStatus.AMBIGUOUS_DEVICE;
            }
            if (result.kind == ControllerMatch.AWAITING_PERMISSION) {
                status = ControllerStatus.PERMISSION_REQUIRED;
            }
            else if (status == ControllerStatus.WAITING_FOR_CONTROLLER) {
                status = ControllerStatus.UNSUPPORTED_DEVICE;
            }
        }
        return status;
    }
}
