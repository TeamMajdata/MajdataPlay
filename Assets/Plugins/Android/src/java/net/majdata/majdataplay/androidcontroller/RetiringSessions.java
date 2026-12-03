package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;
import java.util.function.ToLongFunction;

/**
 * The stopped sessions whose external surfaces still wait for release, each with the Activity that owns its Unity
 * player. A session leaves when it drained or when its Activity's engine shut down. No Android dependencies.
 *
 * <p>Sessions are added and removed on the UI thread. Unity reads {@link #displaySession} and {@link #displayEpoch}
 * from its own thread, so every method holds the instance lock.
 *
 * @param <S> The session type.
 */
final class RetiringSessions<S> {
    /** The waiting sessions. */
    private final ArrayList<S> sessions = new ArrayList<>();
    /** The owner of each waiting session, at the same index. */
    private final ArrayList<Object> owners = new ArrayList<>();

    /**
     * Adds a session that waits for its surfaces; adding a waiting session again changes nothing.
     *
     * @param session The session.
     * @param owner The Activity that owns the session's player.
     */
    synchronized void add(S session, Object owner) {
        if (sessions.contains(session)) {
            return;
        }
        sessions.add(session);
        owners.add(owner);
    }

    /**
     * Removes a session that drained.
     *
     * @param session The session.
     * @return True when the session was waiting.
     */
    synchronized boolean remove(S session) {
        int index = sessions.indexOf(session);
        if (index < 0) {
            return false;
        }
        sessions.remove(index);
        owners.remove(index);
        return true;
    }

    /**
     * Removes and returns the sessions of an Activity whose engine shut down.
     *
     * @param owner The Activity.
     * @return The sessions of that Activity, in the order they were added.
     */
    synchronized List<S> finish(Object owner) {
        List<S> finished = of(owner);
        for (S session : finished) {
            remove(session);
        }
        return finished;
    }

    /**
     * Returns the waiting sessions of an Activity without removing them.
     *
     * @param owner The Activity.
     * @return A snapshot of those sessions, in the order they were added.
     */
    synchronized List<S> of(Object owner) {
        ArrayList<S> owned = new ArrayList<>();
        for (int i = 0; i < sessions.size(); i++) {
            if (owners.get(i) == owner) {
                owned.add(sessions.get(i));
            }
        }
        return owned;
    }

    /**
     * Returns whether a session waits.
     *
     * @param session The session.
     * @return True while it waits.
     */
    synchronized boolean contains(S session) {
        return sessions.contains(session);
    }

    /**
     * Returns the number of waiting sessions.
     *
     * @return The count.
     */
    synchronized int size() {
        return sessions.size();
    }

    /**
     * Returns the render session that owns, or may still own, Unity's output. A stopped session whose detach Unity
     * refused may still render into its former external surface, so it keeps the output external after the feature was
     * switched off, or switched on again without an external surface, until Unity queued its detach. A session whose
     * output is still returning to the phone keeps reading {@link RenderSession#RETURNING} even when another one reads
     * {@link RenderSession#NONE}, so Unity never resizes a phone surface that is not ready. Any thread.
     *
     * @param live The render session of the live session, or {@link RenderSession#NONE} without one.
     * @param session Reads the render session of a waiting session; called under the lock, so it must not block.
     * @return {@code live} when it is a positive session, else the newest positive session a waiting session still
     *         holds, else {@link RenderSession#RETURNING} when the live or a waiting session is returning, else
     *         {@link RenderSession#NONE}.
     */
    synchronized long displaySession(long live, ToLongFunction<S> session) {
        if (live > RenderSession.NONE) {
            return live;
        }
        // Session identifiers grow process-wide, so the largest positive one is the newest.
        long newest = RenderSession.NONE;
        boolean returning = live == RenderSession.RETURNING;
        for (S waiting : sessions) {
            long value = session.applyAsLong(waiting);
            if (value > newest) {
                newest = value;
            }
            else if (value == RenderSession.RETURNING) {
                returning = true;
            }
        }
        if (newest > RenderSession.NONE) {
            return newest;
        }
        return returning ? RenderSession.RETURNING : RenderSession.NONE;
    }

    /**
     * Returns the latest route epoch of the live session and the waiting ones, so Unity also notices the surface
     * changes a stopped session queues, such as its detach Unity accepted at last. Any thread.
     *
     * @param live The route epoch of the live session, or {@link SurfaceRetirement#NONE} without one.
     * @param epoch Reads the route epoch of a waiting session; called under the lock, so it must not block.
     * @return The largest of the epochs, which grow process-wide, or {@link SurfaceRetirement#NONE} before any change.
     */
    synchronized long displayEpoch(long live, ToLongFunction<S> epoch) {
        long latest = live;
        for (S waiting : sessions) {
            latest = Math.max(latest, epoch.applyAsLong(waiting));
        }
        return latest;
    }
}
