package net.majdata.majdataplay.androidcontroller;

/**
 * Places a floating view again after every window insets dispatch it receives, without consuming the insets. No
 * Android dependencies; UI thread only.
 *
 * <p>A system bar or gesture inset may change while neither the view's bounds nor its display change, so a layout
 * listener alone would keep the old margin. The view's {@code OnApplyWindowInsetsListener} hands every dispatch to
 * {@link #dispatched(Object)}, which returns the insets unchanged for the rest of the hierarchy and queues one
 * placement after the dispatch; several dispatches before it runs coalesce into one. {@link #stop()} ends the watch
 * with the view's removal, so a queued placement never touches a removed view.
 *
 * @param <I> The window insets type.
 */
final class InsetsPlacement<I> {
    /** Posts work to the UI thread. */
    interface Poster {
        /**
         * Runs a task on the UI thread after the current work.
         *
         * @param task The task.
         */
        void post(Runnable task);

        /**
         * Removes a posted task.
         *
         * @param task The task.
         */
        void cancel(Runnable task);
    }

    /** Posts the placement. */
    private final Poster poster;
    /** Places the view from the current window insets. */
    private final Runnable place;
    /** The posted placement. */
    private final Runnable queuedPlacement = this::placeQueued;
    /** Whether the view is attached and watched. */
    private boolean watching;
    /** Whether a placement is posted and has not run yet. */
    private boolean queued;

    /**
     * Creates the placement of one floating view.
     *
     * @param poster Posts work to the UI thread.
     * @param place Places the view from the current window insets.
     */
    InsetsPlacement(Poster poster, Runnable place) {
        this.poster = poster;
        this.place = place;
    }

    /** Starts watching once the view and its insets listener are installed, before the initial dispatch is requested. */
    void watch() {
        watching = true;
    }

    /**
     * Accepts one insets dispatch to the view.
     *
     * @param insets The dispatched insets.
     * @return The same insets, never consumed.
     */
    I dispatched(I insets) {
        if (watching && !queued) {
            queued = true;
            poster.post(queuedPlacement);
        }
        return insets;
    }

    /** Stops watching with the view's removal; a queued placement is cancelled. */
    void stop() {
        watching = false;
        if (queued) {
            queued = false;
            poster.cancel(queuedPlacement);
        }
    }

    /**
     * Returns whether a placement is queued.
     *
     * @return True from a dispatch until its placement ran or the watch stopped.
     */
    boolean queued() {
        return queued;
    }

    /** Runs a queued placement while the view is still watched. */
    private void placeQueued() {
        queued = false;
        if (watching) {
            place.run();
        }
    }
}
