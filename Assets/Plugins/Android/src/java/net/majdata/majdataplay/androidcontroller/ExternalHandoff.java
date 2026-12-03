package net.majdata.majdataplay.androidcontroller;

import java.util.concurrent.atomic.AtomicLong;

/**
 * Hands Unity's primary output from the phone to an external surface in two phases. No Android dependencies; UI
 * thread only.
 *
 * <p>The public {@code displayChanged(0, external)} removes the player's phone view in the same UI turn as it queues
 * the new target. The phone {@code SurfaceView} then disconnects its producer while Unity's graphics worker may still
 * render the last phone frame, which crashed the Vulkan renderer. This hand-off instead
 * <ol>
 * <li>submits the external target while the phone view stays attached ({@link Port#submit});</li>
 * <li>waits for two acknowledgements of that submission, in either order: the owning player's {@code Looper} ran the
 * change ({@link #routeConfirmed(long)}, from a {@link PlayerFence} started after the submission), and Unity
 * presented a fresh buffer on the external target ({@link #framePresented(long)});</li>
 * <li>commits once, after its owner revalidated its own state: {@link Port#commit()} sets the player's override and
 * removes the phone view, whose surface Unity provably no longer renders into.</li>
 * </ol>
 * Any phone holder callback between the submission and the commit invalidates it: with the override still clear,
 * Unity's own holder callback queues the phone surface again. A cancelled, invalidated, failed or timed-out submission
 * is rolled back ({@link #rollback()}): the attached phone holder is queued again, or the primary window detached when
 * the phone has no valid holder, and the external target stays referenced until the caller's route fence or the
 * engine shutdown releases it. The phone view is never removed without both acknowledgements.
 *
 * <p>Tickets are process-wide and never zero, so a callback of a replaced controller or submission never matches.
 */
final class ExternalHandoff {
    /** The ticket of no submission. */
    static final long NONE = 0;
    /** The time a submission may wait for both acknowledgements before its owner rolls it back, in milliseconds. */
    static final long TIMEOUT_MS = 4000;
    /** {@link #rollback()}: no submission was outstanding, so Unity never referenced the external target. */
    static final int ROLLBACK_NONE = 0;
    /** {@link #rollback()}: the phone surface, or a detach, was queued; a route fence proves Unity left the target. */
    static final int ROLLBACK_QUEUED = 1;
    /** {@link #rollback()}: the player refused the change; the target waits for a later route change or shutdown. */
    static final int ROLLBACK_REFUSED = 2;
    /** The source of tickets; process-wide so that no recreated controller reuses one. */
    private static final AtomicLong TICKETS = new AtomicLong();

    /** The owning player's display operations. */
    interface Port {
        /**
         * Queues an external target for Unity's primary window while the phone view stays attached.
         *
         * @param surface The external target.
         * @return True when the player queued it; false while its native player is not initialized yet.
         * @throws RuntimeException The change cannot be submitted on this player.
         */
        boolean submit(Object surface);

        /**
         * Starts the owning player's route fence.
         *
         * @param onConfirmed Runs on the UI thread after the player's {@code Looper} ran every change queued before.
         */
        void confirmRoute(Runnable onConfirmed);

        /**
         * Returns the holder of the owning player's phone view.
         *
         * @return The holder, or null when the player has no phone view.
         */
        Object phoneHolder();

        /**
         * Starts or stops observing a phone holder. While observed, every create, change and destroy callback calls
         * {@link #phoneHolderChanged()}.
         *
         * @param holder The holder.
         * @param watch Whether to observe it.
         */
        void watchPhone(Object holder, boolean watch);

        /**
         * Sets the owning player's override and removes its phone view, see {@link PlayerDisplayAccess#commit}.
         *
         * @return Null when committed, otherwise why nothing was changed.
         */
        String commit();

        /**
         * Returns the surface of the owning player's attached phone holder when it is valid.
         *
         * @return The phone surface, or null.
         */
        Object validPhoneSurface();

        /**
         * Queues the phone surface for Unity's primary window, or detaches the window, without touching any view.
         *
         * @param phoneSurface The valid phone surface, or null to detach until Unity's own holder callback rebinds it.
         * @return True when the player queued the change.
         * @throws RuntimeException The change cannot be queued on this player.
         */
        boolean rebindPhone(Object phoneSurface);
    }

    /** Receives the progress of a submission, on the UI thread. */
    interface Listener {
        /**
         * Reports that both acknowledgements of a submission arrived. The owner revalidates its own state and then
         * calls {@link #commit(long)} or {@link #rollback()}.
         *
         * @param ticket The submission.
         */
        void acknowledged(long ticket);

        /**
         * Reports that a phone holder callback invalidated a submission; the owner rolls it back.
         *
         * @param ticket The submission.
         */
        void invalidated(long ticket);
    }

    /** The owning player's display operations. */
    private final Port port;
    /** Receives the progress. */
    private final Listener listener;
    /** The outstanding submission, or {@link #NONE}. */
    private long ticket = NONE;
    /** The submitted external target, or null. */
    private Object surface;
    /** The phone holder observed at the submission, or null. */
    private Object holder;
    /** Whether {@link #holder} is observed. */
    private boolean watching;
    /** The uptime after which the submission expired. */
    private long deadline;
    /** Whether the owning player's route fence confirmed the submission. */
    private boolean routeConfirmed;
    /** Whether Unity presented a fresh buffer on the external target. */
    private boolean framePresented;
    /** Whether a phone holder callback invalidated the submission. */
    private boolean invalidated;

    /**
     * Creates the hand-off of one controller.
     *
     * @param port The owning player's display operations.
     * @param listener Receives the progress.
     */
    ExternalHandoff(Port port, Listener listener) {
        this.port = port;
        this.listener = listener;
    }

