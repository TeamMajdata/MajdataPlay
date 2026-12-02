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
 * <p>An accepted detach does not hand the output to the phone at once either: Unity first re-adds its phone
 * {@code SurfaceView}, whose new surface it renders into only after its holder callbacks ran. Until the owning Activity
 * confirmed that holder ({@link #phoneReady()}), the session reads {@link #RETURNING}, so Unity neither resizes nor
 * releases phone scaling for a surface it does not render into yet.
 *
 * <p>Session identifiers are process-wide and always positive. {@link #current()} may be read from any thread; every
 * other method runs on the Android UI thread.
 */
final class RenderSession {
    /** The session Unity reads while the phone owns its output and renders into a ready phone surface. */
    static final long NONE = 0;
    /**
     * The session Unity reads after it accepted the detach while its phone surface is not confirmed yet: neither an
     * external display nor the phone may be resized.
     */
    static final long RETURNING = -1;
    /** The source of session identifiers; process-wide so that no recreated controller reuses one. */
    private static final AtomicLong IDS = new AtomicLong();

    /** The session that owns, or may still own, Unity's output, or {@link #NONE}. */
    private volatile long current = NONE;

    /**
     * Returns the session that owns, or may still own, Unity's output. Any thread.
     *
     * @return The positive session, {@link #RETURNING} from the accepted detach until the phone surface is ready, or
     *         {@link #NONE} afterwards.
     */
    long current() {
        return current;
    }

    /**
     * Returns whether Unity accepted the detach and the phone surface is not confirmed yet. UI thread.
     *
     * @return True while the session reads {@link #RETURNING}.
     */
    boolean returning() {
        return current == RETURNING;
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
     * Follows an attempt to move Unity's output back to the phone. Only an accepted detach ends the session, and then
     * only into {@link #RETURNING}; a refused one keeps it visible until a retry is accepted.
     *
     * @param queued Whether Unity queued the detach.
     */
    void detach(boolean queued) {
        if (queued) {
            current = RETURNING;
        }
    }

    /**
     * Hands the output to the phone once the owning Activity confirmed that Unity renders into its phone surface again.
     * Changes nothing unless the session is {@link #RETURNING}: a newer external session keeps the output.
     *
     * @return True when the session moved from {@link #RETURNING} to {@link #NONE}.
     */
    boolean phoneReady() {
        if (current != RETURNING) {
            return false;
        }
        current = NONE;
        return true;
    }
}
