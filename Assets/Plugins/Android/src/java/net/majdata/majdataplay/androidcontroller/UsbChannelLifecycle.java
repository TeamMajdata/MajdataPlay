package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;

/**
 * The handle lifecycle of one channel of a binding: opening a new incarnation, the pause and resume, the managed
 * worker's reopen requests, closing, and the permanent retirement of a released binding. Every transition runs under
 * the channel's lock; the transport work is left to the subclass. A released binding is retired for good: once its
 * teardown began, which {@link #released()} reports without the lock, no open, resume or reopen opens a transport, also
 * not one whose caller passed the host's checks before the teardown, and a transport a reopen opened while the teardown
 * began is closed again before the reopen returns false. {@link #retire()} then closes the open handle with the close
 * steps under the same lock, so a reopen and the teardown never interleave. No Android dependency.
 */
abstract class UsbChannelLifecycle {
    /** The handle incarnations and pause state; guarded by this lifecycle's lock. */
    private final UsbChannelState state = new UsbChannelState();
    /** Whether the channel is an optional output that the managed worker may reopen. */
    private final boolean optional;
    /** The open handle incarnation, or zero while closed; mirrors {@link #state} for lock-free reads. */
    volatile long handle;
    /** Whether the handle being opened was announced with its opened record; guarded by the lock. */
    private boolean announced;
    /** Whether {@link #retire()} ran; guarded by the lock. */
    private boolean retired;

    /**
     * Creates the lifecycle of a closed channel.
     *
     * @param optional Whether the channel is an optional output that the managed worker may reopen; false for required
     *                 input.
     */
    UsbChannelLifecycle(boolean optional) {
        this.optional = optional;
    }

    /**
     * Returns a new handle incarnation.
     *
     * @return An incarnation larger than every earlier one of the process.
     */
    protected abstract long nextHandle();

    /**
     * Makes a new incarnation addressable for the managed worker and the one before the previous unaddressable.
     *
     * @param opened The new incarnation.
     * @param retiredHandle The incarnation that is no longer addressable, or zero.
     */
    protected abstract void addressable(long opened, long retiredHandle);

    /**
     * Opens the transport of a handle and starts its reader; calls {@link #announce(long)} once the transport opened
     * and its output worker exists, before the reader starts.
     *
     * @param opening The handle incarnation.
     * @throws IOException The transport could not be opened.
     */
    protected abstract void openTransport(long opening) throws IOException;

    /** Stops the output worker and releases the transport, if any. */
    protected abstract void closeTransport();

    /**
     * Records a lifecycle event for Unity.
     *
     * @param kind {@link UsbBatch#KIND_OPENED}, {@link UsbBatch#KIND_CLOSED} or {@link UsbBatch#KIND_FAILED}.
     * @param event The handle incarnation.
     */
    protected abstract void record(int kind, long event);

    /**
     * Runs the pause or close steps of the output worker and waits for them, bounded.
     *
     * @param close True for the close steps, false for the pause steps.
     * @return False when the channel has no output worker, so nothing ran.
     */
    protected abstract boolean runSteps(boolean close);

    /** Writes the closing bytes of the plan, if any; failures are ignored because the device may be gone. */
    protected abstract void writeClosing();

    /**
     * Returns whether a pause closes the handle until the resume, as for acknowledged output, rather than only
     * suspending output while input keeps flowing.
     *
     * @return True when a pause closes the handle.
     */
    protected abstract boolean closesOnPause();

    /** Resumes the suspended output of the open handle. */
    protected abstract void resumeOutput();

    /**
     * Reports a transport that could not be opened.
     *
     * @param context What was opening, such as a reopen after a pause.
     * @param error The failure.
     */
    protected abstract void openFailed(String context, IOException error);

    /**
     * Returns whether the teardown of the channel's binding began; read without the lock.
     *
     * @return True once the binding was released.
     */
    protected abstract boolean released();

    /**
     * Returns whether the host is resumed and the channel's binding is still its current one, so a resume may open the
     * channel or resume its output; read without the lock.
     *
     * @return False while the host is paused, once it was destroyed, or once another binding replaced this one.
     */
    protected abstract boolean resumable();

    /**
     * Queues the opened record of the handle being opened once. Called by {@link #openTransport(long)}.
     *
     * @param opened The handle incarnation.
     */
    protected final void announce(long opened) {
        if (!announced) {
            announced = true;
            record(UsbBatch.KIND_OPENED, opened);
        }
    }

