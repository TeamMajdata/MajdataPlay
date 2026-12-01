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
 * delayed retry, waits for the write in flight and then writes the steps, each confirmed by its exact expected reply
 * when it has one, before the caller releases the handle. A handle that never received a lit payload is left alone. No
 * Android dependency.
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

        /**
         * Creates a command.
         *
         * @param operation The operation.
         * @param payload The payload.
         */
        Command(long operation, byte[] payload) {
            this.operation = operation;
            this.payload = payload;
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
    /** The time before which a failed latest payload is not retried, or zero. */
    private long retryAt;
    /** The current retry delay. */
    private long retryDelay;
    /** Whether a lit payload may be shown: written, or attempted and possibly partly applied. */
    private boolean lit;
    /** Whether output is suspended after a pause until {@link #resume()}. */
    private boolean suspended;
    /** Whether the pause darkened a lit latest payload that {@link #resume()} shows again. */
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
        this.policy = policy;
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
     * Accepts one payload: the newest frame of a latest-frame channel, or the next command of an acknowledged one.
     * Never blocks.
     *
     * @param operation The operation Unity supplied; reported with the write result.
     * @param payload The payload.
     * @return False while a terminal action runs, after a pause or stop, or when too many commands wait.
     */
    synchronized boolean submit(long operation, byte[] payload) {
        if (stopped || suspended || terminalRequested || payload == null || payload.length == 0) {
            return false;
        }
        if (policy == ACKNOWLEDGED) {
            if (commands.size() >= MAX_COMMANDS) {
                return false;
            }
            commands.addLast(new Command(operation, payload));
            notifyAll();
            return true;
        }
        if (pending != null) {
            listener.completed(pendingOperation, UsbBatch.STATUS_SUPERSEDED, null);
        }
        pending = payload;
        pendingOperation = operation;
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
     * Ends a pause: output is accepted again, and the last lit latest payload is written again so the lamps show what
     * they showed before the pause.
     */
    synchronized void resume() {
        if (stopped || !suspended) {
            return;
        }
        suspended = false;
        if (restore && pending == null) {
            pending = lastWritten;
            pendingOperation = 0;
            notifyAll();
        }
        restore = false;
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
            List<UsbOpenPlan.Step> steps = null;
            boolean closes = false;
            synchronized (this) {
                while (!stopped && !terminalRequested && !due()) {
                    try {
                        if (pending != null && retryAt != 0) {
                            wait(Math.max(1, retryAt - now()));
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
                else if (policy == ACKNOWLEDGED) {
                    Command command = commands.pollFirst();
                    payload = command.payload;
                    operation = command.operation;
                }
                else {
                    payload = pending;
                    operation = pendingOperation;
                    pending = null;
                    retryAt = 0;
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
            write(payload, operation);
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
     * Writes one payload and reports the result; a failed latest payload is retried on the backoff unless a newer
     * one replaced it.
     *
     * @param payload The payload.
     * @param operation The operation.
     */
    private void write(byte[] payload, long operation) {
        boolean needsRearm;
        synchronized (this) {
            needsRearm = failed;
        }
        if (needsRearm && !writer.rearm()) {
            synchronized (this) {
                listener.completed(operation, UsbBatch.STATUS_FAILED, null);
                scheduleRetry(payload, operation);
            }
            return;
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
        String detail = needed ? "terminal steps confirmed" : "no lit output to darken";
        if (needed) {
            if (needsRearm) {
                writer.rearm();
            }
            for (int i = 0; i < steps.size() && confirmed; i++) {
                UsbOpenPlan.Step step = steps.get(i);
                try {
                    if (step.reply != null && replies != null) {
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
        }
        synchronized (this) {
            if (needed && confirmed) {
                lit = false;
            }
            terminalRequested = false;
            terminalsDone++;
            if (closes) {
                stopped = true;
            }
            else {
                suspended = true;
                restore = needed && policy == LATEST_FRAME && lastWritten != null && !isTerminalPayload(lastWritten);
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
