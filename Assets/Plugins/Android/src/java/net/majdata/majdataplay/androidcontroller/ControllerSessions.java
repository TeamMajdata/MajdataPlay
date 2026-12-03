package net.majdata.majdataplay.androidcontroller;

import java.util.List;
import java.util.function.ToLongFunction;

/**
 * The live controller session and the stopped sessions whose external surfaces still wait for release. No Android
 * dependencies.
 *
 * <p>A stopped session moves from live to retiring in one step under the instance lock, and Unity reads both under
 * the same lock, so a session whose detach Unity refused is never in neither place: its display state stays visible
 * while the stopping session still tears down its USB host. Sessions change on the UI thread; Unity reads
 * {@link #displaySession} and {@link #displayEpoch} from its own thread.
 *
 * @param <S> The session type.
 */
final class ControllerSessions<S> {
    /** The stopped sessions that still retire surfaces; only changed under this instance's lock. */
    private final RetiringSessions<S> retiring = new RetiringSessions<>();
    /** The live session, or null while the feature is off or no Activity exists. */
    private volatile S live;

    /**
     * Returns the live session. Any thread.
     *
     * @return The session, or null while none is live.
     */
    S live() {
        return live;
    }

    /**
     * Publishes the live session, replacing the previous one, which the caller retired first.
     *
     * @param session The new live session.
     */
    synchronized void publish(S session) {
        live = session;
    }

    /**
     * Moves a stopping session to the retiring ones before it is unpublished, so no reader observes it in neither
     * place. Retiring a session that already waits or is not live only keeps it waiting.
     *
     * @param session The stopping session.
     * @param owner The Activity that owns the session's player.
     */
    synchronized void retire(S session, Object owner) {
        retiring.add(session, owner);
        if (live == session) {
            live = null;
        }
    }

    /**
     * Removes a stopped session that drained.
     *
     * @param session The session.
     * @return True when the session was waiting.
     */
    synchronized boolean remove(S session) {
        return retiring.remove(session);
    }

    /**
     * Removes and returns the stopped sessions of an Activity whose engine shut down.
     *
     * @param owner The Activity.
     * @return The sessions of that Activity, in the order they were retired.
     */
    synchronized List<S> finish(Object owner) {
        return retiring.finish(owner);
    }

    /**
     * Returns the stopped sessions of an Activity that still wait, without removing them.
     *
     * @param owner The Activity.
     * @return A snapshot of those sessions, in the order they were retired.
     */
    synchronized List<S> retiringOf(Object owner) {
        return retiring.of(owner);
    }

    /**
     * Returns whether a stopped session still waits.
     *
     * @param session The session.
     * @return True while it waits.
     */
    synchronized boolean retiring(S session) {
        return retiring.contains(session);
    }

    /**
     * Returns the render session that owns, or may still own, Unity's output. Any thread.
     *
     * @param session Reads the render session of a session; called under the lock, so it must not block.
     * @return The live session's positive render session when it has one, else the newest one a stopped session still
     *         holds, else {@link RenderSession#RETURNING} while an output still returns to the phone, else
     *         {@link RenderSession#NONE}; see {@link RetiringSessions#displaySession}.
     */
    synchronized long displaySession(ToLongFunction<S> session) {
        S current = live;
        long value = current == null ? RenderSession.NONE : session.applyAsLong(current);
        return retiring.displaySession(value, session);
    }

    /**
     * Returns the latest route epoch of the live session and of the stopped sessions that still retire surfaces. Any
     * thread.
     *
     * @param epoch Reads the route epoch of a session; called under the lock, so it must not block.
     * @return The largest of the epochs, or {@link SurfaceRetirement#NONE} before any change.
     */
    synchronized long displayEpoch(ToLongFunction<S> epoch) {
        S current = live;
        long value = current == null ? SurfaceRetirement.NONE : epoch.applyAsLong(current);
        return retiring.displayEpoch(value, epoch);
    }
}
