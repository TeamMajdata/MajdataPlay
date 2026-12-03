package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;
import java.util.ArrayDeque;
import java.util.Arrays;

import java.util.List;

/**
 * The output owner of one channel. It serializes every physical write on its own thread, so neither Unity nor a USB
 * reader ever blocks on a device, and supports both output policies of the open plan:
 * <ul>
 * <li><b>Latest frame.</b> Only the newest payload is kept. A failed write reports its failure and is retried after a
 * bounded, doubling backoff; a newer payload replaces the pending one meanwhile, so an old color is never replayed.</li>
 * <li><b>Acknowledged.</b> Commands are written in submission order and every write result is reported; the managed
 * worker matches the replies.</li>
 * </ul>
 * The terminal steps are prearmed when the channel opens. {@link #terminate} rejects newer payloads, cancels a
 * delayed retry, waits for the write in flight, fences the replies of the last acknowledged command, and then writes
 * the steps, each confirmed by its exact expected reply when it has one, before the caller releases the handle. A step
 * whose reply could still be the late reply of an earlier command is reported unconfirmed. A handle that never
 * received a lit payload is left alone. A pause keeps the newest accepted latest frame, also an explicit dark one, and
 * {@link #resume()} shows that frame, never an older one. A latest-frame channel with a frame lifetime darkens its
 * lamps with the first pause step once the game stopped renewing the frame, without Unity running. The lifetime also
 * bounds a lit frame that waits for its retry after a failed write: the worker wakes at the frame's expiry even during
 * the backoff and darkens instead of ever writing the expired frame. A frame submitted with its game renewal time
 * expires by that time, not by its submission, and every lit frame is checked against its expiry again right before it
 * is written, also after a blocking re-arm, so an expired frame is darkened instead of written. An optional refresh of
 * the dark frame the lamps already show is checked the same way and dropped unwritten once its lifetime ended, while a
 * blackout of lamps that may still be lit is always written. The frame in flight keeps its own deadline, which only a
 * renewal of that frame extends: a newer frame accepted meanwhile, such as during a blocking re-arm, never extends it,
 * and supersedes it, so the frame in flight is dropped unwritten after the re-arm
 * and the newer frame is written instead, never after it. A latest-frame channel with a refresh interval writes the
 * frame it wrote last again once the interval passed without another write, for controllers that fall back to their
 * own lights without regular writes. The refresh starts only after a lit frame was written on this handle since it
 * opened, waits while a newer frame or a retry is pending, never writes a frame past its lifetime, also not the game's
 * dark frame, and ends at once when a pause or close is requested. A resume of such a handle shows the game's newest
 * frame again, also an unchanged dark one, and refreshes it. A pause or close accepted while a write waits for its
 * re-arm drops that write, so nothing is written between the request and the terminal steps. An acknowledged command
 * may carry its exact expected reply; the fence before terminal steps completes only with that reply or with the
 * managed worker's settlement of that very command. No Android dependency.
 */
final class UsbOutputWorker {
    /** The output policy of independent frames. */
    static final int LATEST_FRAME = UsbOpenPlan.OUTPUT_LATEST_FRAME;
    /** The output policy of acknowledged commands. */
    static final int ACKNOWLEDGED = UsbOpenPlan.OUTPUT_ACKNOWLEDGED;
    /** The most acknowledged commands waiting; more are rejected so the managed worker retries. */
    static final int MAX_COMMANDS = 64;

    /** Writes payloads to the device; blocking and bounded. */
    interface Writer {
        /**
         * Writes one payload.
         *
         * @param payload The payload.
         * @return Bytes returned by the transfer, such as a control IN transfer's data, or null.
         * @throws IOException The write failed.
         */
        byte[] write(byte[] payload) throws IOException;

        /**
         * Re-arms output after a failure without touching input.
         *
         * @return False when output can never succeed on this handle again.
         */
        boolean rearm();
    }

    /** Waits for the exact reply that confirms a terminal step. */
    interface Replies {
        /** Starts collecting replies for a step; earlier bytes are forgotten. */
        void begin();

        /**
         * Records that a managed command was written; its replies are collected until the next fence.
         *
         * @param operation The command's operation, with which the managed worker settles it.
         * @param expected The command's exact expected reply, or null when only its settlement completes it.
         */
        void written(long operation, byte[] expected);

