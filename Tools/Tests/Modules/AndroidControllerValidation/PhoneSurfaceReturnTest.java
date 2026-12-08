package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * Checks that a return to the phone completes only after the owning Activity's phone holder is valid and a fence
 * started after that holder update confirmed it, covering an already-valid holder, a delayed holder, stale callbacks
 * and fences, a replaced view, a surface destroyed while the Activity is stopped, slow fences and cancellation.
 */
public final class PhoneSurfaceReturnTest {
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

    /** A substitute phone holder. */
    private static final class Holder {
        /** The holder's name, for messages. */
        final String name;
        /** Whether its surface is valid. */
        boolean valid;

        /**
         * Creates a holder.
         *
         * @param name The holder's name.
         */
        Holder(String name) {
            this.name = name;
        }

        @Override
        public String toString() {
            return name;
        }
    }

    /** A substitute Activity window and owning player that record every call. */
    private static final class Window implements PhoneSurfaceReturn.Surfaces<Holder>, PhoneSurfaceReturn.Fence,
        PhoneSurfaceReturn.Listener {
        /** The holder of the attached phone view, or null. */
        Holder attached;
        /** The holders that carry the return's callback. */
        final List<Holder> callbacks = new ArrayList<>();
        /** Whether layouts are observed. */
        boolean watching;
        /** The fences started and not answered yet, oldest first. */
        final List<Runnable> fences = new ArrayList<>();
        /** The triggers of the confirmations started. */
        final List<String> triggers = new ArrayList<>();
        /** The completed returns. */
        int ready;

        @Override
        public Holder find() {
            return attached;
        }

        @Override
        public boolean valid(Holder holder) {
            return holder.valid;
        }

        @Override
        public void addCallback(Holder holder) {
            callbacks.add(holder);
        }

        @Override
        public void removeCallback(Holder holder) {
            callbacks.remove(holder);
        }

        @Override
        public void watchLayouts(boolean watch) {
            watching = watch;
        }

        @Override
        public void confirm(Runnable onConfirmed) {
            fences.add(onConfirmed);
        }

        @Override
        public void confirming(long generation, String trigger) {
            triggers.add(trigger);
        }

        @Override
        public void surfaceLost(long generation) {
        }

        @Override
        public void ready(long generation) {
            ready++;
        }

        /**
         * Answers one fence.
         *
         * @param index The index among the outstanding fences.
         */
        void answer(int index) {
            fences.remove(index).run();
        }

        /** Answers every outstanding fence, oldest first. */
        void answerAll() {
            while (!fences.isEmpty()) {
                answer(0);
            }
        }
    }

    /**
     * Creates a return on a window.
     *
     * @param window The window.
     * @return The return.
     */
    private static PhoneSurfaceReturn<Holder> create(Window window) {
        return new PhoneSurfaceReturn<>(window, window, window);
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        delayedHolder();
        alreadyValidHolder();
        staleFenceAndCallbacks();
        stoppedDuringReturn();
        replacedView();
        slowPlayer();
        cancelled();
        System.out.println("PhoneSurfaceReturn: " + checks + " checks passed");
    }

    /** Unity re-adds its view after the detach; its surface becomes valid on a later traversal. */
    private static void delayedHolder() {
        Window window = new Window();
        PhoneSurfaceReturn<Holder> phone = create(window);
        phone.begin();
        check(phone.waiting() && window.watching && window.fences.isEmpty(), "without a phone view the return waits");
        Holder unity = new Holder("unity");
        window.attached = unity;
        phone.layout();
        check(window.callbacks.equals(List.of(unity)) && window.watching && window.fences.isEmpty(),
            "an attached view without a valid surface is followed, not confirmed");
        unity.valid = true;
        phone.surfaceUpdated(unity);
        check(window.fences.size() == 1 && !window.watching
            && window.triggers.equals(List.of(PhoneSurfaceReturn.HOLDER_UPDATED)),
            "the created surface starts a fence after Unity's own holder callback");
        window.answerAll();
        check(window.ready == 1 && !phone.waiting() && window.callbacks.isEmpty() && !window.watching,
            "the fence completes the return and removes every callback");
        phone.surfaceUpdated(unity);
        phone.layout();
        check(window.ready == 1 && window.fences.isEmpty(), "late callbacks after the return change nothing");
    }

    /** The phone view already has a valid surface when the return starts. */
    private static void alreadyValidHolder() {
        Window window = new Window();
        PhoneSurfaceReturn<Holder> phone = create(window);
        Holder unity = new Holder("unity");
        unity.valid = true;
        window.attached = unity;
        phone.begin();
        check(window.fences.size() == 1 && window.triggers.equals(List.of(PhoneSurfaceReturn.HOLDER_VALID))
            && !window.watching && window.callbacks.equals(List.of(unity)),
            "an already-valid holder is confirmed at once");
        check(window.ready == 0, "nothing completes before the fence");
        window.answerAll();
        check(window.ready == 1 && !phone.waiting(), "its fence completes the return");
    }

