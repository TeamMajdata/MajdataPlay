package net.majdata.majdataplay.androidcontroller;

/**
 * Waits for positive evidence that Unity queued a buffer on the external surface of one {@link ExternalHandoff}
 * submission. No Android dependencies; UI thread only.
 *
 * <p>Only a successful copy of the submitted surface's last queued buffer counts ({@code PixelCopy} on that
 * {@code Surface}, available on every supported API level). A {@code TextureView} reports
 * {@code onSurfaceTextureUpdated} on a resize or when it becomes visible without testing whether the producer queued
 * a buffer, so such a callback only asks for an earlier copy ({@link #hint()}). Each window submits its surface at
 * most once, since a rolled-back submission closes the window, so a buffer on it belongs to the current submission.
 *
 * <p>A surface without a buffer is copied again after {@link #INTERVAL_MS}. Another copy failure is handed to the
 * owner, which either keeps waiting, so the phone view stays attached until the hand-off times out, or replaces the
 * route.
 */
final class FirstFrameProbe {
    /** The interval between copies of a surface without a queued buffer, in milliseconds. */
    static final long INTERVAL_MS = 16;

    /** The outcome of one copy. */
    enum Copy {
        /** The surface held a queued buffer and it was copied. */
        COPIED,
        /** The surface has no queued buffer yet. */
        NO_DATA,
        /** The copy failed for another reason. */
        FAILED
    }

    /** The owner's surface, copier, timer and progress. */
    interface Port {
        /**
         * Returns whether a submission is still the owner's outstanding one with a valid submitted surface.
         *
         * @param ticket The submission.
         * @return True while copies of the surface may acknowledge it.
         */
        boolean current(long ticket);

        /**
         * Requests one copy of the submitted surface's last queued buffer; its outcome arrives later through
         * {@link FirstFrameProbe#copied(long, Copy)} on the UI thread.
         *
         * @param ticket The submission the copy is for.
         * @throws RuntimeException The copy could not be requested.
         */
        void copy(long ticket);

        /**
         * Runs a task on the UI thread after a delay.
         *
         * @param task The task.
         * @param delayMs The delay in milliseconds.
         */
        void schedule(Runnable task, long delayMs);

        /**
         * Removes a scheduled task.
         *
         * @param task The task.
         */
        void cancel(Runnable task);

        /**
         * Reports Unity's first buffer on the submitted surface; called once per submission.
         *
         * @param ticket The submission.
         */
        void presented(long ticket);

        /**
         * Reports a copy that failed for another reason than a missing buffer.
         *
         * @param ticket The submission.
         * @param error The failure.
         * @return True to keep copying, false when the owner abandoned the surface.
         */
        boolean failed(long ticket, Throwable error);
    }

    /** The owner. */
    private final Port port;
    /** Copies the surface again. */
    private final Runnable retry = this::request;
    /** The submission whose first buffer is awaited, or {@link ExternalHandoff#NONE}. */
    private long ticket = ExternalHandoff.NONE;
    /** The submission of the copy in flight, or {@link ExternalHandoff#NONE}. */
    private long copying = ExternalHandoff.NONE;

    /**
     * Creates the probe of one external window.
     *
     * @param port The owner.
     */
    FirstFrameProbe(Port port) {
        this.port = port;
    }

    /**
     * Starts waiting for the first buffer of a submission, replacing any earlier one.
     *
     * @param submitted The submission.
     */
    void await(long submitted) {
        stop();
        ticket = submitted;
        request();
    }

    /**
     * Reports a hint that Unity may have queued a buffer, such as a {@code TextureView} update. It only requests a
     * copy earlier; it never acknowledges anything by itself.
     */
    void hint() {
        request();
    }

    /** Stops waiting; a copy still in flight is ignored. */
    void stop() {
        ticket = ExternalHandoff.NONE;
        port.cancel(retry);
    }

    /**
     * Returns the submission whose first buffer is awaited.
     *
     * @return The ticket, or {@link ExternalHandoff#NONE}.
     */
    long ticket() {
        return ticket;
    }

    /**
     * Accepts the outcome of a copy.
     *
     * @param copied The submission the copy was requested for.
     * @param outcome The outcome.
     */
    void copied(long copied, Copy outcome) {
        if (copied == copying) {
            copying = ExternalHandoff.NONE;
        }
        if (copied != ticket || !port.current(copied)) {
            // A copy of a replaced submission proves nothing; the current one is copied on its own.
            request();
            return;
        }
        if (outcome == Copy.COPIED) {
            stop();
            port.presented(copied);
            return;
        }
        if (outcome == Copy.FAILED && !port.failed(copied, new IllegalStateException("external surface copy failed"))) {
            stop();
            return;
        }
        port.schedule(retry, INTERVAL_MS);
    }

    /** Requests one copy of the awaited submission's surface; only one copy is in flight at a time. */
    private void request() {
        long awaited = ticket;
        if (awaited == ExternalHandoff.NONE || copying != ExternalHandoff.NONE || !port.current(awaited)) {
            return;
        }
        port.cancel(retry);
        copying = awaited;
        try {
            port.copy(awaited);
        }
        catch (RuntimeException error) {
            copying = ExternalHandoff.NONE;
            if (port.failed(awaited, error)) {
                port.schedule(retry, INTERVAL_MS);
            }
            else {
                stop();
            }
        }
    }
}
