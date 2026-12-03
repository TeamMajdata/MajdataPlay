package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.concurrent.atomic.AtomicLong;
import java.util.function.BooleanSupplier;
import java.util.function.Consumer;
import java.util.function.LongConsumer;

/**
 * Keeps former external surfaces alive until Unity provably no longer renders into them. No Android dependencies.
 *
 * <p>Unity takes a surface change through {@code displayChanged}. It returns false while the native player is not
 * initialized, and true once the change is queued, also after its detach semaphore timed out, so true does not prove
 * that the detach ran. Every accepted change publishes a new route epoch through {@link #routeChanged(long)} and hands
 * it to the owning Activity's player, which acknowledges it only after that same player ran the queued change
 * ({@link PlayerFence}).
 *
 * <p>A retired surface is released only when
 * <ul>
 * <li>the owning player acknowledged an epoch this tracker published after its detach, or after a replacement
 * surface was accepted; or</li>
 * <li>the engine of the owning Activity has shut down ({@link #releaseAll()}).</li>
 * </ul>
 * Pausing releases nothing: Unity's {@code onPause()} may defer the pause until {@code onStop()} or return after a
 * timeout, so a returned {@code super.onPause()} does not prove that the player stopped rendering. A detach Unity
 * refused is retried with a bounded backoff until Unity accepts it, a replacement supersedes it or the engine shuts
 * down. Neither path releases a surface by itself.
 *
 * <p>A detach Unity accepted is never issued again. A second {@code displayChanged(0, null)} finds Unity's phone
 * {@code SurfaceView} already back in the window, so Unity skips re-adding it and still recreates its graphics state
 * without a surface; the unchanged phone holder reports no new surface, and the phone stays frozen. While an accepted
 * change stays unacknowledged and the player runs, only its confirmation is started again: one new fence for the
 * newest published epoch per {@link #ACK_TIMEOUT_MS}, which also confirms every older epoch.
 *
 * <p>Each tracker belongs to one controller and its Activity's player. It starts without an epoch and accepts only
 * acknowledgements of epochs it published itself. Acknowledgements come only from the fence started on its own
 * player, never through a static bridge, so no other player can confirm, and release, a surface that this Activity's
 * player may still render into.
 *
 * <p>{@link #epoch()} may be read from any thread; every other method runs on the Android UI thread.
 */
final class SurfaceRetirement {
    /** The interval between the first attempts to queue a detach the player refused, in milliseconds. */
    static final long DETACH_RETRY_MS = 500;
    /** The attempts made at {@link #DETACH_RETRY_MS} (30 s); later ones back off to {@link #DETACH_RETRY_MAX_MS}. */
    static final int DETACH_FAST_ATTEMPTS = 60;
    /**
     * The interval between attempts once {@link #DETACH_FAST_ATTEMPTS} were refused, in milliseconds. A refused detach
     * is never abandoned: Unity may still render into the retired surface until it accepts one.
     */
    static final long DETACH_RETRY_MAX_MS = 5000;
    /**
     * The time an accepted change may stay unacknowledged while the player runs before its confirmation is started
     * again, in milliseconds. The change itself is never issued again.
     */
    static final long ACK_TIMEOUT_MS = 3000;
    /** The epoch of a retirement whose detach Unity has not accepted yet; no acknowledgement can release it. */
    private static final long UNQUEUED = Long.MAX_VALUE;
    /** The epoch of a tracker that has not published a route change yet; Unity's acknowledgement of it confirms nothing. */
    static final long NONE = 0;
    /** The most published epochs kept for ownership checks while Unity acknowledges none of them. */
    private static final int PUBLISHED_LIMIT = 64;
    /** Route epochs are process-wide so no two trackers, and no recreated Activity, ever publish the same value. */
    private static final AtomicLong EPOCHS = new AtomicLong(NONE);

    private static final class Entry {
        long epoch;
        final Runnable release;
        Entry(long epoch, Runnable release) { this.epoch = epoch; this.release = release; }
    }

