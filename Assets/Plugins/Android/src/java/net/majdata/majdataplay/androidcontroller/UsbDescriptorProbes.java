package net.majdata.majdataplay.androidcontroller;

import java.util.HashMap;
import java.util.Map;
import java.util.Set;

/**
 * The full descriptors read with the USB permission, by attachment token. A complete probe is kept for the whole
 * attachment. An incomplete probe, such as when {@code openDevice()} returned null right after the permission was
 * granted or a HID report descriptor could not be read, is published as it is but probed again on a bounded, doubling
 * backoff, so a transient failure never excludes a controller for the lifetime of its attachment. After
 * {@link #MAX_ATTEMPTS} incomplete probes the last one is kept. Every incomplete probe keeps its own retry deadline,
 * and {@link #nextRetryDelay(long)} returns the earliest one across all of them, so staggered incomplete probes of
 * several attachments each retry on schedule. A probe opens the device, so {@link #probe} runs it only as the owner of
 * the device in the process-wide {@link UsbDeviceOwnership}: while a binding of any host owns the device, such as the
 * binding of a replaced Activity still running its terminal steps, the device is never opened for a probe, no attempt
 * is counted, and the probe runs once that binding released the device. A paused host never opens a device for a
 * probe either: the probe waits for the host's resume, which enumerates again. A probe parked on the device's owner or
 * on the resume waits for that event alone, never for a retry deadline, so {@link #nextRetryDelay(long)} leaves it out
 * and an overdue parked probe never makes the host enumerate again and again. A kept descriptor that the open plan's
 * recheck found outdated is replaced by that recheck's complete read ({@link #recheck}), so the next selection sees
 * the current layout instead of the stale one. Called on the I/O thread only. No Android dependency.
 */
final class UsbDescriptorProbes {
    /** Reads the full descriptor of a device; opens the device. */
    interface Describer {
        /**
         * Reads the descriptor.
         *
         * @return The descriptor, marked incomplete when not everything could be read.
         */
        UsbDeviceDescriptor describe();
    }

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
        /**
         * Whether the due probe waits for the release of the device by its owner or for the host's resume rather than
         * for a deadline; the next probe that runs ends it.
         */
        boolean parked;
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
     * Returns the descriptor to publish for a permitted attachment, probing the device when a probe is due, the host
     * is resumed and the device is free. The probe holds the device's ownership while it reads, so no binding opens
     * the device meanwhile. While the host is paused, or another owner holds the device, the probe is parked: the
     * device is never opened, no attempt is counted, and no retry deadline runs for it. A probe parked on the owner
     * runs {@code resume} once the owner released the device; a probe parked on the pause runs from the enumeration of
     * the host's resume.
     *
     * @param ownership The process-wide device ownership.
     * @param device The device path.
     * @param prober The owner that claims the device for probes, one per host.
     * @param attachment The attachment token.
     * @param nowMs The current monotonic time in milliseconds.
     * @param resumed Whether the host is resumed, so it may open the device; false parks a due probe until the resume.
     * @param describer Reads the descriptor; opens the device.
     * @param resume Runs once, outside the ownership lock, when a probe parked on the owner may run; it should
     *               enumerate again.
     * @return The kept, probed or latest descriptor; null when the probe was parked before any probe of the attachment
     *         completed, so nothing can be published yet.
     */
    UsbDeviceDescriptor probe(UsbDeviceOwnership ownership, String device, Object prober, long attachment, long nowMs,
                              boolean resumed, Describer describer, Runnable resume) {
        UsbDeviceDescriptor kept = cached(attachment, nowMs);
        if (kept != null) {
            return kept;
        }
        Probe probe = probes.computeIfAbsent(attachment, ignored -> new Probe());
        // Checked before the claim, so a paused host never takes the device either; the resume enumerates again.
        if (!resumed || !ownership.claim(device, prober, resume)) {
            probe.parked = true;
            return probe.descriptor;
        }
        probe.parked = false;
        try {
            UsbDeviceDescriptor full = describer.describe();
            record(attachment, full, nowMs);
            return full;
        }
        finally {
            ownership.release(device, prober);
        }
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
     * Rechecks an open plan against the descriptor its binding just read while it owned the device, see
     * {@link UsbOpenPlan#validate(UsbDeviceDescriptor, Set)}. When the plan is rejected and that read is complete, the
     * device's layout changed while it stayed attached: the read replaces the attachment's kept descriptor, so the
     * next enumeration publishes it and the managed side plans for the current layout instead of selecting the kept
     * one again, without opening the device for another probe. An incomplete read proves no lasting change and
     * replaces nothing; it fails like any transient open failure.
     *
     * @param plan The open plan.
     * @param fresh The descriptor read by the plan's binding.
     * @param requiredLayouts The HID interfaces whose report layouts are required.
     * @return Null when the plan is executable, otherwise the reason.
     */
    String recheck(UsbOpenPlan plan, UsbDeviceDescriptor fresh, Set<Integer> requiredLayouts) {
        String invalid = plan.validate(fresh, requiredLayouts);
        Probe probe = probes.get(plan.attachment);
        if (invalid != null && fresh.complete && probe != null) {
            probe.descriptor = fresh;
            probe.settled = true;
            probe.parked = false;
        }
        return invalid;
    }

    /**
     * Forgets the probes of attachments that are gone or no longer probed, such as a candidate whose permission was
     * revoked; a later probe of it starts afresh.
     *
     * @param attached The attachment tokens still attached and probed.
     */
    void retain(Set<Long> attached) {
        probes.keySet().retainAll(attached);
    }

    /**
     * Returns when the host's single probe callback must run: at the earliest retry deadline of every incomplete
     * probe, so a probe that settles never leaves another one in its backoff without a callback. A parked probe has no
     * deadline: the release of its device or the host's resume wakes it, so an overdue parked probe never schedules
     * an immediate callback again and again.
     *
     * @param nowMs The current monotonic time in milliseconds.
     * @return The delay until the earliest retry deadline, at least one millisecond; zero when every probe settled or
     *         is parked.
     */
    long nextRetryDelay(long nowMs) {
        long earliest = Long.MAX_VALUE;
        for (Probe probe : probes.values()) {
            if (!probe.settled && !probe.parked) {
                earliest = Math.min(earliest, probe.dueAt);
            }
        }
        return earliest == Long.MAX_VALUE ? 0 : Math.max(1, earliest - nowMs);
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

    /**
     * Returns whether the due probe of an attachment is parked on its device's owner or on the host's resume.
     *
     * @param attachment The attachment token.
     * @return True while parked.
     */
    boolean parked(long attachment) {
        Probe probe = probes.get(attachment);
        return probe != null && probe.parked;
    }
}
