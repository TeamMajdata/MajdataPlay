package net.majdata.majdataplay.androidcontroller;

import java.util.HashMap;
import java.util.Map;
import java.util.Set;

/**
 * The full descriptors read with the USB permission, by attachment token. A complete probe is kept for the whole
 * attachment. An incomplete probe, such as when {@code openDevice()} returned null right after the permission was
 * granted or a HID report descriptor could not be read, is published as it is but probed again on a bounded, doubling
 * backoff, so a transient failure never excludes a controller for the lifetime of its attachment. After
 * {@link #MAX_ATTEMPTS} incomplete probes the last one is kept. Called on the I/O thread only. No Android dependency.
 */
final class UsbDescriptorProbes {
    /** The delay before the first repeated probe, in milliseconds. */
    static final long FIRST_RETRY_MS = 250;
    /** The longest delay between probes, in milliseconds. */
    static final long MAX_RETRY_MS = 4000;
    /** The most probes of one attachment; the last one is kept even when incomplete. */
    static final int MAX_ATTEMPTS = 6;

    /** The probe state of one attachment. */
    private static final class Probe {
        /** The latest descriptor. */
        UsbDeviceDescriptor descriptor;
        /** Whether the descriptor is kept for the attachment. */
        boolean settled;
        /** The number of probes so far. */
        int attempts;
        /** The time from which the next probe may run. */
        long dueAt;
    }

    /** The probe state by attachment token. */
    private final Map<Long, Probe> probes = new HashMap<>();

    /**
     * Returns the descriptor to publish for an attachment without probing it.
     *
     * @param attachment The attachment token.
     * @param nowMs The current monotonic time in milliseconds.
     * @return The kept or latest descriptor, or null when a probe is due now.
     */
    UsbDeviceDescriptor cached(long attachment, long nowMs) {
        Probe probe = probes.get(attachment);
        if (probe == null || (!probe.settled && nowMs >= probe.dueAt)) {
            return null;
        }
        return probe.descriptor;
    }

    /**
     * Records the result of a probe.
     *
     * @param attachment The attachment token.
     * @param descriptor The probed descriptor.
     * @param nowMs The current monotonic time in milliseconds.
     * @return The delay until the next probe in milliseconds, or zero when the descriptor is kept.
     */
    long record(long attachment, UsbDeviceDescriptor descriptor, long nowMs) {
        Probe probe = probes.get(attachment);
        if (probe == null) {
            probe = new Probe();
            probes.put(attachment, probe);
        }
        probe.descriptor = descriptor;
        probe.attempts++;
        if (descriptor.complete || probe.attempts >= MAX_ATTEMPTS) {
            probe.settled = true;
            return 0;
        }
        long delay = Math.min(MAX_RETRY_MS, FIRST_RETRY_MS << Math.min(probe.attempts - 1, 16));
        probe.dueAt = nowMs + delay;
        return delay;
    }

    /**
     * Forgets the probes of attachments that are gone.
     *
     * @param attached The attachment tokens still attached.
     */
    void retain(Set<Long> attached) {
        probes.keySet().retainAll(attached);
    }

    /**
     * Returns the number of probes of an attachment.
     *
     * @param attachment The attachment token.
     * @return The count, zero before the first probe.
     */
    int attempts(long attachment) {
        Probe probe = probes.get(attachment);
        return probe == null ? 0 : probe.attempts;
    }
}
