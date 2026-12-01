package net.majdata.majdataplay.androidcontroller;

import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicReference;

/**
 * Checks the handoff of a stopping session from live to retiring: while Unity refuses its detach, a concurrent
 * {@code displaySession()}/{@code displayEpoch()} poll keeps reading its render session and epoch before, during and
 * after the USB receiver teardown that follows the handoff, and only the accepted detach turns the output back to the
 * phone. The polls read {@link ControllerSessions} exactly as {@code AndroidControllerActivityDelegate} does.
 */
public final class ControllerSessionsTest {
    /** The number of passed checks. */
    private static int checks;

    /**
     * Records one check.
     *
     * @param ok Whether the check passed.
     * @param message The failure message.
     */
    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /** The display state of one session as Unity reads it. */
    private static final class Session {
        /** The render session; stays set until Unity queued the detach. */
        volatile long render;
        /** The route epoch. */
        volatile long epoch;

        /**
         * Creates a session that holds an external surface.
         *
         * @param render The render session.
         * @param epoch The route epoch.
         */
        Session(long render, long epoch) {
            this.render = render;
            this.epoch = epoch;
        }
    }

    /**
     * Reads the render session Unity polls, as {@code AndroidControllerActivityDelegate.displaySession()} does.
     *
     * @param sessions The live and retiring sessions.
     * @return The render session.
     */
    private static long displaySession(ControllerSessions<Session> sessions) {
        return sessions.displaySession(session -> session.render);
    }

    /**
     * Reads the route epoch Unity polls, as {@code AndroidControllerActivityDelegate.displayEpoch()} does.
     *
     * @param sessions The live and retiring sessions.
     * @return The route epoch.
     */
    private static long displayEpoch(ControllerSessions<Session> sessions) {
        return sessions.displayEpoch(session -> session.epoch);
    }

    /**
     * Polls both values from another thread, as Unity's render thread does, while the caller is blocked.
     *
     * @param sessions The live and retiring sessions.
     * @return The render session and the route epoch.
     * @throws InterruptedException When the caller is interrupted while waiting for the poll.
     */
    private static long[] pollFromUnity(ControllerSessions<Session> sessions) throws InterruptedException {
        long[] polled = new long[2];
        Thread unity = new Thread(() -> {
            polled[0] = displaySession(sessions);
            polled[1] = displayEpoch(sessions);
        }, "UnityMain");
        unity.start();
        unity.join();
        return polled;
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     * @throws InterruptedException When a polling thread is interrupted.
     */
    public static void main(String[] args) throws InterruptedException {
        Object activity = new Object();

        // Review case M1 (round 4): the feature is switched off while Unity refuses the external session's detach.
        ControllerSessions<Session> sessions = new ControllerSessions<>();
        check(displaySession(sessions) == RenderSession.NONE && displayEpoch(sessions) == SurfaceRetirement.NONE,
            "no session reads 0/0");
        Session external = new Session(1, 1);
        sessions.publish(external);
        long[] before = pollFromUnity(sessions);
        check(before[0] == 1 && before[1] == 1, "before the stop: the live external session reads 1/1");
        sessions.retire(external, activity);
        check(sessions.live() == null && sessions.retiring(external), "the stop moves the session to retiring");
        // The USB receiver teardown runs after the handoff; Unity polls from its own thread meanwhile.
        long[] during = pollFromUnity(sessions);
        check(during[0] == 1 && during[1] == 1, "during the USB teardown: the refused detach keeps 1/1");
        long[] after = pollFromUnity(sessions);
        check(after[0] == 1 && after[1] == 1, "after the USB teardown: the refused detach keeps 1/1");
        // Unity accepts the retried detach: the render session ends and the epoch moves on.
        external.render = RenderSession.NONE;
        external.epoch = 2;
        long[] accepted = pollFromUnity(sessions);
        check(accepted[0] == RenderSession.NONE && accepted[1] == 2, "the accepted detach reads 0/2");
        check(sessions.remove(external) && !sessions.retiring(external), "the acknowledgement drains the session");
        check(!sessions.remove(external), "a drained session is removed once");

        // Retiring a session that is not live, as a detach after a drained stop does, keeps the live one.
        Session live = new Session(3, 3);
        sessions.publish(live);
        sessions.retire(external, activity);
        check(sessions.live() == live && displaySession(sessions) == 3, "retiring another session keeps the live one");
        check(sessions.finish(activity).size() == 1 && !sessions.retiring(external), "finish releases the Activity's");
        sessions.retire(live, activity);
        sessions.retire(live, activity);
        check(sessions.finish(activity).size() == 1, "retiring a waiting session again changes nothing");

        // A concurrent poll never observes 0/0 across repeated handoffs while every stopped detach is refused: each
        // session is retired before it is unpublished, and the previous one drains only while a newer one is live.
        ControllerSessions<Session> racing = new ControllerSessions<>();
        AtomicBoolean done = new AtomicBoolean();
        AtomicReference<String> failure = new AtomicReference<>();
        long[] polls = new long[1];
        Thread unity = new Thread(() -> {
            while (!done.get()) {
                long session = displaySession(racing);
                long epoch = displayEpoch(racing);
                polls[0]++;
                if (session == RenderSession.NONE || epoch == SurfaceRetirement.NONE) {
                    failure.compareAndSet(null, "observed " + session + "/" + epoch + " while a detach was refused");
                }
            }
        }, "UnityMain");
        Session first = new Session(1, 1);
        racing.publish(first);
        unity.start();
        Session previous = first;
        for (int i = 2; i < 200_000 && failure.get() == null; i++) {
            racing.retire(previous, activity);
            // The USB receiver teardown of the stopped session.
            Thread.yield();
            Session next = new Session(i, i);
            racing.publish(next);
            racing.remove(previous);
            previous = next;
        }
        done.set(true);
        unity.join();
        check(failure.get() == null, String.valueOf(failure.get()));
        check(polls[0] > 0, "Unity polled during the handoffs");
        System.out.println("ControllerSessions: " + checks + " checks passed");
    }
}
