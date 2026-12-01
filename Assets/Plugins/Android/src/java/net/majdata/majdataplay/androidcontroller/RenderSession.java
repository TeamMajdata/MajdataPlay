package net.majdata.majdataplay.androidcontroller;

import java.util.concurrent.atomic.AtomicLong;

/**
 * The external render session Unity reads to learn which display owns its output. No Android dependencies.
 *
 * <p>A session is published once Unity accepted an external surface. Closing the external window does not end it by
 * itself: while Unity refuses the detach it may still render into the former surface, whose buffer must never become
 * the phone baseline. The session therefore stays visible until Unity queued the detach, or until a new surface
 * replaced it.
 *
 * <p>Session identifiers are process-wide and never zero. {@link #current()} may be read from any thread; every other
 * method runs on the Android UI thread.
 */
final class RenderSession {
    /** The session Unity reads while the phone owns its output. */
    static final long NONE = 0;
    /** The source of session identifiers; process-wide so that no recreated controller reuses one. */
    private static final AtomicLong IDS = new AtomicLong();

    /** The session that owns, or may still own, Unity's output, or {@link #NONE}. */
    private volatile long current = NONE;

    /**
     * Returns the session that owns, or may still own, Unity's output. Any thread.
     *
     * @return The session, or {@link #NONE} once Unity queued the detach of the last surface.
     */
    long current() {
        return current;
    }

    /**
     * Publishes a new session after Unity accepted an external surface.
     *
     * @return The new session.
     */
    long bound() {
        current = IDS.incrementAndGet();
        return current;
    }

    /**
     * Follows an attempt to move Unity's output back to the phone. Only an accepted detach ends the session; a refused
     * one keeps it visible until a retry is accepted.
     *
     * @param queued Whether Unity queued the detach.
     */
    void detach(boolean queued) {
        if (queued) {
            current = NONE;
        }
    }
}
