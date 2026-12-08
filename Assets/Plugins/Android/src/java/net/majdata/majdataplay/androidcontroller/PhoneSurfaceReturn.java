package net.majdata.majdataplay.androidcontroller;

/**
 * Confirms that Unity renders into its phone surface again after it accepted the detach of an external surface. No
 * Android dependencies, so the rules can be tested without a device. UI thread only.
 *
 * <p>{@code displayChanged(0, null)} only queues the detach. Unity then re-adds its phone {@code SurfaceView}, and only
 * that view's holder callbacks hand the new phone surface to the player ({@code updateGLDisplay}); until they ran,
 * Unity has no phone render target. A return therefore completes only when
 * <ul>
 * <li>the owning Activity's window holds a phone {@code SurfaceView} whose current holder has a valid surface, either
 * one that was already valid when checked or one that a later create or change callback made valid; and</li>
 * <li>a {@link PlayerFence} started after that holder update, so ordered behind the player's own update, confirmed it
 * on the owning player.</li>
 * </ul>
 *
 * <p>Every holder update, destroyed surface, replaced view or cancellation starts a new generation; a fence or
 * callback of an older generation, or of a holder that is no longer bound, changes nothing. A {@link #retry()} of an
 * unanswered confirmation starts one more fence in the same generation, so a slow player is never overtaken by its own
 * retries. A surface destroyed while the Activity is stopped simply waits: its next create callback, after the
 * Activity resumed, completes the return.
 *
 * @param <H> The surface holder type.
 */
final class PhoneSurfaceReturn<H> {
    /** The trigger of a confirmation started by a holder create or change callback. */
    static final String HOLDER_UPDATED = "holder updated";
    /** The trigger of a confirmation started for a holder that was already valid when checked. */
    static final String HOLDER_VALID = "holder already valid";
    /** The trigger of one more confirmation of the same generation. */
    static final String RETRIED = "retried";

    /** The view-system operations of the owning Activity's window. */
    interface Surfaces<H> {
        /**
         * Returns the holder of the phone {@code SurfaceView} attached to the owning Activity's window.
         *
         * @return The holder, or null while no such view is attached.
         */
        H find();

        /**
         * Returns whether a holder's surface is valid.
         *
         * @param holder The holder.
         * @return True when Unity can render into its surface.
         */
        boolean valid(H holder);

        /**
         * Registers the return's surface callback on a holder.
         *
         * @param holder The holder.
         */
        void addCallback(H holder);

        /**
         * Removes the return's surface callback from a holder.
         *
         * @param holder The holder.
         */
        void removeCallback(H holder);

        /**
         * Starts or stops observing layout passes of the owning Activity's window; repeated calls with the same value
         * do nothing.
         *
         * @param watch Whether layouts are observed.
         */
        void watchLayouts(boolean watch);
    }

    /** Confirms on the owning player that it ran every change queued before the confirmation started. */
    interface Fence {
        /**
         * Starts a {@link PlayerFence} on the owning player.
         *
         * @param onConfirmed Runs on the UI thread at most once, after the owning player's Looper ran every message
         *                    queued before this call; never once the owning Activity is finishing or destroyed.
         */
        void confirm(Runnable onConfirmed);
    }

    /** Reports the progress of a return, for diagnostics. */
    interface Listener {
        /**
         * A confirmation was started for a valid phone holder.
         *
         * @param generation The generation of the confirmation.
         * @param trigger What started it: {@link #HOLDER_UPDATED}, {@link #HOLDER_VALID} or {@link #RETRIED}.
         */
        void confirming(long generation, String trigger);

        /**
         * The phone surface was lost while the return waited for it, for example because the Activity stopped.
         *
         * @param generation The new generation.
         */
        void surfaceLost(long generation);

        /**
         * The owning player confirmed the phone surface; the return is complete.
         *
         * @param generation The generation of the confirmation.
         */
        void ready(long generation);
    }

    /** The owning Activity's window. */
    private final Surfaces<H> surfaces;
    /** The owning player's fence. */
    private final Fence fence;
    /** Receives the progress. */
    private final Listener listener;
    /** The bound holder, or null. */
    private H holder;
    /** Whether a return is in progress. */
    private boolean waiting;
    /** Whether layout passes are observed. */
    private boolean watching;
    /** The current generation; only a fence of this generation completes the return. */
    private long generation;
    /** Whether a fence of the current generation is in flight for a valid holder. */
    private boolean confirming;

    /**
     * Creates an idle return.
     *
     * @param surfaces The owning Activity's window.
     * @param fence The owning player's fence.
     * @param listener Receives the progress; {@link Listener#ready(long)} completes the return.
     */
    PhoneSurfaceReturn(Surfaces<H> surfaces, Fence fence, Listener listener) {
        this.surfaces = surfaces;
        this.fence = fence;
        this.listener = listener;
    }

