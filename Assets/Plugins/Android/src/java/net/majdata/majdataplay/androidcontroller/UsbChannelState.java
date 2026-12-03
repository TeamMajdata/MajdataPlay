package net.majdata.majdataplay.androidcontroller;

/**
 * The handle incarnations and pause state of one channel of a binding. Every open attempt receives a new incarnation,
 * also one whose transport never opened. Only two stay addressable: the newest incarnation and the one before it,
 * which is the handoff token a managed worker still holds until it saw the newest one. A reopen request must name the
 * newest incarnation, or the one before it while the channel is closed, so a request from a retired handle can never
 * close a newer transport. A paused channel stays paused even when its handle was already closed, so nothing reopens
 * it in the background before {@link #resume()}. Callers serialize access. No Android dependency.
 */
final class UsbChannelState {
    /** The newest incarnation, or zero before the first open attempt. */
    private long newest;
    /** The incarnation before {@link #newest}, or zero. */
    private long previous;
    /** The open handle, or zero while closed. */
    private long open;
    /** Whether the channel is paused and must not reopen before {@link #resume()}. */
    private boolean suspended;

    /**
     * Records the incarnation of a new open attempt; it is the open handle until {@link #closed(long)}.
     *
     * @param handle The new incarnation; larger than every earlier one.
     * @return The incarnation that is no longer addressable, or zero.
     */
    long opening(long handle) {
        long retired = previous;
        previous = newest;
        newest = handle;
        open = handle;
        return retired;
    }

    /**
     * Records that a handle closed or never opened.
     *
     * @param handle The handle.
     * @return True when it was the open handle.
     */
    boolean closed(long handle) {
        if (handle == 0 || handle != open) {
            return false;
        }
        open = 0;
        return true;
    }

    /**
     * Returns the open handle.
     *
     * @return The handle, or zero while closed.
     */
    long open() {
        return open;
    }

    /**
     * Returns the newest incarnation.
     *
     * @return The incarnation, or zero before the first open attempt.
     */
    long newest() {
        return newest;
    }

    /**
     * Returns whether a handle still addresses the channel for record lookups.
     *
     * @param handle The handle.
     * @return True for the newest incarnation and the one before it.
     */
    boolean addresses(long handle) {
        return handle != 0 && (handle == newest || handle == previous);
    }

    /**
     * Returns whether a reopen request of a handle may run now.
     *
     * @param handle The handle the request names.
     * @return False while paused, and for a retired handle: only the newest incarnation, or the one before it while
     *         the channel is closed, may reopen it.
     */
    boolean mayReopen(long handle) {
        if (suspended || handle == 0) {
            return false;
        }
        return handle == newest || (open == 0 && handle == previous);
    }

    /** Pauses the channel, also when its handle is already closed. */
    void suspend() {
        suspended = true;
    }

    /**
     * Ends a pause.
     *
     * @return True when the channel was paused.
     */
    boolean resume() {
        boolean was = suspended;
        suspended = false;
        return was;
    }

    /**
     * Returns whether the channel is paused.
     *
     * @return True between {@link #suspend()} and {@link #resume()}.
     */
    boolean suspended() {
        return suspended;
    }
}