    private final ArrayList<Entry> pending = new ArrayList<>();
    /** Epochs this tracker published and Unity has not acknowledged yet, oldest first. */
    private final ArrayDeque<Long> published = new ArrayDeque<>();
    private final BooleanSupplier detach;
    private final LongConsumer confirm;
    private final Consumer<Throwable> onError;
    /** The last epoch this tracker published; a new tracker never inherits another tracker's epoch. */
    private volatile long epoch = NONE;
    /** True while Unity refused the last detach and no replacement surface superseded it. */
    private boolean detachPending;
    private int detachAttempts;
    /** The time the last confirmation was started, for an accepted route change or again for it, or -1. */
    private long confirmedFrom = -1;
    /** The confirmations started again for unacknowledged epochs, for diagnostics and tests. */
    private int reconfirmations;

    /**
     * @param detach Asks Unity to move its output back to the phone; returns whether the change was queued.
     * @param confirm Starts the owning player's confirmation of a newly published epoch; its completion calls
     *                {@link #acknowledge(long)} with that epoch.
     * @param onError Reports an exception thrown by a release callback, by {@code detach} or by {@code confirm};
     *                never rethrown.
     */
    SurfaceRetirement(BooleanSupplier detach, LongConsumer confirm, Consumer<Throwable> onError) {
        this.detach = detach;
        this.confirm = confirm;
        this.onError = onError;
    }

    /**
     * Returns the epoch of the last surface change Unity accepted, or {@link #NONE} before the first one. Unity reads it
     * only to notice route changes between its polls; reading it confirms nothing.
     */
    long epoch() { return epoch; }
    /** Returns the number of surfaces still waiting for release. */
    int pending() { return pending.size(); }
    /** Returns whether Unity refused the last detach and it is still being retried. */
    boolean detachPending() { return detachPending; }
    /** Returns how often the confirmation of an unacknowledged epoch was started again. */
    int reconfirmations() { return reconfirmations; }

    /**
     * Publishes a new route epoch after Unity accepted a surface change and starts the owning player's confirmation of
     * it. Retirements whose detach was refused are bound to this epoch: an accepted replacement surface also moves
     * Unity away from them.
     * @param now The current uptime in milliseconds.
     * @return The new epoch.
     */
    long routeChanged(long now) {
        long next = EPOCHS.incrementAndGet();
        epoch = next;
        published.addLast(next);
        // An epoch dropped here only loses its own acknowledgement; a later one still confirms the older changes.
        if (published.size() > PUBLISHED_LIMIT) published.removeFirst();
        for (Entry e : pending) if (e.epoch == UNQUEUED) e.epoch = next;
        startConfirmation(next, now);
        return next;
    }

    /**
     * Starts the owning player's confirmation of a published epoch. A confirmation that fails to start, or a fence the
     * player drops, only delays the release: {@link #tick(long, boolean)} starts it again, or the engine shuts down.
     * @param published The epoch to confirm.
     * @param now The current uptime in milliseconds.
     */
    private void startConfirmation(long published, long now) {
        confirmedFrom = now;
        try { confirm.accept(published); }
        catch (RuntimeException error) { onError.accept(error); }
    }

    /**
     * Asks Unity to detach the external surface. A refusal is retried by {@link #tick(long, boolean)}.
     * @param now The current uptime in milliseconds.
     * @return True when Unity queued the detach and a new epoch was published.
     */
    boolean requestDetach(long now) {
        detachAttempts = 0;
        return attemptDetach(now);
    }

    /** Cancels a refused detach because a new surface request supersedes it. */
    void replacementRequested() { detachPending = false; }

    /**
     * Keeps a surface Unity may still reference. It waits for the epoch of the detach that was just accepted, or,
     * while the detach is refused, for the next accepted route change.
     * @param release Releases the surface and its window; runs at most once.
     */
    void retire(Runnable release) { pending.add(new Entry(detachPending ? UNQUEUED : epoch, release)); }

