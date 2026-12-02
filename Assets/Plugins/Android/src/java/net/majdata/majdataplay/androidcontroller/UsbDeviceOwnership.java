package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * The process-wide ownership of attached USB devices across controller hosts, such as the host of a replaced Activity
 * or of a session switched off and on again. A binding claims its device before it opens any handle and owns it until
 * every handle of the binding was released, including the terminal steps of its teardown, however long they take. A
 * descriptor probe, which opens the device as well, claims it for the duration of its read. A claim of another binding
 * or probe meanwhile never blocks a thread: it is parked, and its resume action runs once the owner released the
 * device. A parked claim ends without running when its own binding is released first. Thread-safe; resume actions run
 * outside the lock on the releasing thread. No Android dependency.
 */
final class UsbDeviceOwnership {
    /** The ownership shared by every host of the process. */
    static final UsbDeviceOwnership PROCESS = new UsbDeviceOwnership();

    /** The owner of each claimed device, by device path. */
    private final Map<String, Object> owners = new HashMap<>();
    /** The parked claims of each device in arrival order, by device path, with their resume actions. */
    private final Map<String, Map<Object, Runnable>> parked = new HashMap<>();

    /**
     * Claims a device for an owner.
     *
     * @param device The device path.
     * @param owner The claiming owner, such as a binding.
     * @param resume Runs once, outside the lock, when the current owner released the device, unless the claim ended
     *               first; it should claim again.
     * @return True when the owner holds the device now; false when another owner holds it and the claim was parked.
     */
    synchronized boolean claim(String device, Object owner, Runnable resume) {
        Object current = owners.get(device);
        if (current == null || current == owner) {
            owners.put(device, owner);
            Map<Object, Runnable> waiting = parked.get(device);
            if (waiting != null) {
                waiting.remove(owner);
            }
            return true;
        }
        parked.computeIfAbsent(device, ignored -> new LinkedHashMap<>()).put(owner, resume);
        return false;
    }

    /**
     * Ends an owner's hold on a device and its parked claim, if any. When the owner held the device, the parked claims
     * of other owners resume.
     *
     * @param device The device path.
     * @param owner The owner.
     */
    void release(String device, Object owner) {
        List<Runnable> resumed = new ArrayList<>();
        synchronized (this) {
            Map<Object, Runnable> waiting = parked.get(device);
            if (waiting != null) {
                waiting.remove(owner);
            }
            if (owners.get(device) != owner) {
                if (waiting != null && waiting.isEmpty()) {
                    parked.remove(device);
                }
                return;
            }
            owners.remove(device);
            if (waiting != null) {
                resumed.addAll(waiting.values());
                parked.remove(device);
            }
        }
        for (Runnable action : resumed) {
            action.run();
        }
    }

    /**
     * Ends every parked claim of an owner, such as the descriptor probes of a destroyed host. Devices the owner holds
     * stay held.
     *
     * @param owner The owner.
     */
    synchronized void abandon(Object owner) {
        parked.values().removeIf(waiting -> {
            waiting.remove(owner);
            return waiting.isEmpty();
        });
    }

    /**
     * Returns the owner of a device.
     *
     * @param device The device path.
     * @return The owner, or null when the device is free.
     */
    synchronized Object owner(String device) {
        return owners.get(device);
    }

    /**
     * Returns whether an owner's claim of a device is parked.
     *
     * @param device The device path.
     * @param owner The owner.
     * @return True while the claim waits for the device.
     */
    synchronized boolean parked(String device, Object owner) {
        Map<Object, Runnable> waiting = parked.get(device);
        return waiting != null && waiting.containsKey(owner);
    }
}
