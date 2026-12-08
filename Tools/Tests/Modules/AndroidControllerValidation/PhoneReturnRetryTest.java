package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * Checks that an unanswered phone confirmation keeps retrying after the master switch stopped its session: switching
 * the feature off clears the session's posted work, both while the Activity runs and while it is paused, and the output
 * must still reach the phone with exactly one detach.
 */
public final class PhoneReturnRetryTest {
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

    /** A substitute phone holder with a valid surface. */
    private static final class Holder {
    }

    /** A UI thread handler whose posted work runs only when the test advances it. */
    private static final class Timer implements PhoneReturnRetry.Timer {
        /** The posted tasks, in posting order. */
        final List<Runnable> tasks = new ArrayList<>();

        @Override
        public void schedule(Runnable task, long delayMs) {
            tasks.add(task);
        }

        @Override
        public void cancel(Runnable task) {
            tasks.removeIf(posted -> posted == task);
        }

        /** Drops every posted task, like {@code Handler.removeCallbacksAndMessages(null)}. */
        void clearAll() {
            tasks.clear();
        }

        /** Runs every task posted so far, as if their delay elapsed. */
        void elapse() {
            List<Runnable> due = new ArrayList<>(tasks);
            tasks.clear();
            for (Runnable task : due) {
                task.run();
            }
        }
    }

    /**
     * One display session that detached its external surface: the same wiring as {@code ExternalDisplayController},
     * with the owning player's fences held by the test.
     */
    private static final class Display implements PhoneSurfaceReturn.Surfaces<Holder>, PhoneSurfaceReturn.Fence,
        PhoneSurfaceReturn.Listener {
        /** The phone holder, valid from the start. */
        final Holder holder = new Holder();
        /** The session's posted work. */
        final Timer timer = new Timer();
        /** The render session Unity reads. */
        final RenderSession renderSession = new RenderSession();
        /** The phone return. */
        final PhoneSurfaceReturn<Holder> phoneReturn = new PhoneSurfaceReturn<>(this, this, this);
        /** Its retry. */
        final PhoneReturnRetry retry = new PhoneReturnRetry(phoneReturn, timer, () -> true);
        /** The fences started and not answered yet, oldest first. */
        final List<Runnable> fences = new ArrayList<>();
        /** The {@code displaySurface(null)} calls. */
        int detaches;

        @Override
        public Holder find() {
            return holder;
        }

        @Override
        public boolean valid(Holder candidate) {
            return true;
        }

        @Override
        public void addCallback(Holder candidate) {
        }

        @Override
        public void removeCallback(Holder candidate) {
        }

        @Override
        public void watchLayouts(boolean watch) {
        }

        @Override
        public void confirm(Runnable onConfirmed) {
            retry.confirming();
            fences.add(onConfirmed);
        }

        @Override
        public void confirming(long generation, String trigger) {
        }

        @Override
        public void surfaceLost(long generation) {
        }

        @Override
        public void ready(long generation) {
            retry.cancel();
            renderSession.phoneReady();
        }

        /** Binds an external surface and then has Unity accept its single detach. */
        void bindAndDetach() {
            renderSession.bound();
            detaches++;
            renderSession.detach(true);
            phoneReturn.begin();
        }

        /** Loses every fence in flight, as when Unity never answers a confirmation. */
        void missFences() {
            fences.clear();
        }

        /** Answers every fence in flight. */
        void answerFences() {
            List<Runnable> answered = new ArrayList<>(fences);
            fences.clear();
            for (Runnable fence : answered) {
                fence.run();
            }
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        disabledWhileRunning();
        pausedDisabledResumed();
        System.out.println("PhoneReturnRetry: " + checks + " checks passed");
    }

    /**
     * Stops a session the way the master switch does: the session retires, its posted work is cleared, and the display
     * stop re-arms the phone retry.
     *
     * @param sessions The live and retiring sessions.
     * @param display The stopping session's display.
     */
    private static void disable(ControllerSessions<Display> sessions, Display display) {
        sessions.retire(display, "activity");
        display.timer.clearAll();
        display.retry.rearm();
    }

    /**
     * Reads the render session Unity sees.
     *
     * @param sessions The sessions.
     * @return The display session.
     */
    private static long displaySession(ControllerSessions<Display> sessions) {
        return sessions.displaySession(display -> display.renderSession.current());
    }

    /** The master switch goes off after Unity missed one confirmation while the Activity keeps running. */
    private static void disabledWhileRunning() {
        ControllerSessions<Display> sessions = new ControllerSessions<>();
        Display display = new Display();
        sessions.publish(display);
        display.retry.resume(true);
        display.bindAndDetach();
        check(displaySession(sessions) == RenderSession.RETURNING && display.fences.size() == 1,
            "the accepted detach confirms the valid phone holder");
        display.missFences();
        disable(sessions, display);
        check(displaySession(sessions) == RenderSession.RETURNING && display.timer.tasks.size() == 1,
            "the stopped session keeps the confirmation's retry after its posted work was cleared");
        display.timer.elapse();
        check(display.fences.size() == 1, "the retry starts one more confirmation");
        display.answerFences();
        check(displaySession(sessions) == RenderSession.NONE, "the answered retry hands the output to the phone");
        check(display.detaches == 1, "the return issued exactly one detach");
        check(display.timer.tasks.isEmpty(), "no retry stays posted after the return completed");
    }

    /** The Activity pauses, the master switch goes off while it is paused, and the Activity resumes. */
    private static void pausedDisabledResumed() {
        ControllerSessions<Display> sessions = new ControllerSessions<>();
        Display display = new Display();
        sessions.publish(display);
        display.retry.resume(true);
        display.bindAndDetach();
        display.retry.resume(false);
        // The paused player never answers the fence started before the pause.
        display.missFences();
        disable(sessions, display);
        display.timer.elapse();
        check(display.fences.isEmpty() && displaySession(sessions) == RenderSession.RETURNING,
            "a paused player gets no retry");
        check(display.timer.tasks.isEmpty(), "the paused retry waits for the resume instead of polling");
        // The stopped session follows its Activity's resume although the Activity no longer forwards it.
        display.retry.resume(true);
        check(display.fences.size() == 1, "the resume starts one more confirmation");
        display.answerFences();
        check(displaySession(sessions) == RenderSession.NONE, "the resumed player hands the output to the phone");
        check(display.detaches == 1, "the resume issued no second detach");
    }
}