        /**
         * Waits until the reply of the last managed command is complete, so none of it can confirm a terminal step,
         * and forgets it. The reply is complete once the command's own expected reply arrived or the managed worker
         * settled that command, never because of other bytes, such as a valid reply of another command.
         *
         * @param windowMs The longest time a reply may take after its command was written, in milliseconds.
         * @return True when no command was outstanding or its reply completed; false when no complete reply arrived
         *         within the window, so a late one could still be mistaken for a step's.
         * @throws InterruptedException The wait was interrupted.
         */
        boolean fence(long windowMs) throws InterruptedException;

        /**
         * Waits until the collected replies contain an expected byte sequence.
         *
         * @param expected The complete expected reply.
         * @param deadlineMs The longest wait in milliseconds.
         * @return True when the reply arrived in time.
         * @throws InterruptedException The wait was interrupted.
         */
        boolean await(byte[] expected, long deadlineMs) throws InterruptedException;
    }

    /** Receives the result of every write. */
    interface Listener {
        /**
         * Reports a completed operation.
         *
         * @param operation The operation Unity supplied.
         * @param status The status, one of the {@code UsbBatch.STATUS_*} constants.
         * @param returned Bytes the transfer returned, or null.
         */
        void completed(long operation, int status, byte[] returned);

        /**
         * Reports the outcome of a terminal action.
         *
         * @param confirmed Whether every step was written and confirmed.
         * @param detail A diagnostic message.
         */
        void terminal(boolean confirmed, String detail);
    }

    /** One queued acknowledged command. */
    private static final class Command {
        /** The operation. */
        final long operation;
        /** The payload. */
        final byte[] payload;
        /** The exact expected reply, or null when only the managed worker's settlement completes it. */
        final byte[] expected;

        /**
         * Creates a command.
         *
         * @param operation The operation.
         * @param payload The payload.
         * @param expected The exact expected reply, or null.
         */
        Command(long operation, byte[] payload, byte[] expected) {
            this.operation = operation;
            this.payload = payload;
            this.expected = expected;
        }
    }

    /** The output policy. */
    private final int policy;
    /** The device writer. */
    private final Writer writer;
    /** The write result receiver. */
    private final Listener listener;
    /** The reply matcher of acknowledged terminal steps, or null. */
    private final Replies replies;
    /** The first retry delay of a latest-frame channel. */
    private final long retryFirstMs;
    /** The longest retry delay of a latest-frame channel. */
    private final long retryMaxMs;
    /** The steps of a pause. */
    private final List<UsbOpenPlan.Step> pauseSteps;
    /** The steps of a close. */
    private final List<UsbOpenPlan.Step> closeSteps;
    /** How long a latest frame stays shown without renewal, in milliseconds; zero when frames never expire. */
    private final long frameLifetimeMs;
    /** How often the frame written last is written again, in milliseconds; zero when frames are written only once. */
    private final long refreshIntervalMs;
    /** The waiting acknowledged commands. */
    private final ArrayDeque<Command> commands = new ArrayDeque<>();
    /** The worker thread. */
    private final Thread thread;

    /** The pending latest payload, or null. */
    private byte[] pending;
    /** The operation of the pending latest payload. */
    private long pendingOperation;
    /** The latest payload written successfully, or null. */
    private byte[] lastWritten;
    /** The newest latest-frame payload the game asked for, kept across a pause and an expiry, or null. */
    private byte[] desired;
    /**
     * The monotonic time at which the newest latest frame expires, or zero: the frame shown, or the frame pending for
     * its first write or its retry.
     */
    private long expiresAt;
    /** Whether the newest latest frame expired and was darkened, or dropped unwritten, until the next renewal. */
    private boolean expired;
    /** Whether a latest frame was taken for its write and is not yet being written, such as during a re-arm. */
    private boolean inFlight;
    /** The deadline of the latest frame in flight, extended only by renewals of that frame. */
    private long inFlightExpiresAt;
    /** Whether a newer latest frame was accepted while the frame in flight waited for its write. */
    private boolean inFlightSuperseded;
    /** The time before which a failed latest payload is not retried, or zero. */
    private long retryAt;
    /** The current retry delay. */
    private long retryDelay;
    /** Whether a lit payload may be shown: written, or attempted and possibly partly applied. */
    private boolean lit;
    /** Whether a lit frame was written since the handle opened or resumed, so the frame written last is refreshed. */
    private boolean refreshArmed;
    /**
     * Whether a lit frame was written since the handle opened, kept across pauses, so a resume of a refreshed channel
     * shows and refreshes the game's newest frame again, also a dark one.
     */
    private boolean shownLit;
    /** The monotonic time at which the frame written last is written again, or zero. */
    private long refreshAt;
    /** Whether output is suspended after a pause until {@link #resume()}. */
    private boolean suspended;
    /** Whether {@link #resume()} shows the newest desired latest frame again. */
    private boolean restore;
    /** Whether a terminal action was requested and runs next. */
    private boolean terminalRequested;
    /** The steps of the requested terminal action. */
    private List<UsbOpenPlan.Step> terminalSteps;
    /** Whether the requested terminal action ends the worker. */
    private boolean terminalCloses;
    /** The number of terminal actions completed; waiters watch it. */
    private long terminalsDone;
    /** Whether output must be re-armed before the next write. */
    private boolean failed;
    /** Whether the worker stopped. */
    private boolean stopped;