    /** A holder change after a fence started supersedes that fence; callbacks of other holders are ignored. */
    private static void staleFenceAndCallbacks() {
        Window window = new Window();
        PhoneSurfaceReturn<Holder> phone = create(window);
        Holder unity = new Holder("unity");
        unity.valid = true;
        window.attached = unity;
        phone.begin();
        phone.surfaceUpdated(unity);
        check(window.fences.size() == 2, "a surface change starts a newer fence");
        window.answer(0);
        check(window.ready == 0 && phone.waiting(), "the fence started before the holder change is stale");
        Holder foreign = new Holder("foreign");
        foreign.valid = true;
        phone.surfaceUpdated(foreign);
        phone.surfaceDestroyed(foreign);
        check(window.fences.size() == 1 && phone.waiting(), "callbacks of an unbound holder are ignored");
        window.answerAll();
        check(window.ready == 1, "the newest fence completes the return");
    }

    /** The Activity stops during the return: its surface is destroyed and returns only after it resumed. */
    private static void stoppedDuringReturn() {
        Window window = new Window();
        PhoneSurfaceReturn<Holder> phone = create(window);
        Holder unity = new Holder("unity");
        unity.valid = true;
        window.attached = unity;
        phone.begin();
        unity.valid = false;
        phone.surfaceDestroyed(unity);
        check(window.watching && phone.waiting(), "a destroyed surface waits for its return");
        window.answerAll();
        check(window.ready == 0 && phone.waiting(), "a fence answered after the surface was destroyed confirms nothing");
        phone.retry();
        check(window.fences.isEmpty(), "a retry while the surface is invalid starts no fence");
        unity.valid = true;
        phone.surfaceUpdated(unity);
        window.answerAll();
        check(window.ready == 1 && !phone.waiting() && window.callbacks.isEmpty(),
            "the surface created after the resume completes the return");
    }

    /** Unity replaces its view: the callback moves to the new holder, and the old holder's callbacks are stale. */
    private static void replacedView() {
        Window window = new Window();
        PhoneSurfaceReturn<Holder> phone = create(window);
        Holder old = new Holder("old");
        window.attached = old;
        phone.begin();
        check(window.callbacks.equals(List.of(old)), "the first view is followed");
        Holder replacement = new Holder("replacement");
        window.attached = replacement;
        phone.layout();
        check(window.callbacks.equals(List.of(replacement)), "the callback moves to the replacement view");
        old.valid = true;
        phone.surfaceUpdated(old);
        check(window.fences.isEmpty(), "the replaced view's surface confirms nothing");
        replacement.valid = true;
        phone.surfaceUpdated(replacement);
        window.attached = null;
        window.answerAll();
        check(window.ready == 0 && phone.waiting() && window.watching && window.callbacks.isEmpty(),
            "a view that left the window before its fence answered is not confirmed");
        window.attached = replacement;
        phone.layout();
        window.answerAll();
        check(window.ready == 1, "the view back in the window is confirmed");
    }

    /** A fence slower than the retry interval is not overtaken by its own retries. */
    private static void slowPlayer() {
        Window window = new Window();
        PhoneSurfaceReturn<Holder> phone = create(window);
        Holder unity = new Holder("unity");
        unity.valid = true;
        window.attached = unity;
        phone.begin();
        long generation = phone.generation();
        phone.retry();
        phone.retry();
        check(window.fences.size() == 3 && phone.generation() == generation
            && window.triggers.subList(1, 3).equals(List.of(PhoneSurfaceReturn.RETRIED, PhoneSurfaceReturn.RETRIED)),
            "retries add fences in the same generation");
        window.answer(0);
        check(window.ready == 1 && !phone.waiting(), "the first, slow fence still completes the return");
        window.answerAll();
        check(window.ready == 1, "the remaining fences change nothing");
    }

    /** A new external surface or the engine shutdown cancels the return. */
    private static void cancelled() {
        Window window = new Window();
        PhoneSurfaceReturn<Holder> phone = create(window);
        Holder unity = new Holder("unity");
        window.attached = unity;
        phone.begin();
        unity.valid = true;
        phone.surfaceUpdated(unity);
        phone.cancel();
        check(!phone.waiting() && !window.watching && window.callbacks.isEmpty(), "a cancel removes every callback");
        window.answerAll();
        phone.surfaceUpdated(unity);
        phone.layout();
        phone.retry();
        check(window.ready == 0 && window.fences.isEmpty(), "nothing completes a cancelled return");
        phone.begin();
        window.answerAll();
        check(window.ready == 1, "a later return starts cleanly");
    }
}
