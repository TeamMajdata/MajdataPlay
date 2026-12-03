package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * Checks the dim-and-reveal transition: its curve, the skip cases, and that every way an animation ends disposes its
 * own effect exactly once, so no effect, watchdog or animation can outlive it and a late callback of an earlier
 * animation never touches a newer one.
 */
public final class TransitionFadeTest {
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

    /** A recorded effect. */
    private static class Effect implements TransitionFade.Effect {
        /** Every opacity shown. */
        final List<Float> alphas = new ArrayList<>();
        /** The number of disposals. */
        int disposed;

        @Override
        public void alpha(float alpha) {
            if (disposed != 0) {
                throw new AssertionError("a disposed effect was drawn");
            }
            alphas.add(alpha);
        }

        @Override
        public void dispose() {
            disposed++;
        }
    }

    /** A recorded animation. */
    private static final class Run implements TransitionFade.Animation {
        /** The frame callback. */
        TransitionFade.Frame frame;
        /** The end callback. */
        Runnable done;
        /** Whether it was cancelled. */
        boolean cancelled;

        @Override
        public void cancel() {
            cancelled = true;
        }
    }

    /** An animator that records its runs, or ends them synchronously. */
    private static final class Animator implements TransitionFade.Animator {
        /** The started runs. */
        final List<Run> runs = new ArrayList<>();
        /** Whether a run ends before {@code start} returns, like a zero animator duration scale. */
        boolean synchronous;
        /** Whether starting throws. */
        boolean failing;

        @Override
        public TransitionFade.Animation start(long durationMs, TransitionFade.Frame frame, Runnable done) {
            if (failing) {
                throw new IllegalStateException("no animator");
            }
            Run run = new Run();
            run.frame = frame;
            run.done = done;
            runs.add(run);
            if (synchronous) {
                frame.at(1f);
                done.run();
            }
            return run;
        }
    }

    /** A timer whose tasks run only when the test fires them. */
    private static final class Timer implements TransitionFade.Timer {
        /** The scheduled tasks. */
        final List<Runnable> tasks = new ArrayList<>();
        /** The delays of every schedule. */
        final List<Long> delays = new ArrayList<>();

        @Override
        public void schedule(Runnable task, long delayMs) {
            tasks.add(task);
            delays.add(delayMs);
        }