    /**
     * Creates and starts a worker.
     *
     * @param name The thread name.
     * @param policy {@link #LATEST_FRAME} or {@link #ACKNOWLEDGED}.
     * @param writer The device writer.
     * @param listener The write result receiver.
     * @param replies The reply matcher of acknowledged terminal steps, or null.
     * @param retryFirstMs The first retry delay of a latest-frame channel.
     * @param retryMaxMs The longest retry delay of a latest-frame channel.
     * @param pauseSteps The steps of a pause.
     * @param closeSteps The steps of a close.
     */
    UsbOutputWorker(String name, int policy, Writer writer, Listener listener, Replies replies, long retryFirstMs,
                    long retryMaxMs, List<UsbOpenPlan.Step> pauseSteps, List<UsbOpenPlan.Step> closeSteps) {
        this(name, policy, writer, listener, replies, retryFirstMs, retryMaxMs, pauseSteps, closeSteps, 0);
    }

    /**
     * Creates and starts a worker.
     *
     * @param name The thread name.
     * @param policy {@link #LATEST_FRAME} or {@link #ACKNOWLEDGED}.
     * @param writer The device writer.
     * @param listener The write result receiver.
     * @param replies The reply matcher of acknowledged terminal steps, or null.
     * @param retryFirstMs The first retry delay of a latest-frame channel.
     * @param retryMaxMs The longest retry delay of a latest-frame channel.
     * @param pauseSteps The steps of a pause.
     * @param closeSteps The steps of a close.
     * @param frameLifetimeMs How long a latest frame stays shown without renewal, in milliseconds; zero when frames
     *                        never expire. An expired frame is darkened with the first pause step.
     */
    UsbOutputWorker(String name, int policy, Writer writer, Listener listener, Replies replies, long retryFirstMs,
                    long retryMaxMs, List<UsbOpenPlan.Step> pauseSteps, List<UsbOpenPlan.Step> closeSteps,
                    long frameLifetimeMs) {
        this(name, policy, writer, listener, replies, retryFirstMs, retryMaxMs, pauseSteps, closeSteps,
                frameLifetimeMs, 0);
    }

    /**
     * Creates and starts a worker.
     *
     * @param name The thread name.
     * @param policy {@link #LATEST_FRAME} or {@link #ACKNOWLEDGED}.
     * @param writer The device writer.
     * @param listener The write result receiver.
     * @param replies The reply matcher of acknowledged terminal steps, or null.
     * @param retryFirstMs The first retry delay of a latest-frame channel.
     * @param retryMaxMs The longest retry delay of a latest-frame channel.
     * @param pauseSteps The steps of a pause.
     * @param closeSteps The steps of a close.
     * @param frameLifetimeMs How long a latest frame stays shown without renewal, in milliseconds; zero when frames
     *                        never expire. An expired frame is darkened with the first pause step.
     * @param refreshIntervalMs How often a latest-frame channel writes the frame it wrote last again while lit and
     *                          resumed, in milliseconds; zero when frames are written only once.
     */
    UsbOutputWorker(String name, int policy, Writer writer, Listener listener, Replies replies, long retryFirstMs,
                    long retryMaxMs, List<UsbOpenPlan.Step> pauseSteps, List<UsbOpenPlan.Step> closeSteps,
                    long frameLifetimeMs, long refreshIntervalMs) {
        this.policy = policy;
        this.frameLifetimeMs = policy == LATEST_FRAME && !pauseSteps.isEmpty() ? Math.max(0, frameLifetimeMs) : 0;
        this.refreshIntervalMs = policy == LATEST_FRAME ? Math.max(0, refreshIntervalMs) : 0;
        this.writer = writer;
        this.listener = listener;
        this.replies = replies;
        this.retryFirstMs = Math.max(1, retryFirstMs);
        this.retryMaxMs = Math.max(this.retryFirstMs, retryMaxMs);
        this.pauseSteps = pauseSteps;
        this.closeSteps = closeSteps;
        retryDelay = this.retryFirstMs;
        thread = new Thread(this::run, name);
        thread.setDaemon(true);
        thread.start();
    }