    /**
     * Keeps a surface Unity may still reference after it refused a change away from it without a detach to retry,
     * such as the rollback of a hand-off while the engine shuts down. It waits for the next accepted route change, or
     * for {@link #releaseAll()}; no acknowledgement of an earlier epoch releases it.
     * @param release Releases the surface and its window; runs at most once.
     */
    void retireUntilNextRoute(Runnable release) { pending.add(new Entry(UNQUEUED, release)); }

    /**
     * Releases every surface retired at or before an epoch the owning player has applied. An epoch this tracker did
     * not publish, such as one of a replaced Activity's tracker or {@link #NONE}, confirms nothing and releases nothing.
     * @param applied The epoch the owning player confirmed.
     * @return The number of released surfaces.
     */
    int acknowledge(long applied) {
        if (!published.contains(applied)) return 0;
        while (!published.isEmpty() && published.peekFirst() <= applied) published.removeFirst();
        return release(applied);
    }

    /**
     * Releases every pending surface after the engine of the owning Activity has shut down, after its
     * {@code super.onDestroy()} returned.
     * @return The number of released surfaces.
     */
    int releaseAll() {
        detachPending = false;
        return release(UNQUEUED);
    }

    /**
     * Retries a refused detach, or starts the confirmation of an accepted change again that stayed unacknowledged while
     * the player runs. An accepted detach is never issued again.
     * @param now The current uptime in milliseconds.
     * @param reconfirm Whether the phone owns Unity's output and the player runs, so a confirmation may be started again.
     * @return The delay before the next call in milliseconds, or -1 when nothing waits for one.
     */
    long tick(long now, boolean reconfirm) {
        if (detachPending) {
            attemptDetach(now);
        } else if (reconfirm && awaitingAcknowledgement() && now - confirmedFrom >= ACK_TIMEOUT_MS) {
            // The newest epoch confirms every older one, so one fence covers every waiting surface; older fences that
            // are still outstanding stay valid and need no replacement.
            reconfirmations++;
            startConfirmation(epoch, now);
        }
        return nextDelay(now);
    }

    /**
     * Returns when {@link #tick(long, boolean)} should run next, without attempting anything.
     * @param now The current uptime in milliseconds.
     * @return The delay in milliseconds, or -1 when nothing waits for a tick.
     */
    long nextDelay(long now) {
        if (detachPending) return detachAttempts < DETACH_FAST_ATTEMPTS ? DETACH_RETRY_MS : DETACH_RETRY_MAX_MS;
        if (!awaitingAcknowledgement()) return -1;
        long due = confirmedFrom + ACK_TIMEOUT_MS - now;
        return due > 0 ? due : ACK_TIMEOUT_MS;
    }

    /** Returns whether a surface waits for the acknowledgement of a change Unity accepted. */
    private boolean awaitingAcknowledgement() {
        for (Entry e : pending) if (e.epoch != UNQUEUED) return true;
        return false;
    }

    private boolean attemptDetach(long now) {
        boolean queued;
        try { queued = detach.getAsBoolean(); }
        catch (RuntimeException error) { onError.accept(error); queued = false; }
        if (queued) {
            detachPending = false;
            routeChanged(now);
        } else {
            detachPending = true;
            detachAttempts++;
        }
        return queued;
    }

    private int release(long appliedEpoch) {
        ArrayList<Runnable> due = new ArrayList<>();
        for (int i = pending.size() - 1; i >= 0; i--) {
            Entry e = pending.get(i);
            if (e.epoch <= appliedEpoch) { due.add(0, e.release); pending.remove(i); }
        }
        // Remove first so a release callback that retires or acknowledges again sees consistent state. Each
        // callback runs on its own: a failing one never keeps the others alive or escapes to the UI thread.
        for (Runnable r : due) {
            try { r.run(); }
            catch (Throwable error) { onError.accept(error); }
        }
        return due.size();
    }
}
