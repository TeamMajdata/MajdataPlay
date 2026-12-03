package net.majdata.majdataplay.androidcontroller;

import android.util.Log;

import java.util.function.BooleanSupplier;

/**
 * Keeps a {@link PhoneSurfaceReturn} confirming until the owning player answers it. No Android dependencies beyond the
 * log, so the rules can be tested without a device. UI thread only.
 *
 * <p>A confirmation that stays unanswered for {@link SurfaceRetirement#ACK_TIMEOUT_MS} starts one more while the player
 * runs, and the owning Activity's resume starts one at once, since a paused player answers no fence. The retry also
 * belongs to a stopped session that is still returning: switching the feature off clears the session's posted work, so
 * {@link #rearm()} posts the retry again, and the session keeps following its Activity's resumed state through
 * {@link #resume(boolean)}. A retry only starts another fence on the phone holder; it never issues another detach.
 */
final class PhoneReturnRetry {
    /** The log tag. */
    private static final String TAG = "ExternalDisplay";

    /** Posts delayed work on the UI thread. */
    interface Timer {
        /**
         * Runs a task once after a delay, unless it is cancelled first.
         *
         * @param task The task.
         * @param delayMs The delay in milliseconds.
         */
        void schedule(Runnable task, long delayMs);

        /**
         * Cancels every pending run of a task.
         *
         * @param task The task.
         */
        void cancel(Runnable task);
    }

    /** The return whose confirmation is retried. */
    private final PhoneSurfaceReturn<?> phoneReturn;
    /** Posts the retry. */
    private final Timer timer;
    /** Returns whether the owning player still runs and processes fences, that is the engine did not shut down. */
    private final BooleanSupplier running;
    /** Starts one more confirmation when the last one stayed unanswered. */
    private final Runnable tick = this::tick;
    /** Whether the owning Activity is resumed. */
    private boolean resumed;

    /**
     * Creates the retry of a return.
     *
     * @param phoneReturn The return whose confirmation is retried.
     * @param timer Posts the retry on the UI thread.
     * @param running Returns whether the owning player still runs; false once its engine shuts down.
     */
    PhoneReturnRetry(PhoneSurfaceReturn<?> phoneReturn, Timer timer, BooleanSupplier running) {
        this.phoneReturn = phoneReturn;
        this.timer = timer;
        this.running = running;
    }

    /**
     * Returns whether the owning Activity is resumed.
     *
     * @return The value of the last {@link #resume(boolean)}.
     */
    boolean resumed() {
        return resumed;
    }

    /** Restarts the timeout because a confirmation was just started. */
    void confirming() {
        schedule();
    }

    /**
     * Follows the owning Activity's resumed state; a resume starts one more confirmation at once, because a fence
     * started while the player was paused may only run now.
     *
     * @param value Whether the Activity is resumed.
     */
    void resume(boolean value) {
        resumed = value;
        if (value && phoneReturn.waiting() && running.getAsBoolean()) {
            phoneReturn.retry();
        }
    }

    /**
     * Posts the retry again after the owner's posted work was cleared, for example when the session stopped while the
     * output still returns to the phone. Starts no confirmation and no detach by itself.
     */
    void rearm() {
        if (phoneReturn.waiting()) {
            schedule();
        }
    }

    /** Stops retrying because the return completed or ended. */
    void cancel() {
        timer.cancel(tick);
    }

    /** Posts the retry, replacing a pending one. */
    private void schedule() {
        timer.cancel(tick);
        timer.schedule(tick, SurfaceRetirement.ACK_TIMEOUT_MS);
    }

    /** Starts one more confirmation while the last one stays unanswered and the player runs. */
    private void tick() {
        if (!phoneReturn.waiting() || !running.getAsBoolean()) {
            return;
        }
        if (!resumed) {
            // The paused player runs no fence; resume(true) retries.
            return;
        }
        Log.i(TAG, "Phone surface confirmation unanswered after " + SurfaceRetirement.ACK_TIMEOUT_MS + " ms; retrying");
        phoneReturn.retry();
    }
}
