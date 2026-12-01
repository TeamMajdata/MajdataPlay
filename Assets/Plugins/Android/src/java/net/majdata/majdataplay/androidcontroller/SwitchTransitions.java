package net.majdata.majdataplay.androidcontroller;

import java.util.concurrent.atomic.AtomicLong;

/**
 * Orders the master switch transitions Unity queues for the UI thread. Each call captures the value it was made with
 * and a monotonic token, so an off and an on queued before the UI thread runs are both applied in call order: the off
 * stops the session and the on starts a new one, instead of both reading the latest value and leaving the old session
 * with its old binding in place. The attach shortcut follows only the newest transition. No Android dependency.
 */
final class SwitchTransitions {
    /** The token of the newest queued transition. */
    private final AtomicLong newest = new AtomicLong();

    /** One queued transition. */
    static final class Transition {
        /** Whether the transition switches the feature on. */
        final boolean on;
        /** The monotonic token of the transition. */
        final long token;

        /**
         * Creates a transition.
         *
         * @param on Whether the transition switches the feature on.
         * @param token The monotonic token.
         */
        Transition(boolean on, long token) {
            this.on = on;
            this.token = token;
        }
    }

    /** Applies transitions on the UI thread. */
    interface Target {
        /**
         * Starts or stops the session of the current Activity.
         *
         * @param on Whether the session runs after the transition.
         */
        void session(boolean on);

        /**
         * Enables or disables the USB attach shortcut.
         *
         * @param on Whether the shortcut is enabled.
         */
        void attachAlias(boolean on);
    }

    /**
     * Queues a transition with the value of the call. Any thread.
     *
     * @param on Whether the transition switches the feature on.
     * @return The transition to apply on the UI thread.
     */
    Transition queue(boolean on) {
        return new Transition(on, newest.incrementAndGet());
    }

    /**
     * Applies a transition with its own captured value. The session follows every transition in order; the attach
     * shortcut follows only the newest one, so a burst of transitions writes the component state once. UI thread.
     *
     * @param transition The transition.
     * @param target Applies the transition.
     */
    void apply(Transition transition, Target target) {
        target.session(transition.on);
        if (transition.token == newest.get()) {
            target.attachAlias(transition.on);
        }
    }

    /**
     * Returns whether a transition is the newest one queued.
     *
     * @param transition The transition.
     * @return True when no transition was queued after it.
     */
    boolean newest(Transition transition) {
        return transition.token == newest.get();
    }
}