    /**
     * Submits an external target while the phone view stays attached, and starts the route fence. A repeated
     * submission of the outstanding target is coalesced.
     *
     * @param target The external target.
     * @param now The current uptime in milliseconds.
     * @return The submission's ticket; {@link #NONE} while the native player is not initialized yet, so the caller
     *         retries later.
     * @throws IllegalStateException Another target is still outstanding.
     * @throws RuntimeException The player cannot take the change; nothing is outstanding then.
     */
    long submit(Object target, long now) {
        if (ticket != NONE) {
            if (target == surface) {
                return ticket;
            }
            throw new IllegalStateException("another external surface is still being handed over");
        }
        long next = TICKETS.incrementAndGet();
        ticket = next;
        surface = target;
        holder = port.phoneHolder();
        if (holder != null) {
            // Observed before the submission, so no holder callback between the two goes unnoticed.
            port.watchPhone(holder, true);
            watching = true;
        }
        boolean accepted;
        try {
            accepted = port.submit(target);
        }
        catch (RuntimeException error) {
            reset();
            throw error;
        }
        if (!accepted) {
            reset();
            return NONE;
        }
        deadline = now + TIMEOUT_MS;
        port.confirmRoute(() -> routeConfirmed(next));
        return next;
    }

    /**
     * Records that the owning player's route fence confirmed a submission.
     *
     * @param confirmed The ticket the fence was started for.
     */
    void routeConfirmed(long confirmed) {
        if (confirmed == NONE || confirmed != ticket || invalidated || routeConfirmed) {
            return;
        }
        routeConfirmed = true;
        if (framePresented) {
            listener.acknowledged(confirmed);
        }
    }

    /**
     * Records that Unity presented a fresh buffer on the external target of a submission.
     *
     * @param presented The ticket the frame check was started for.
     */
    void framePresented(long presented) {
        if (presented == NONE || presented != ticket || invalidated || framePresented) {
            return;
        }
        framePresented = true;
        if (routeConfirmed) {
            listener.acknowledged(presented);
        }
    }

    /** Records a callback of the observed phone holder; an outstanding submission becomes invalid. */
    void phoneHolderChanged() {
        if (ticket == NONE || invalidated) {
            return;
        }
        invalidated = true;
        listener.invalidated(ticket);
    }

    /**
     * Commits an acknowledged submission once. The phone view is only removed while the submission is current, both
     * acknowledgements arrived, no phone holder callback invalidated it and the player still has the same phone view.
     *
     * @param committed The ticket to commit.
     * @return Null when the external target was committed and nothing is outstanding any more; otherwise why the
     *         submission was not committed, which stays outstanding for {@link #rollback()}.
     */
    String commit(long committed) {
        if (committed == NONE || committed != ticket) {
            return "the hand-off is stale";
        }
        if (invalidated) {
            return "the phone holder changed";
        }
        if (!routeConfirmed || !framePresented) {
            return "the hand-off is not acknowledged";
        }
        if (port.phoneHolder() != holder) {
            return "the phone view was replaced";
        }
        // The phone view's removal destroys its holder; that callback belongs to the commit, not to a new phone bind.
        unwatch();
        String failure = port.commit();
        if (failure == null) {
            reset();
        }
        return failure;
    }

    /**
     * Rolls an outstanding submission back: queues the attached valid phone holder again, or detaches Unity's primary
     * window when there is none, so Unity's own holder callback rebinds the phone. Unity may still reference the
     * external target until the caller's route fence confirms the change.
     *
     * @return {@link #ROLLBACK_NONE}, {@link #ROLLBACK_QUEUED} or {@link #ROLLBACK_REFUSED}.
     */
    int rollback() {
        if (ticket == NONE) {
            return ROLLBACK_NONE;
        }
        Object phone = port.validPhoneSurface();
        reset();
        try {
            return port.rebindPhone(phone) ? ROLLBACK_QUEUED : ROLLBACK_REFUSED;
        }
        catch (RuntimeException error) {
            return ROLLBACK_REFUSED;
        }
    }

    /**
     * Returns whether a submission is outstanding, so Unity may render into its external target.
     *
     * @return True from an accepted submission until its commit or rollback.
     */
    boolean pending() {
        return ticket != NONE;
    }

    /**
     * Returns the outstanding submission.
     *
     * @return The ticket, or {@link #NONE}.
     */
    long ticket() {
        return ticket;
    }

    /**
     * Returns the outstanding external target.
     *
     * @return The target, or null.
     */
    Object surface() {
        return surface;
    }

    /**
     * Returns whether a phone holder callback invalidated the outstanding submission, which then only rolls back.
     *
     * @return True from that callback until the rollback.
     */
    boolean invalidated() {
        return invalidated;
    }

    /**
     * Returns whether the outstanding submission waited too long for its acknowledgements.
     *
     * @param now The current uptime in milliseconds.
     * @return True when a submission is outstanding past {@link #TIMEOUT_MS}.
     */
    boolean expired(long now) {
        return ticket != NONE && now >= deadline;
    }

    /**
     * Describes the acknowledgements of the outstanding submission, for diagnostics.
     *
     * @return The state.
     */
    String describe() {
        return "ticket=" + ticket + " route=" + routeConfirmed + " frame=" + framePresented + " invalidated="
            + invalidated;
    }

    /** Stops observing the phone holder. */
    private void unwatch() {
        if (watching) {
            watching = false;
            port.watchPhone(holder, false);
        }
    }

    /** Forgets the outstanding submission; its late acknowledgements are ignored. */
    private void reset() {
        unwatch();
        ticket = NONE;
        surface = null;
        holder = null;
        deadline = 0;
        routeConfirmed = false;
        framePresented = false;
        invalidated = false;
    }
}
