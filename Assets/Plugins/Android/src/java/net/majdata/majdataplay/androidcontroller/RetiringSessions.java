package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * The stopped sessions whose external surfaces still wait for release, each with the Activity that owns its Unity
 * player. A session leaves when it drained or when its Activity's engine shut down. No Android dependencies; UI thread
 * only.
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
    void add(S session, Object owner) {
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
    boolean remove(S session) {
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
    List<S> finish(Object owner) {
        ArrayList<S> finished = new ArrayList<>();
        for (int i = 0; i < sessions.size(); i++) {
            if (owners.get(i) == owner) {
                finished.add(sessions.get(i));
            }
        }
        for (S session : finished) {
            remove(session);
        }
        return finished;
    }

    /**
     * Returns whether a session waits.
     *
     * @param session The session.
     * @return True while it waits.
     */
    boolean contains(S session) {
        return sessions.contains(session);
    }

    /**
     * Returns the number of waiting sessions.
     *
     * @return The count.
     */
    int size() {
        return sessions.size();
    }
}