        @Override
        public void cancel(Runnable task) {
            tasks.removeIf(posted -> posted == task);
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Ignored.
     */
    public static void main(String[] args) {
        curve();
        lifecycle();
        System.out.println("PASS: " + checks + " display transition checks");
    }

    /** The opacity rises to the peak, then eases out to zero. */
    private static void curve() {
        float rise = TransitionFade.RISE_MS / (float) TransitionFade.DURATION_MS;
        check(TransitionFade.alpha(0f) == 0f && TransitionFade.alpha(1f) == 0f, "the fade starts and ends clear");
        check(Math.abs(TransitionFade.alpha(rise) - TransitionFade.PEAK_ALPHA) < 1e-4f, "the peak is reached after the rise");
        check(TransitionFade.alpha(rise / 2) < TransitionFade.PEAK_ALPHA && TransitionFade.alpha(rise / 2) > 0f,
            "the rise is gradual");
        float previous = TransitionFade.PEAK_ALPHA;
        for (int step = 1; step <= 10; step++) {
            float value = TransitionFade.alpha(rise + (1f - rise) * step / 10f);
            check(value <= previous, "the reveal never darkens again");
            previous = value;
        }
        check(TransitionFade.alpha(rise + (1f - rise) / 2) < TransitionFade.PEAK_ALPHA / 2,
            "the reveal eases out: half way it is below half the peak");
        check(TransitionFade.PEAK_ALPHA >= 0.2f && TransitionFade.PEAK_ALPHA <= 0.25f && TransitionFade.RISE_MS >= 60
            && TransitionFade.RISE_MS <= 80 && TransitionFade.DURATION_MS - TransitionFade.RISE_MS >= 120
            && TransitionFade.DURATION_MS - TransitionFade.RISE_MS <= 150 && TransitionFade.WATCHDOG_MS == 350,
            "the timing is a short dim-and-reveal with a 350 ms watchdog");
        check(TransitionFade.alpha(Float.NaN) == 0f && TransitionFade.alpha(-1f) == 0f && TransitionFade.alpha(2f) == 0f,
            "out-of-range progress shows nothing");
    }

    /** Every way an animation ends disposes its own effect exactly once. */
    private static void lifecycle() {
        Animator animator = new Animator();
        Timer timer = new Timer();
        TransitionFade fade = new TransitionFade(animator, timer);

        // Disabled animations, no effect and a failing factory skip at once and leave nothing behind.
        check(!fade.play(false, () -> {
            throw new AssertionError("an effect was created with animations off");
        }), "reduced motion skips the effect");
        check(!fade.play(true, () -> null) && !fade.play(true, () -> {
            throw new IllegalStateException("window gone");
        }), "a missing window or zero-size host skips the effect");
        check(animator.runs.isEmpty() && timer.tasks.isEmpty() && !fade.running(), "a skipped fade schedules nothing");

        // A normal end.
        Effect first = new Effect();
        check(fade.play(true, () -> first) && fade.running(), "the fade runs");
        check(timer.tasks.size() == 1 && timer.delays.get(0) == TransitionFade.WATCHDOG_MS, "the watchdog is armed");
        check(first.alphas.size() == 1 && first.alphas.get(0) == 0f, "the effect starts clear");
        Run run = animator.runs.get(0);
        run.frame.at(TransitionFade.RISE_MS / (float) TransitionFade.DURATION_MS);
        check(Math.abs(first.alphas.get(1) - TransitionFade.PEAK_ALPHA) < 1e-4f, "frames drive the effect");
        run.done.run();
        check(first.disposed == 1 && !fade.running() && timer.tasks.isEmpty() && run.cancelled,
            "the end disposes the effect, removes the watchdog and stops the animation");
        run.done.run();
        run.frame.at(0.5f);
        check(first.disposed == 1 && first.alphas.size() == 2, "a repeated end or late frame changes nothing");

        // A second animation replaces the first synchronously; the first one's late callbacks never reach it.
        Effect second = new Effect();
        Effect third = new Effect();
        fade.play(true, () -> second);
        Run secondRun = animator.runs.get(1);
        fade.play(true, () -> third);
        check(second.disposed == 1 && third.disposed == 0 && timer.tasks.size() == 1, "beginning twice disposes the first");
        secondRun.frame.at(0.3f);
        secondRun.done.run();
        check(third.disposed == 0 && third.alphas.size() == 1 && fade.running(),
            "a stale frame or end of the replaced animation never touches the new one");

        // The watchdog ends an animation whose end callback never arrives.
        timer.tasks.get(0).run();
        check(third.disposed == 1 && !fade.running() && animator.runs.get(2).cancelled, "the watchdog ends a stuck fade");

        // Cancel, then a late end: disposed once.
        Effect fourth = new Effect();
        fade.play(true, () -> fourth);
        Run fourthRun = animator.runs.get(3);
        fade.cancel();
        fourthRun.done.run();
        fade.cancel();
        check(fourth.disposed == 1 && timer.tasks.isEmpty() && fourthRun.cancelled, "cancel followed by end disposes once");

        // An animator that ends synchronously, such as with a zero duration scale.
        animator.synchronous = true;
        Effect fifth = new Effect();
        check(!fade.play(true, () -> fifth) && fifth.disposed == 1 && timer.tasks.isEmpty(),
            "a synchronous completion leaves no effect or watchdog");
        animator.synchronous = false;

        // An animator that fails to start disposes the new effect at once.
        animator.failing = true;
        Effect sixth = new Effect();
        check(!fade.play(true, () -> sixth) && sixth.disposed == 1 && timer.tasks.isEmpty() && !fade.running(),
            "a failed start disposes the effect");
        animator.failing = false;

        // A disposal that throws still clears the state, so the next fade starts cleanly.
        Effect broken = new Effect() {
            @Override
            public void dispose() {
                super.dispose();
                throw new IllegalStateException("layer gone");
            }
        };
        fade.play(true, () -> broken);
        try {
            fade.cancel();
        }
        catch (IllegalStateException expected) {
            checks++;
        }
        check(broken.disposed == 1 && !fade.running() && timer.tasks.isEmpty(), "a failed disposal leaves no state behind");
        Effect last = new Effect();
        check(fade.play(true, () -> last) && last.disposed == 0, "a fade starts after a failed disposal");
        fade.cancel();
        check(last.disposed == 1 && !fade.running(), "every effect was disposed");
    }
}
