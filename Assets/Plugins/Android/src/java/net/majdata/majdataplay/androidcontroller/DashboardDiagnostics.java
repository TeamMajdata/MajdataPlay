package net.majdata.majdataplay.androidcontroller;

import java.util.concurrent.atomic.AtomicLong;
import java.util.function.IntSupplier;
import java.util.function.LongSupplier;

/**
 * The controller diagnostics the phone dashboard shows, published by Unity with {@code publishDiagnostics(...)}. Unity
 * decodes every controller, so Java only keeps its latest normalized snapshot: it is accepted only for the live
 * external dashboard's token and the current binding, and it is cleared locally when the dashboard goes away. Reads
 * are side-effect free and never consume input queued for the game; held state and connection flags expire at the
 * deadlines Unity supplied, even when Unity stalls. No Android dependency.
 */
final class DashboardDiagnostics implements DashboardInputSource {
    /** The flag of a live touch source. */
    static final int FLAG_TOUCH = 1;
    /** The flag of a live button source. */
    static final int FLAG_BUTTONS = 2;
    /** The flag of input gated until every control is released. */
    static final int FLAG_GATED = 4;
    /** The flag of connected lights. */
    static final int FLAG_LIGHTS = 8;
    /** The managed button slot of P1. */
    static final int P1_SLOT = 9;
    /** The dashboard bit of P1. */
    static final int P1_BIT = 8;
    /** The mask of the 34 physical touch sensors. */
    static final long TOUCH_MASK = (1L << 34) - 1;

    /** The source of dashboard tokens; process-wide, so a recreated dashboard never reuses one. */
    private static final AtomicLong NEXT_TOKEN = new AtomicLong();

    /** Returns the current binding generation. */
    private final LongSupplier binding;
    /** Returns the transport status, shown while no snapshot is valid. */
    private final IntSupplier transportStatus;
    /** The token of the live external dashboard, or zero. */
    private volatile long token;
    /** The latest accepted snapshot, or null. */
    private volatile Snapshot snapshot;

    /** One immutable published snapshot. */
    private static final class Snapshot {
        /** The dashboard token it was published for. */
        final long token;
        /** The binding generation it describes. */
        final long binding;
        /** The held physical touch sensors. */
        final long touch;
        /** The held buttons by managed slot. */
        final int buttons;
        /** The {@code FLAG_*} flags. */
        final int flags;
        /** The controller status code. */
        final int status;
        /** The time until which the touch state and flag are valid. */
        final long touchUntil;
        /** The time until which the button state and flag are valid. */
        final long buttonsUntil;

        /**
         * Creates a snapshot.
         *
         * @param token The dashboard token.
         * @param binding The binding generation.
         * @param touch The held touch sensors.
         * @param buttons The held buttons.
         * @param flags The flags.
         * @param status The status code.
         * @param touchUntil The touch deadline.
         * @param buttonsUntil The button deadline.
         */
        Snapshot(long token, long binding, long touch, int buttons, int flags, int status, long touchUntil,
                 long buttonsUntil) {
            this.token = token;
            this.binding = binding;
            this.touch = touch;
            this.buttons = buttons;
            this.flags = flags;
            this.status = status;
            this.touchUntil = touchUntil;
            this.buttonsUntil = buttonsUntil;
        }
    }

    /**
     * Creates the diagnostics of one USB host.
     *
     * @param binding Returns the current binding generation.
     * @param transportStatus Returns the transport status.
     */
    DashboardDiagnostics(LongSupplier binding, IntSupplier transportStatus) {
        this.binding = binding;
        this.transportStatus = transportStatus;
    }

    /**
     * Activates a newly shown dashboard with a new token, or deactivates it. Deactivation clears the snapshot.
     *
     * @param active Whether the external dashboard is shown.
     * @return The new token, or zero when deactivated.
     */
    long activate(boolean active) {
        snapshot = null;
        token = active ? NEXT_TOKEN.incrementAndGet() : 0;
        return token;
    }

    @Override
    public void dashboardActive(boolean active) {
        activate(active);
    }

    /**
     * Returns the token of the live external dashboard, which Unity sees in every batch.
     *
     * @return The token, or zero while no dashboard is shown.
     */
    long token() {
        return token;
    }

    /**
     * Accepts a snapshot from Unity.
     *
     * @param dashboard The token Unity saw in its batch.
     * @param generation The binding generation the snapshot describes.
     * @param touch The held physical touch sensors, bits 0 to 33.
     * @param buttons The held buttons by managed slot, bits 0 to 11.
     * @param flags The {@code FLAG_*} flags.
     * @param status The controller status code.
     * @param touchUntil The uptime until which the touch state is valid.
     * @param buttonsUntil The uptime until which the button state is valid.
     * @return True when accepted; false for a stale token or binding.
     */
    boolean publish(long dashboard, long generation, long touch, int buttons, int flags, int status, long touchUntil,
                    long buttonsUntil) {
        long live = token;
        if (dashboard == 0 || dashboard != live || generation != binding.getAsLong()) {
            return false;
        }
        snapshot = new Snapshot(dashboard, generation, touch & TOUCH_MASK, buttons, flags, status, touchUntil,
                buttonsUntil);
        return true;
    }

    /**
     * Returns the snapshot that is valid now.
     *
     * @return The snapshot of the live token and binding, or null.
     */
    private Snapshot valid() {
        Snapshot current = snapshot;
        if (current == null || current.token != token || current.binding != binding.getAsLong()) {
            return null;
        }
        return current;
    }

    @Override
    public long[] diagnostic(long now) {
        long[] frame = new long[4];
        Snapshot current = valid();
        if (current == null) {
            return frame;
        }
        boolean touchValid = now <= current.touchUntil;
        boolean buttonsValid = now <= current.buttonsUntil;
        if (touchValid) {
            frame[1] = current.touch;
        }
        if (buttonsValid) {
            frame[0] = project(current.buttons);
        }
        frame[2] = (current.flags & FLAG_GATED) != 0 ? 1 : 0;
        frame[3] = ((current.flags & FLAG_TOUCH) != 0 && touchValid ? 1 : 0)
                | ((current.flags & FLAG_BUTTONS) != 0 && buttonsValid ? 2 : 0);
        return frame;
    }

    @Override
    public int status() {
        Snapshot current = valid();
        return current == null ? transportStatus.getAsInt() : current.status;
    }

    @Override
    public boolean lightsConnected() {
        Snapshot current = valid();
        return current != null && (current.flags & FLAG_LIGHTS) != 0;
    }

    /**
     * Projects held buttons by managed slot onto the dashboard layout: ring slots 0 to 7 stay, P1 at slot 9 moves to
     * bit 8.
     *
     * @param buttons The held buttons by managed slot.
     * @return The dashboard button bits.
     */
    static long project(int buttons) {
        long result = buttons & 0xFF;
        if ((buttons & (1 << P1_SLOT)) != 0) {
            result |= 1L << P1_BIT;
        }
        return result;
    }
}