    /**
     * Accepts one payload: the newest frame of a latest-frame channel, which expires one lifetime after now, or the
     * next command of an acknowledged one, which only its settlement completes. Never blocks.
     *
     * @param operation The operation Unity supplied; reported with the write result.
     * @param payload The payload.
     * @return False while a terminal action runs, after a pause or stop, or when too many commands wait.
     */
    boolean submit(long operation, byte[] payload) {
        return policy == ACKNOWLEDGED ? submitCommand(operation, payload, null) : submitFrame(operation, payload, 0);
    }

    /**
     * Accepts the newest frame of a latest-frame channel. With a frame lifetime the frame expires one lifetime after
     * the game renewed it, so a frame that was already old when it was submitted stays lit only for the rest of its
     * lifetime, and one older than its lifetime is never written lit. Never blocks.
     *
     * @param operation The operation Unity supplied; reported with the write result.
     * @param payload The frame.
     * @param ageMs How long ago the game renewed the frame, in milliseconds; zero for a frame renewed now.
     * @return False for an acknowledged channel, while a terminal action runs, or after a pause or stop.
     */
    synchronized boolean submitFrame(long operation, byte[] payload, long ageMs) {
        if (policy != LATEST_FRAME || stopped || suspended || terminalRequested || payload == null
                || payload.length == 0) {
            return false;
        }
        if (pending != null) {
            listener.completed(pendingOperation, UsbBatch.STATUS_SUPERSEDED, null);
        }
        // The frame in flight keeps its own deadline; it is dropped unwritten after a re-arm in favor of this one.
        inFlightSuperseded |= inFlight;
        pending = payload;
        pendingOperation = operation;
        desired = payload;
        expired = false;
        if (frameLifetimeMs > 0) {
            expiresAt = now() - Math.max(0, ageMs) + frameLifetimeMs;
        }
        notifyAll();
        return true;
    }

    /**
     * Accepts the next command of an acknowledged channel. Never blocks.
     *
     * @param operation The operation Unity supplied; reported with the write result, and named by the managed
     *                  worker's settlement.
     * @param payload The command.
     * @param expected The command's exact expected reply, which alone completes the command before terminal steps,
     *                 or null when only the managed worker's settlement completes it.
     * @return False for a latest-frame channel, while a terminal action runs, after a pause or stop, or when too many
     *         commands wait.
     */
    synchronized boolean submitCommand(long operation, byte[] payload, byte[] expected) {
        if (policy != ACKNOWLEDGED || stopped || suspended || terminalRequested || payload == null
                || payload.length == 0 || commands.size() >= MAX_COMMANDS) {
            return false;
        }
        commands.addLast(new Command(operation, payload, expected));
        notifyAll();
        return true;
    }

    /**
     * Renews the shown latest frame without writing it: the frame stays shown until its lifetime after the game's
     * renewal. A frame that expired meanwhile is shown again. A frame in flight is renewed too unless a newer frame
     * superseded it. Never blocks.
     *
     * @param ageMs How long ago the game renewed the frame, in milliseconds.
     * @return False when the channel's frames do not expire or the worker stopped.
     */
    synchronized boolean renew(long ageMs) {
        if (stopped || frameLifetimeMs <= 0) {
            return false;
        }
        long at = now() - Math.max(0, ageMs) + frameLifetimeMs;
        if (inFlight && !inFlightSuperseded) {
            inFlightExpiresAt = Math.max(inFlightExpiresAt, at);
        }
        if (at <= expiresAt) {
            return true;
        }
        expiresAt = at;
        if (expired && !suspended && !terminalRequested && pending == null && desired != null && now() < at) {
            expired = false;
            pending = desired;
            pendingOperation = 0;
        }
        notifyAll();
        return true;
    }

