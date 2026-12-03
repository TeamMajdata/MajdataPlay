package net.majdata.majdataplay.androidcontroller;

import java.util.function.BooleanSupplier;
import java.util.function.LongConsumer;

/**
 * Separates a live stop of the external route from the engine shutdown of its Activity. No Android dependencies.
 *
 * <p>While <em>live</em>, the display owner may open external routes. A <em>stopped</em> owner, after the user switched
 * the feature off while the Activity keeps running, opens no route but still drives its {@link SurfaceRetirement}: the
 * owning player's {@link PlayerFence} acknowledgements release the retired surfaces, refused detaches are retried, and
 * once nothing waits any more the owner reports itself drained exactly once. A <em>destroyed</em> owner, whose Activity
 * is being destroyed, ignores acknowledgements and retries; its surfaces wait for {@link #finishDestroy()} after the
 * engine shut down.
 *
 * <p>Every route the shared player confirmed for this owner is passed on to the stopped owners of the same Activity
 * ({@link #routeConfirmedElsewhere(long, long)}): a fence acknowledgement, and a committed hand-off, whose route the
 * player already confirmed before the commit, so a lost post-commit fence never strands them.
 *
 * <p>UI thread only.
 */
final class RouteLifecycle {
    /**
     * The delay before a stopped owner checks again whether it may issue detaches, while a newer session of the same
     * Activity owns the player's route, in milliseconds.
     */
    static final long BLOCKED_RECHECK_MS = SurfaceRetirement.ACK_TIMEOUT_MS;

    /** The surfaces of this owner that wait for release. */
    private final SurfaceRetirement retirement;
    /** Passes a route the shared player confirmed for this owner on to the stopped owners of the same Activity. */
    private final LongConsumer routeApplied;
    /** Whether the route was stopped while the Activity keeps running. */
    private boolean stopped;
    /** Whether the Activity's engine is shutting down. */
    private boolean destroyed;
    /** Runs once when a stopped owner drained, or null. */
    private Runnable onDrained;
    /** Returns whether a stopped owner may still issue detaches on its player. */
    private BooleanSupplier routeFree = () -> true;

    /**
     * Creates a live lifecycle.
     *
     * @param retirement The surfaces of this owner that wait for release.
     * @param routeApplied Passes an epoch of this owner that the shared player confirmed on to the stopped owners of
     *                     the same Activity, which release the surfaces they retired before it.
     */
    RouteLifecycle(SurfaceRetirement retirement, LongConsumer routeApplied) {
        this.retirement = retirement;
        this.routeApplied = routeApplied;
    }

    /**
     * Returns whether the owner may open external routes.
     *
     * @return True until {@link #stop} or {@link #destroy()}.
     */
    boolean live() {
        return !stopped && !destroyed;
    }

    /**
     * Returns whether acknowledgements and detach retries are still processed.
     *
     * @return True until {@link #destroy()}.
     */
    boolean retiring() {
        return !destroyed;
    }

    /**
     * Returns whether a stopped owner may issue detaches on its Activity's player. Only a newer session of the same
     * Activity that holds a surface override on that player blocks it; a newer session without one, such as a USB-only
     * session with external output off, leaves the phone owning the route, so the stopped owner keeps retrying its
     * refused detach until its retired surfaces drain.
     *
     * @param owner The Activity of the stopped owner.
     * @param liveOwner The Activity of the live session, or null without one.
     * @param liveClaimsRoute Whether the live session requested or holds an external surface on its player.
     * @return True when the stopped owner's detach cannot move a newer session's output.
     */
    static boolean routeFree(Object owner, Object liveOwner, boolean liveClaimsRoute) {
        return liveOwner != owner || !liveClaimsRoute;
    }

    /**
     * Stops opening routes while the Activity keeps running. The caller closes its route afterwards and then calls
     * {@link #settle(long)}, so a route that never held a surface drains at once.
     *
     * @param routeFree Returns whether this owner may still issue detaches; false while a newer session of the same
     *                  Activity owns the player's route, whose detach would move that session's output.
     * @param onDrained Runs once when nothing waits for release any more.
     */
    void stop(BooleanSupplier routeFree, Runnable onDrained) {
        if (!live()) {
            return;
        }
        stopped = true;
        this.routeFree = routeFree;
        this.onDrained = onDrained;
    }

