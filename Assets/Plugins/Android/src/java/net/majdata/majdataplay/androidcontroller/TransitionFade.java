package net.majdata.majdataplay.androidcontroller;

import java.util.function.Supplier;

/**
 * One short dim-and-reveal over a window that just received the game: the effect rises to {@link #PEAK_ALPHA} black in
 * {@link #RISE_MS} and eases out over the rest of {@link #DURATION_MS}. It never changes the game view, the window or
 * the game layer; the effect is a separate drawable or layer that the owner creates for one animation and disposes
 * again. No Android dependency, so the rules can be tested without a device. UI thread only.
 *
 * <p>Each animation has its own token. Starting another animation, {@link #cancel()}, the animation's end, a cancelled
 * animation and an independent {@link #WATCHDOG_MS} watchdog all end it through the same idempotent step, which
 * removes the watchdog, stops the animation and disposes that animation's own effect; a late callback of an earlier
 * token changes nothing, so no effect can outlive its animation or stay on screen.
 */
final class TransitionFade {
    /** The full animation length in milliseconds. */
    static final long DURATION_MS = 210;
    /** The rise to the peak in milliseconds. */
    static final long RISE_MS = 70;
    /** The peak opacity of the black effect. */
    static final float PEAK_ALPHA = 0.22f;
    /** The uptime after which an animation ends even when its animator never reported the end, in milliseconds. */
    static final long WATCHDOG_MS = 350;

    /** The visible effect of one animation. */
    interface Effect {
        /**
         * Shows the effect at an opacity.
         *
         * @param alpha The opacity from 0 to 1.
         */
        void alpha(float alpha);

        /** Removes the effect and releases its resources; called exactly once. */
        void dispose();
    }

    /** A running animation. */
    interface Animation {
        /** Stops the animation; its frame and end callbacks may no longer run. */
        void cancel();
    }

    /** Receives the progress of an animation. */
    interface Frame {
        /**
         * Accepts a frame.
         *
         * @param fraction The elapsed fraction of the duration, from 0 to 1.
         */
        void at(float fraction);
    }

    /** Runs animations, such as Android's {@code ValueAnimator}. */
    interface Animator {
        /**
         * Starts an animation.
         *
         * @param durationMs The duration in milliseconds.
         * @param frame Receives every frame.
         * @param done Runs once when the animation ended or was cancelled; may run before this returns.
         * @return The running animation, or null when it already ended.
         */
        Animation start(long durationMs, Frame frame, Runnable done);
    }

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

    /** Runs the animations. */
    private final Animator animator;
    /** Posts the watchdog. */
    private final Timer timer;
    /** The token of the current animation; every end increments it. */
    private long token;
    /** The effect of the current animation, or null while none runs. */
    private Effect effect;
    /** The current animation, or null. */
    private Animation animation;
    /** The watchdog of the current animation, or null. */
    private Runnable watchdog;

    /**
     * Creates an idle fade.
     *
     * @param animator Runs the animations.
     * @param timer Posts the watchdog.
     */
    TransitionFade(Animator animator, Timer timer) {
        this.animator = animator;
        this.timer = timer;
    }

    /**
     * Returns the effect opacity at a point of the animation: a linear rise to the peak, then a quadratic ease-out to
     * zero.
     *
     * @param fraction The elapsed fraction of {@link #DURATION_MS}.
     * @return The opacity from 0 to {@link #PEAK_ALPHA}.
     */
    static float alpha(float fraction) {
        float elapsed = fraction * DURATION_MS;
        if (!(elapsed > 0) || elapsed >= DURATION_MS) {
            return 0f;
        }
        if (elapsed < RISE_MS) {
            return PEAK_ALPHA * elapsed / RISE_MS;
        }
        float fall = (elapsed - RISE_MS) / (DURATION_MS - RISE_MS);
        float remaining = 1f - fall;
        return PEAK_ALPHA * remaining * remaining;
    }

    /**
     * Ends the current animation and starts a new one, unless animations are off or no effect can be created, such
     * as for a window that is gone or has no size.
     *
     * @param enabled Whether the system runs animations.
     * @param factory Creates the effect; returns null, or throws, when none can be shown.
     * @return True while the new animation runs.
     */
    boolean play(boolean enabled, Supplier<Effect> factory) {
        cancel();
        if (!enabled) {
            return false;
        }
        Effect created;
        try {
            created = factory.get();
        }
        catch (RuntimeException error) {
            return false;
        }
        if (created == null) {
            return false;
        }
        long current = ++token;
        effect = created;
        Runnable guard = () -> finish(current);
        watchdog = guard;
        timer.schedule(guard, WATCHDOG_MS);
        try {
            created.alpha(0f);
            Animation started = animator.start(DURATION_MS, fraction -> frame(current, fraction), guard);
            if (token == current && effect != null) {
                animation = started;
            }
            else if (started != null) {
                // The animation ended while it started; it belongs to no token any more.
                started.cancel();
            }
        }
        catch (RuntimeException error) {
            finish(current);
        }
        return running();
    }

    /**
     * Returns whether an animation runs.
     *
     * @return True while an effect is shown.
     */
    boolean running() {
        return effect != null;
    }

    /** Ends the current animation at once and disposes its effect; does nothing while none runs. */
    void cancel() {
        finish(token);
    }

    /**
     * Shows a frame of an animation that is still current.
     *
     * @param current The token of the animation.
     * @param fraction The elapsed fraction.
     */
    private void frame(long current, float fraction) {
        if (token == current && effect != null) {
            effect.alpha(alpha(fraction));
        }
    }

    /**
     * Ends an animation once: the watchdog is removed, the animation stopped and its effect disposed.
     *
     * @param ended The token of the animation that ends.
     */
    private void finish(long ended) {
        if (ended != token || effect == null) {
            return;
        }
        Effect disposed = effect;
        Animation stopped = animation;
        Runnable guard = watchdog;
        effect = null;
        animation = null;
        watchdog = null;
        token++;
        try {
            if (guard != null) {
                timer.cancel(guard);
            }
            if (stopped != null) {
                stopped.cancel();
            }
        }
        finally {
            disposed.dispose();
        }
    }
}