    /**
     * Runs the pause or close steps after the write in flight and waits for them. Newer payloads are rejected from
     * now on; a pending payload and a delayed retry are dropped. A pause suspends output until {@link #resume()}; a
     * close stops the worker.
     *
     * @param close True for the close steps, false for the pause steps.
     * @param timeoutMs The longest wait in milliseconds.
     * @return True when the steps finished in time; their confirmation is reported to the listener.
     */
    boolean terminate(boolean close, long timeoutMs) {
        long target;
        synchronized (this) {
            if (stopped) {
                return true;
            }
            if (pending != null) {
                listener.completed(pendingOperation, UsbBatch.STATUS_SUPERSEDED, null);
                pending = null;
            }
            for (Command command : commands) {
                listener.completed(command.operation, UsbBatch.STATUS_SUPERSEDED, null);
            }
            commands.clear();
            retryAt = 0;
            // The terminal steps take precedence: no refresh is written from now on.
            refreshArmed = false;
            refreshAt = 0;
            terminalRequested = true;
            terminalSteps = close ? closeSteps : pauseSteps;
            terminalCloses = close;
            target = terminalsDone + 1;
            notifyAll();
            long deadline = System.nanoTime() + timeoutMs * 1_000_000L;
            while (terminalsDone < target && !stopped) {
                long left = (deadline - System.nanoTime()) / 1_000_000L;
                if (left <= 0) {
                    break;
                }
                try {
                    wait(left);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                    break;
                }
            }
            return terminalsDone >= target || stopped;
        }
    }

    /**
     * Ends a pause: output is accepted again, and the newest latest frame the game asked for, also an explicit dark
     * one queued behind a lit write, is written so the lamps show what the game wants. On a refreshed channel that
     * showed a lit frame since it opened, that frame is refreshed again, also the game's unchanged dark frame, so the
     * controller never falls back to its own lights. An expired frame stays dark until it is renewed.
     */
    synchronized void resume() {
        if (stopped || !suspended) {
            return;
        }
        suspended = false;
        refreshArmed = keepsAlive();
        boolean stale = frameLifetimeMs > 0 && now() >= expiresAt;
        if (restore && pending == null && desired != null) {
            if (stale) {
                expired = true;
            }
            else {
                pending = desired;
                pendingOperation = 0;
            }
        }
        restore = false;
        notifyAll();
    }

    /** Stops the worker without terminal steps, such as after the device was lost. */
    void stop() {
        synchronized (this) {
            if (stopped) {
                return;
            }
            stopped = true;
            notifyAll();
        }
        if (Thread.currentThread() != thread) {
            thread.interrupt();
        }
    }

    /**
     * Returns whether a lit payload may be shown.
     *
     * @return True after a lit write was attempted and before a terminal action darkened the lamps.
     */
    synchronized boolean lit() {
        return lit;
    }

    /**
     * Returns whether output is suspended by a pause.
     *
     * @return True between a pause and {@link #resume()}.
     */
    synchronized boolean suspended() {
        return suspended;
    }

    /** The worker loop. */
    private void run() {
        while (true) {
            byte[] payload = null;
            long operation = 0;
            byte[] expected = null;
            List<UsbOpenPlan.Step> steps = null;
            boolean closes = false;
            synchronized (this) {
                while (!stopped && !terminalRequested && !due() && !expiryDue() && !refreshDue()) {
                    try {
                        long wake = nextWake();
                        if (wake != 0) {
                            wait(Math.max(1, wake - now()));
                        }
                        else {
                            wait();
                        }
                    }
                    catch (InterruptedException interrupted) {
                        if (stopped) {
                            return;
                        }
                    }
                }
                if (stopped) {
                    return;
                }
                if (terminalRequested) {
                    steps = terminalSteps;
                    closes = terminalCloses;
                }
                else if (expiryDue()) {
                    // The game stopped renewing the frame: a pending lit frame, also one waiting for its retry, is
                    // dropped unwritten, and lamps that may be lit are darkened like a pause, without suspending
                    // output.
                    expired = true;
                    refreshArmed = false;
                    refreshAt = 0;
                    if (pending != null) {
                        listener.completed(pendingOperation, UsbBatch.STATUS_SUPERSEDED, null);
                        pending = null;
                        retryAt = 0;
                    }
                    if (lit) {
                        payload = pauseSteps.get(0).payload;
                        operation = 0;
                    }
                }
                else if (staleDarkRetry()) {
                    // A refresh of the dark frame the lamps already show failed, and its retry came after the frame's
                    // lifetime ended without renewal, when no refresh would run either: it is dropped unwritten.
                    expired = true;
                    refreshArmed = false;
                    listener.completed(pendingOperation, UsbBatch.STATUS_SUPERSEDED, null);
                    pending = null;
                    retryAt = 0;
                }
                else if (policy == ACKNOWLEDGED) {
                    Command command = commands.pollFirst();
                    payload = command.payload;
                    operation = command.operation;
                    expected = command.expected;
                }
                else {
                    if (pending == null) {
                        // Only the refresh is due: the frame written last is written again unchanged.
                        pending = lastWritten;
                        pendingOperation = 0;
                    }
                    payload = pending;
                    operation = pendingOperation;
                    pending = null;
                    retryAt = 0;
                    refreshAt = 0;
                    // The frame takes its own deadline into flight; a newer frame never moves it.
                    inFlight = true;
                    inFlightExpiresAt = expiresAt;
                    inFlightSuperseded = false;
                    if (!isTerminalPayload(payload)) {
                        lit = true;
                    }
                }
            }
            if (steps != null) {
                runTerminal(steps, closes);
                if (closes) {
                    return;
                }
                continue;
            }
            if (payload != null) {
                write(payload, operation, expected);
            }
        }
    }