    /**
     * Opens a new handle. The opened record precedes anything else of the handle; a handle whose transport never
     * opened is never announced, but for an optional channel its failure record still names the new incarnation, so
     * the channel's managed owner retries it even when its first open failed. Only the new incarnation and the one
     * before it stay addressable. A retired channel never opens.
     *
     * @throws IOException The transport could not be opened or the binding was released; an announced handle, and
     *                     every handle of an optional channel, is followed by a failure record.
     */
    synchronized void open() throws IOException {
        if (ended()) {
            throw new IOException("the binding was released");
        }
        long h = nextHandle();
        long retiredHandle = state.opening(h);
        handle = h;
        announced = false;
        addressable(h, retiredHandle);
        try {
            openTransport(h);
        }
        catch (IOException | RuntimeException error) {
            state.closed(h);
            handle = 0;
            closeTransport();
            if (announced || optional) {
                record(UsbBatch.KIND_FAILED, h);
            }
            throw error instanceof IOException ? (IOException) error : new IOException(error);
        }
    }

    /**
     * Runs the pause steps. A channel that closes on pause then closes its handle until {@link #resume()}; otherwise
     * the handle stays open for its input, with output suspended. An optional channel whose handle is already closed
     * is paused as well, so no pending retry reopens it in the background.
     */
    synchronized void pause() {
        if (handle == 0) {
            if (optional) {
                state.suspend();
            }
            return;
        }
        if (!runSteps(false)) {
            return;
        }
        if (closesOnPause()) {
            long h = handle;
            handle = 0;
            state.closed(h);
            closeTransport();
            state.suspend();
            record(UsbBatch.KIND_CLOSED, h);
        }
    }

    /**
     * Ends a pause: reopens a paused channel whose handle was closed, or resumes the suspended output. A retired
     * channel stays closed. The host's state is checked again once the lock is held, right before anything opens: a
     * resume that was queued behind a blocked pause and is overtaken by a newer pause, or whose binding was replaced,
     * opens nothing and leaves the channel paused, so the next genuine resume opens it once.
     */
    synchronized void resume() {
        if (ended() || !resumable()) {
            return;
        }
        if (state.resume() && handle == 0) {
            try {
                open();
            }
            catch (IOException error) {
                openFailed("could not reopen after the pause", error);
            }
            return;
        }
        if (handle != 0) {
            resumeOutput();
        }
    }

    /**
     * Reopens an optional output channel for the managed worker, closing its previous handle without steps. Only the
     * newest incarnation, or the one before it while the channel is closed, may ask: a request of a retired handle
     * never closes a newer transport, a paused channel never reopens before its resume, and a retired channel never
     * reopens. The host's state is checked once the lock is held, before the transport is touched: a request that
     * arrives after the host paused but before the pause reached the channel, such as the retry of a failed optional
     * CDC setup, opens no device and leaves any open handle to the pause, so the next genuine resume opens the
     * channel once. A transport opened while the binding's teardown began is closed again at once.
     * <p>
     * The managed worker's thread calls this synchronously, so its exit after a stop can wait here: first for this
     * channel's lock, which a running terminal action holds until its steps ended, for example a pause blackout that
     * waits for every one of its acknowledgements, then for the transport's open, up to the USB control-transfer timeout
     * of 1,000 ms per CDC setup transfer. Unity's main thread never waits for it.
     *
     * @param requested The handle the request names.
     * @return True when a new handle opened and stays open; its opened record precedes anything else of the handle.
     */
    synchronized boolean reopen(long requested) {
        if (!optional || ended() || !resumable() || !state.mayReopen(requested)) {
            return false;
        }
        long previous = handle;
        if (previous != 0) {
            handle = 0;
            state.closed(previous);
            closeTransport();
            record(UsbBatch.KIND_CLOSED, previous);
        }
        try {
            open();
        }
        catch (IOException error) {
            openFailed("could not reopen", error);
            return false;
        }
        if (ended()) {
            // The teardown began while the transport opened: a released binding never keeps a new connection.
            close(0, false, UsbBatch.KIND_CLOSED);
            return false;
        }
        return true;
    }

    /**
     * Closes a handle: optionally runs the close steps, then the closing bytes, then releases the transport.
     *
     * @param h The handle to close, or zero for whichever is open.
     * @param steps Whether the prearmed close steps run first.
     * @param kind The lifecycle record: {@link UsbBatch#KIND_CLOSED} or {@link UsbBatch#KIND_FAILED}.
     * @return True when the handle was open.
     */
    synchronized boolean close(long h, boolean steps, int kind) {
        long current = handle;
        if (current == 0 || (h != 0 && h != current)) {
            return false;
        }
        if (steps) {
            runSteps(true);
        }
        writeClosing();
        handle = 0;
        state.closed(current);
        closeTransport();
        record(kind, current);
        return true;
    }

    /**
     * Retires the channel for good, as the last step of its binding's teardown: the open handle closes with the close
     * steps, and nothing opens the channel again.
     *
     * @return True when a handle was open.
     */
    synchronized boolean retire() {
        retired = true;
        state.suspend();
        return close(0, true, UsbBatch.KIND_CLOSED);
    }

    /**
     * Returns whether the channel may never open again. Caller holds the lock.
     *
     * @return True once retired or once the binding's teardown began.
     */
    private boolean ended() {
        return retired || released();
    }
}