    /** Marks the engine shutdown: acknowledgements and retries are ignored until {@link #finishDestroy()}. */
    void destroy() {
        destroyed = true;
        onDrained = null;
    }

    /**
     * Releases the surfaces the owning player confirmed it no longer renders into, and passes the epoch on to the
     * stopped owners of the same Activity.
     *
     * @param epoch The acknowledged route epoch.
     * @param now The current uptime in milliseconds.
     * @return The number of released surfaces; zero after {@link #destroy()}.
     */
    int acknowledge(long epoch, long now) {
        if (destroyed) {
            return 0;
        }
        int released = retirement.acknowledge(epoch);
        settle(now);
        routeApplied.accept(epoch);
        return released;
    }

    /**
     * Publishes the route of a committed hand-off. The owning player already confirmed it before the commit: its
     * UnityMain Looper ran the submitted change and the external surface received a game frame. That change was queued
     * after every surface a stopped owner of the same Activity retired, since a stopped owner retires nothing new and
     * issues no change while this owner claims the route from the submission on. Unity therefore left those surfaces
     * already, and the new epoch is passed on to the stopped owners at once instead of waiting for its fence, which
     * only releases this owner's own surfaces.
     *
     * @param now The current uptime in milliseconds.
     * @return The new epoch.
     */
    long handOffCommitted(long now) {
        long epoch = retirement.routeChanged(now);
        if (!destroyed) {
            routeApplied.accept(epoch);
        }
        return epoch;
    }

    /**
     * Releases the surfaces a stopped owner retired before another session of the same Activity published a route
     * change that their shared player confirmed, see {@link SurfaceRetirement#routeConfirmedElsewhere(long)}. A live
     * owner ignores it: its render session follows its own changes only.
     *
     * @param epoch The epoch the shared player confirmed for the other session.
     * @param now The current uptime in milliseconds.
     * @return The number of released surfaces; zero while live or after {@link #destroy()}.
     */
    int routeConfirmedElsewhere(long epoch, long now) {
        if (!stopped || destroyed) {
            return 0;
        }
        int released = retirement.routeConfirmedElsewhere(epoch);
        settle(now);
        return released;
    }

    /**
     * Retries a refused detach, or starts the confirmation of an unacknowledged change again; an accepted detach is
     * never issued again.
     *
     * @param now The current uptime in milliseconds.
     * @param reconfirm Whether the phone owns Unity's output and the player runs.
     * @return The delay before the next tick in milliseconds, or -1 when nothing waits for one.
     */
    long tick(long now, boolean reconfirm) {
        if (destroyed || settle(now)) {
            return -1;
        }
        if (stopped && !routeFree.getAsBoolean()) {
            return BLOCKED_RECHECK_MS;
        }
        long delay = retirement.tick(now, reconfirm);
        return settle(now) ? -1 : delay;
    }

    /**
     * Returns when {@link #tick(long, boolean)} should run next.
     *
     * @param now The current uptime in milliseconds.
     * @return The delay in milliseconds, or -1 when nothing waits for a tick.
     */
    long nextDelay(long now) {
        return destroyed ? -1 : retirement.nextDelay(now);
    }

    /**
     * Returns whether nothing waits for release: no retired surface and no detach that is still retried.
     *
     * @param now The current uptime in milliseconds.
     * @return True when drained.
     */
    boolean drained(long now) {
        return retirement.pending() == 0 && retirement.nextDelay(now) < 0;
    }

    /**
     * Reports a stopped owner as drained once nothing waits any more.
     *
     * @param now The current uptime in milliseconds.
     * @return True when the owner is stopped and drained.
     */
    boolean settle(long now) {
        if (!stopped || destroyed || !drained(now)) {
            return false;
        }
        Runnable drainedCallback = onDrained;
        onDrained = null;
        if (drainedCallback != null) {
            drainedCallback.run();
        }
        return true;
    }

    /**
     * Releases every retired surface after the owning Activity's engine shut down.
     *
     * @return The number of released surfaces.
     */
    int finishDestroy() {
        destroy();
        return retirement.releaseAll();
    }
}