    /**
     * Returns whether work is due. Caller holds the lock.
     *
     * @return True when a command waits or the pending payload's retry time came.
     */
    private boolean due() {
        if (suspended) {
            return false;
        }
        if (policy == ACKNOWLEDGED) {
            return !commands.isEmpty();
        }
        return pending != null && (retryAt == 0 || now() >= retryAt);
    }

    /**
     * Returns whether the newest latest frame expired and must be darkened or dropped. Caller holds the lock.
     *
     * @return True when its lifetime passed without renewal while a lit frame is pending, also during a retry
     *         backoff, or may be shown.
     */
    private boolean expiryDue() {
        return expiryWatched() && now() >= expiresAt;
    }

    /**
     * Returns whether the newest latest frame can expire. Caller holds the lock.
     *
     * @return True for a channel with a frame lifetime whose pending frame is lit or, with nothing pending, whose
     *         lamps may be lit, until the frame expired.
     */
    private boolean expiryWatched() {
        if (frameLifetimeMs <= 0 || expired || suspended || expiresAt == 0) {
            return false;
        }
        return pending != null ? !isTerminalPayload(pending) : lit;
    }

    /**
     * Returns whether the pending payload only retries a dark frame the lamps already show after its lifetime ended.
     * Caller holds the lock.
     *
     * @return True for a channel with a frame lifetime whose pending terminal payload equals the frame written last
     *         while no lit frame may be shown, at or after the newest frame's expiry. A blackout that darkens lamps
     *         which may still be lit is never such a retry, so it is retried until written.
     */
    private boolean staleDarkRetry() {
        return staleDarkFrame(pending, expiresAt);
    }

    /**
     * Returns whether a payload only shows again the dark frame the lamps already show, after its lifetime ended.
     * Caller holds the lock.
     *
     * @param payload The payload, or null.
     * @param deadline The expiry the payload is checked against.
     * @return True for a channel with a frame lifetime whose terminal payload equals the frame written last while no
     *         lit frame may be shown, at or after the deadline. A blackout that darkens lamps which may still be lit
     *         is never such a frame, so it is written until it succeeds.
     */
    private boolean staleDarkFrame(byte[] payload, long deadline) {
        return payload != null && !lit && frameLifetimeMs > 0 && deadline != 0 && now() >= deadline
                && isTerminalPayload(payload) && Arrays.equals(payload, lastWritten);
    }

    /**
     * Returns whether the frame written last must be written again now. Caller holds the lock.
     *
     * @return True when its refresh time came.
     */
    private boolean refreshDue() {
        return refreshWatched() && now() >= refreshAt;
    }

    /**
     * Returns whether the frame written last is refreshed. Caller holds the lock.
     *
     * @return True for a channel with a refresh interval that wrote a lit frame since the handle opened or resumed,
     *         while nothing newer is pending or waiting for its retry, no terminal action is requested, the output is
     *         not suspended and the newest frame, lit or dark, is within its lifetime.
     */
    private boolean refreshWatched() {
        return refreshIntervalMs > 0 && refreshArmed && refreshAt != 0 && lastWritten != null && pending == null
                && !suspended && !terminalRequested && !expired && (frameLifetimeMs <= 0 || now() < expiresAt);
    }

    /**
     * Returns whether the refresh keeps the game's frame shown after a resume. Caller holds the lock.
     *
     * @return True for a latest-frame channel with a refresh interval that wrote a lit frame since it opened.
     */
    private boolean keepsAlive() {
        return policy == LATEST_FRAME && refreshIntervalMs > 0 && shownLit;
    }