    /**
     * Returns whether a return is in progress.
     *
     * @return True from {@link #begin()} until the return completed or was cancelled.
     */
    boolean waiting() {
        return waiting;
    }

    /**
     * Returns the current generation.
     *
     * @return The generation, which grows with every update.
     */
    long generation() {
        return generation;
    }

    /**
     * Returns the holder the return follows.
     *
     * @return The bound holder, or null.
     */
    H holder() {
        return holder;
    }

    /**
     * Returns whether layout passes are observed.
     *
     * @return True while the return waits for a phone view or a valid surface.
     */
    boolean watching() {
        return watching;
    }

    /** Starts a return after Unity accepted the detach, or restarts one in progress. */
    void begin() {
        waiting = true;
        evaluate();
    }

    /** Checks the window again after a layout pass while the return waits for a phone view or a valid surface. */
    void layout() {
        if (waiting && watching) {
            evaluate();
        }
    }

    /**
     * Handles a created or changed surface of a holder: Unity's own callback on it already ran, so a fence started now
     * is ordered behind the player's update.
     *
     * @param updated The holder whose surface was created or changed.
     */
    void surfaceUpdated(H updated) {
        if (!waiting || updated != holder) {
            return;
        }
        if (!surfaces.valid(updated)) {
            surfaceLost();
            return;
        }
        watch(false);
        startFence(HOLDER_UPDATED);
    }

    /**
     * Handles a destroyed surface of a holder; the return waits for its next surface or a replacement view.
     *
     * @param destroyed The holder whose surface was destroyed.
     */
    void surfaceDestroyed(H destroyed) {
        if (waiting && destroyed == holder) {
            surfaceLost();
        }
    }

    /**
     * Starts one more confirmation, for example after the owning Activity resumed or when a confirmation stayed
     * unanswered while the player runs. A confirmed holder that is still bound and valid keeps its generation, so the
     * fences already in flight still count; otherwise the window is checked again.
     */
    void retry() {
        if (!waiting) {
            return;
        }
        if (confirming && holder != null && surfaces.find() == holder && surfaces.valid(holder)) {
            postFence(RETRIED);
            return;
        }
        evaluate();
    }

    /**
     * Ends a return without completing it, because a new external surface replaced it or the owning Activity is being
     * destroyed. Removes every callback and layout observer.
     */
    void cancel() {
        waiting = false;
        confirming = false;
        generation++;
        watch(false);
        unbind();
    }

    /** Binds the attached phone view's holder and confirms it once its surface is valid. */
    private void evaluate() {
        H attached = surfaces.find();
        if (attached == null) {
            unbind();
            invalidate();
            return;
        }
        bind(attached);
        if (!surfaces.valid(attached)) {
            invalidate();
            return;
        }
        watch(false);
        startFence(HOLDER_VALID);
    }

    /**
     * Starts a confirmation of the current holder in a new generation, discarding the fences in flight.
     *
     * @param trigger What started it.
     */
    private void startFence(String trigger) {
        generation++;
        confirming = true;
        postFence(trigger);
    }

    /**
     * Starts a fence of the current generation.
     *
     * @param trigger What started it.
     */
    private void postFence(String trigger) {
        long token = generation;
        listener.confirming(token, trigger);
        fence.confirm(() -> confirmed(token));
    }

    /**
     * Completes the return when the confirmation is still current and its holder still valid.
     *
     * @param token The generation of the confirmation.
     */
    private void confirmed(long token) {
        if (!waiting || token != generation) {
            return;
        }
        H attached = surfaces.find();
        if (holder == null || attached != holder || !surfaces.valid(holder)) {
            // The view or its surface changed without a callback reaching this return; check the window again.
            evaluate();
            return;
        }
        waiting = false;
        confirming = false;
        watch(false);
        unbind();
        listener.ready(token);
    }

    /** Discards a confirmation in flight and waits for a valid surface. */
    private void surfaceLost() {
        invalidate();
        listener.surfaceLost(generation);
    }

    /** Discards a confirmation in flight and observes layouts until a valid surface returns. */
    private void invalidate() {
        generation++;
        confirming = false;
        watch(true);
    }

    /**
     * Binds a holder, moving the callback from a replaced one.
     *
     * @param attached The holder of the attached phone view.
     */
    private void bind(H attached) {
        if (attached == holder) {
            return;
        }
        unbind();
        holder = attached;
        surfaces.addCallback(holder);
    }

    /** Removes the callback from the bound holder. */
    private void unbind() {
        if (holder != null) {
            surfaces.removeCallback(holder);
            holder = null;
        }
    }

    /**
     * Starts or stops observing layouts.
     *
     * @param value Whether layouts are observed.
     */
    private void watch(boolean value) {
        if (watching != value) {
            watching = value;
            surfaces.watchLayouts(value);
        }
    }
}
