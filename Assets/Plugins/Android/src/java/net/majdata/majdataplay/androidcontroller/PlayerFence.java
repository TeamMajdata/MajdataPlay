package net.majdata.majdataplay.androidcontroller;

import java.util.concurrent.Executor;
import java.util.function.BooleanSupplier;

/**
 * Confirms that one specific Unity player has run a surface route change it queued. No Android dependencies.
 *
 * <p>{@code displayChanged} posts its surface change (Unity's {@code J0}) to the {@code Looper} of the player's
 * {@code UnityMain} thread. {@code UnityPlayer.invokeOnMainThread} feeds a different queue, which the player drains on
 * every frame, so a job queued there may run before that {@code Looper} has dequeued {@code J0}; no number of round
 * trips through it proves that {@code J0} ran. The fence therefore uses that queue only to enter the owning player's
 * {@code UnityMain} thread, and from there appends a completion marker to the tail of the {@code Looper} that the thread
 * runs. {@code J0} was posted to the same {@code Looper} before the fence started, so the marker runs only after
 * {@code J0} has run. The marker then returns to the UI thread.
 *
 * <p>The fence is bound to the player it was started on. No other player, such as a replaced Activity's player
 * that still runs, can complete it, and it cannot complete while the route change is still queued on its player.
 */
final class PlayerFence {
    /** The main thread of one Unity player. */
    public interface Player {
        /**
         * Queues a job on this player's main thread; only called from the Android UI thread.
         * @param job The job to run on the player's main thread.
         */
        void scheduleOnPlayerMain(Runnable job);

        /**
         * Appends a job to the tail of the {@code Looper} message queue that the calling thread runs; only called on
         * this player's main thread.
         * @param job The job to run once every message queued before it has run.
         * @return True when the job was queued; false when the calling thread runs no player {@code Looper}, and the job
         *         is dropped.
         */
        boolean postOnOwningMainLooper(Runnable job);
    }

    private PlayerFence() {}

    /**
     * Starts a fence on the Android UI thread: the player's main thread, then the tail of its {@code Looper}, then the
     * UI thread.
     * @param player The player that received the route change; every stage runs on this player only.
     * @param postOnUi Posts a job to the Android UI thread.
     * @param isAlive Returns whether the owning Activity still runs; once false the fence never confirms, and the
     *                retired surfaces wait for the engine shutdown instead.
     * @param onConfirmed Runs on the UI thread at most once, after the player's {@code Looper} has run every message
     *                    queued before the fence started.
     */
    public static void confirm(Player player, Executor postOnUi, BooleanSupplier isAlive, Runnable onConfirmed) {
        if (!isAlive.getAsBoolean()) return;
        player.scheduleOnPlayerMain(() -> {
            // A thread without a player Looper cannot order the marker behind J0: never confirm early.
            player.postOnOwningMainLooper(() -> postOnUi.execute(() -> {
                if (isAlive.getAsBoolean()) onConfirmed.run();
            }));
        });
    }
}