    /**
     * Schedules the next refresh after a successful latest-frame write. Caller holds the lock.
     *
     * @param payload The payload just written.
     */
    private void scheduleRefresh(byte[] payload) {
        if (refreshIntervalMs <= 0) {
            return;
        }
        // A handle that never showed a lit frame is left alone; once lit, also the game's dark frames are refreshed.
        if (!isTerminalPayload(payload)) {
            refreshArmed = true;
            shownLit = true;
        }
        refreshAt = refreshArmed ? now() + refreshIntervalMs : 0;
    }

    /**
     * Returns the next time the worker must wake without a notification. Caller holds the lock.
     *
     * @return The earliest of a delayed retry, the expiry of the newest frame and the refresh of the frame written
     *         last, or zero when none is due.
     */
    private long nextWake() {
        long wake = 0;
        if (pending != null && retryAt != 0) {
            wake = retryAt;
        }
        if (expiryWatched()) {
            wake = wake == 0 ? expiresAt : Math.min(wake, expiresAt);
        }
        if (refreshWatched()) {
            wake = wake == 0 ? refreshAt : Math.min(wake, refreshAt);
        }
        return wake;
    }

    /**
     * Writes one payload and reports the result; a failed latest payload is retried on the backoff unless a newer
     * one replaced it. A latest frame superseded by a newer frame during a blocking re-arm is dropped unwritten, so
     * the newer frame is written next and never after it. A lit latest frame whose own lifetime ended meanwhile is
     * never written either: the lamps are darkened with the first pause step instead. A payload whose re-arm outlasted
     * the acceptance of a pause or close is dropped unwritten, so the terminal steps are the next write.
     *
     * @param payload The payload.
     * @param operation The operation.
     * @param expected The exact expected reply of an acknowledged command, or null.
     */
    private void write(byte[] payload, long operation, byte[] expected) {
        boolean needsRearm;
        synchronized (this) {
            needsRearm = failed;
        }
        if (needsRearm && !writer.rearm()) {
            synchronized (this) {
                inFlight = false;
                listener.completed(operation, UsbBatch.STATUS_FAILED, null);
                scheduleRetry(payload, operation);
            }
            return;
        }
        synchronized (this) {
            boolean superseded = inFlightSuperseded;
            long deadline = inFlightExpiresAt;
            inFlight = false;
            inFlightSuperseded = false;
            if (terminalRequested || stopped) {
                // Checked after the re-arm, right before the write: a pause or close accepted meanwhile takes
                // precedence, so this payload is dropped unwritten and the terminal steps follow it directly.
                listener.completed(operation, UsbBatch.STATUS_SUPERSEDED, null);
                return;
            }
            if (policy == LATEST_FRAME && superseded) {
                // Checked after the re-arm, right before the write: a newer frame was accepted meanwhile, so this
                // one is dropped unwritten and the newer one is written next, never after a stale color.
                listener.completed(operation, UsbBatch.STATUS_SUPERSEDED, null);
                return;
            }
            if (expiredBeforeWrite(payload, deadline)) {
                // Checked after the re-arm, right before the write: the game's deadline passed, so the stale lit frame
                // is dropped, and lamps that may show an older lit frame are darkened instead.
                expired = true;
                refreshArmed = false;
                listener.completed(operation, UsbBatch.STATUS_SUPERSEDED, null);
                if (!lit) {
                    return;
                }
                payload = pauseSteps.get(0).payload;
                operation = 0;
            }
            else if (policy == LATEST_FRAME && staleDarkFrame(payload, deadline)) {
                // Checked after the re-arm, right before the write: an optional refresh, or its retry, of the dark
                // frame the lamps already show outlived the game's deadline without renewal, when no refresh would run
                // either, so it is dropped unwritten.
                expired = true;
                refreshArmed = false;
                refreshAt = 0;
                listener.completed(operation, UsbBatch.STATUS_SUPERSEDED, null);
                return;
            }
        }
        if (policy == ACKNOWLEDGED && replies != null) {
            // Marked before the write, so even a reply that arrives while the write returns is fenced.
            replies.written(operation, expected);
        }
        try {
            byte[] returned = writer.write(payload);
            synchronized (this) {
                failed = false;
                retryDelay = retryFirstMs;
                if (policy == LATEST_FRAME) {
                    lastWritten = payload;
                    if (isTerminalPayload(payload)) {
                        lit = false;
                    }
                    scheduleRefresh(payload);
                }
                else {
                    lit = true;
                }

                listener.completed(operation, UsbBatch.STATUS_OK, returned);
            }
        }
        catch (IOException | RuntimeException error) {
            synchronized (this) {
                failed = true;
                if (policy == ACKNOWLEDGED) {
                    lit = true;
                }
                listener.completed(operation, UsbBatch.STATUS_FAILED, null);
                scheduleRetry(payload, operation);
            }
        }
    }

    /**
     * Returns whether a latest payload about to be written is a lit frame whose own lifetime ended. Caller holds the
     * lock.
     *
     * @param payload The payload.
     * @param deadline The payload's own expiry, taken into flight with it and extended only by its renewals.
     * @return True for a lit frame of a channel with a frame lifetime at or after its expiry.
     */
    private boolean expiredBeforeWrite(byte[] payload, long deadline) {
        return policy == LATEST_FRAME && frameLifetimeMs > 0 && deadline != 0 && now() >= deadline
                && !isTerminalPayload(payload);
    }

    /**
     * Schedules a failed latest payload again after the backoff, unless a newer payload replaced it. Caller holds the
     * lock.
     *
     * @param payload The failed payload.
     * @param operation Its operation.
     */
    private void scheduleRetry(byte[] payload, long operation) {
        if (policy != LATEST_FRAME || stopped || terminalRequested || suspended) {
            return;
        }
        if (pending == null) {
            pending = payload;
            pendingOperation = operation;
        }
        retryAt = now() + retryDelay;
        retryDelay = Math.min(retryMaxMs, retryDelay * 2);
    }

    /**
     * Writes the terminal steps unless the handle never showed a lit payload, then wakes the waiters.
     *
     * @param steps The steps.
     * @param closes Whether the worker stops afterwards.
     */
    private void runTerminal(List<UsbOpenPlan.Step> steps, boolean closes) {
        boolean needed;
        boolean needsRearm;
        synchronized (this) {
            needed = lit && !steps.isEmpty();
            needsRearm = failed;
        }
        boolean confirmed = true;
        boolean owned = true;
        boolean fenced = false;
        String detail = needed ? "terminal steps confirmed" : "no lit output to darken";
        if (needed) {
            if (needsRearm) {
                writer.rearm();
            }
            for (int i = 0; i < steps.size() && confirmed; i++) {
                UsbOpenPlan.Step step = steps.get(i);
                try {
                    if (step.reply != null && replies != null) {
                        if (!fenced) {
                            // Takes reply ownership from the managed commands: a late reply of the command in
                            // flight is consumed here, never by a terminal step.
                            fenced = true;
                            owned = replies.fence(step.deadlineMs);
                        }
                        replies.begin();
                    }
                    writer.write(step.payload);
                    if (step.reply != null && replies != null && !replies.await(step.reply, step.deadlineMs)) {
                        confirmed = false;
                        detail = "terminal step " + i + " was not acknowledged within " + step.deadlineMs + " ms";
                    }
                }
                catch (IOException | RuntimeException error) {
                    confirmed = false;
                    detail = "terminal step " + i + " failed: " + error;
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                    confirmed = false;
                    detail = "terminal step " + i + " was interrupted";
                }
            }
            if (confirmed && !owned) {
                confirmed = false;
                detail = "the reply of the command in flight never completed, so a terminal reply may be its late reply";
            }
        }
        synchronized (this) {
            if (needed && confirmed) {
                lit = false;
            }
            terminalRequested = false;
            // A write that finished while the steps were requested may have scheduled a refresh; it never runs.
            refreshArmed = false;
            refreshAt = 0;
            terminalsDone++;
            if (closes) {
                stopped = true;
            }
            else {
                suspended = true;
                // The newest frame the game asked for returns on resume, also an explicit dark frame that was
                // dropped with the pending payload behind a lit write; an unchanged dark handle stays as it is unless
                // its refresh keeps the game's frame shown.
                restore = policy == LATEST_FRAME && desired != null
                        && (needed || !Arrays.equals(desired, lastWritten) || keepsAlive());
            }

            listener.terminal(confirmed, detail);
            notifyAll();
        }
    }

    /**
     * Returns whether a payload is one of the terminal payloads, so writing it darkens the lamps.
     *
     * @param payload The payload.
     * @return True for a terminal payload.
     */
    private boolean isTerminalPayload(byte[] payload) {
        for (UsbOpenPlan.Step step : closeSteps) {
            if (Arrays.equals(step.payload, payload)) {
                return true;
            }
        }
        for (UsbOpenPlan.Step step : pauseSteps) {
            if (Arrays.equals(step.payload, payload)) {
                return true;
            }
        }
        return false;
    }

    /**
     * Returns the monotonic time.
     *
     * @return Milliseconds.
     */
    private static long now() {
        return System.nanoTime() / 1_000_000L;
    }
}
