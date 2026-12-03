package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * Checks the two-phase hand-off of Unity's primary output from the phone to an external surface against a stand-in
 * player driven through the real {@link PlayerDisplayAccess}: the phone view stays attached until both the route
 * fence and the first external buffer arrived, in either order; a refused or failed submission, a timeout, a
 * duplicate tap, a phone holder change, a cancellation, a stale acknowledgement and a replaced player or view never
 * remove it or commit; a rollback queues the still-attached phone holder again, or detaches the window without one.
 * The first buffer is only ever the successful copy of the submitted surface that {@link FirstFrameProbe} requests: a
 * texture update after a resize or a visibility change, without a producer buffer, never counts.
 */
public final class ExternalHandoffTest {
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

    /**
     * Creates a fresh external target of the stand-in player's surface type.
     *
     * @return The target.
     */
    private static PlayerDisplayAccessTest.Surface external() {
        return new PlayerDisplayAccessTest.Surface();
    }

    /** The owning Activity, its player, phone view and holder, as the controller's port sees them. */
    private static final class Rig implements ExternalHandoff.Port, ExternalHandoff.Listener, PlayerDisplayAccess.PhoneRoot {
        /** The adapter under test, resolved on the stand-in player. */
        final PlayerDisplayAccess access =
            new PlayerDisplayAccess(PlayerDisplayAccessTest.Player.class, PlayerDisplayAccessTest.Surface.class);
        /** The owning player. */
        final PlayerDisplayAccessTest.Player player = new PlayerDisplayAccessTest.Player();
        /** The phone surface of the attached holder. */
        final PlayerDisplayAccessTest.Surface phoneSurface = new PlayerDisplayAccessTest.Surface();
        /** The player's frame layout. */
        final Object frame = new Object();
        /** The phone root view's parent. */
        Object parent = frame;
        /** The phone view's holder. */
        Object holder = "phone holder 1";
        /** Whether the phone holder's surface is valid. */
        boolean holderValid = true;
        /** Whether the Activity replaced its player. */
        boolean replaced;
        /** The holders observed by the hand-off. */
        final List<Object> watched = new ArrayList<>();
        /** The route fences started and not answered yet. */
        final List<Runnable> fences = new ArrayList<>();
        /** The acknowledged tickets. */
        final List<Long> acknowledged = new ArrayList<>();
        /** The invalidated tickets. */
        final List<Long> invalidated = new ArrayList<>();
        /** The phone view removals. */
        int detaches;
        /** Whether a phone holder callback reached the hand-off during a removal. */
        boolean observedRemoval;
        /** The hand-off under test. */
        final ExternalHandoff handoff = new ExternalHandoff(this, this);

        @Override
        public boolean submit(Object surface) {
            requireOwner();
            return access.submit(player, surface);
        }

        @Override
        public void confirmRoute(Runnable onConfirmed) {
            fences.add(onConfirmed);
        }

        @Override
        public Object phoneHolder() {
            return holder;
        }

        @Override
        public void watchPhone(Object observed, boolean watch) {
            if (watch) {
                watched.add(observed);
            }
            else {
                watched.remove(observed);
            }
        }

        @Override
        public String commit() {
            if (replaced) {
                return "the owning Unity player was replaced";
            }
            return access.commit(player, this);
        }

        @Override
        public Object validPhoneSurface() {
            return holderValid && parent == frame ? phoneSurface : null;
        }

        @Override
        public boolean rebindPhone(Object phone) {
            requireOwner();
            return access.submit(player, phone);
        }

        @Override
        public void acknowledged(long ticket) {
            acknowledged.add(ticket);
        }

        @Override
        public void invalidated(long ticket) {
            invalidated.add(ticket);
        }

        @Override
        public Object frame() {
            return frame;
        }

        @Override
        public Object parent() {
            return parent;
        }

        @Override
        public void detach() {
            detaches++;
            // Removing the view destroys its holder; a hand-off still observing it would see that callback.
            observedRemoval = !watched.isEmpty();
            parent = null;
            holderValid = false;
        }

        /** Delivers a phone holder callback, such as a resize of the same holder, to every observer. */
        void holderCallback() {
            if (!watched.isEmpty()) {
                handoff.phoneHolderChanged();
            }
        }

        /** Answers every route fence started so far: the player's {@code Looper} ran the queued changes. */
        void runFences() {
            List<Runnable> due = new ArrayList<>(fences);
            fences.clear();
            for (Runnable fence : due) {
                fence.run();
            }
        }

        /**
         * Returns whether the phone view is still attached and Unity still follows its holder.
         *
         * @return True while the view is attached and the override clear.
         */
        boolean phoneAttached() {
            return parent == frame && detaches == 0 && !access.overridden(player);
        }

        /** Throws when the Activity replaced its player. */
        private void requireOwner() {
            if (replaced) {
                throw new IllegalStateException("the owning Unity player was replaced");
            }
        }
    }

    /** The submitted surface as {@link FirstFrameProbe} sees it: a copy succeeds once the producer queued a buffer. */
    private static final class Copies implements FirstFrameProbe.Port {
        /** The hand-off whose submission is probed. */
        final Rig rig;
        /** The probe under test. */
        final FirstFrameProbe probe = new FirstFrameProbe(this);
        /** Whether Unity queued a buffer on the submitted surface. */
        boolean bufferQueued;
        /** Whether copies fail for another reason than a missing buffer. */
        boolean copiesFail;
        /** The submissions of the copies in flight. */
        final List<Long> inFlight = new ArrayList<>();
        /** The scheduled retries. */
        final List<Runnable> scheduled = new ArrayList<>();
        /** The reported copy failures. */
        int failures;

        /**
         * Creates the copier of a rig's submission.
         *
         * @param rig The rig.
         */
        Copies(Rig rig) {
            this.rig = rig;
        }

        @Override
        public boolean current(long ticket) {
            return ticket == rig.handoff.ticket();
        }

        @Override
        public void copy(long ticket) {
            inFlight.add(ticket);
        }

        @Override
        public void schedule(Runnable task, long delayMs) {
            scheduled.add(task);
        }

        @Override
        public void cancel(Runnable task) {
            scheduled.remove(task);
        }

        @Override
        public void presented(long ticket) {
            rig.handoff.framePresented(ticket);
        }

        @Override
        public boolean failed(long ticket, Throwable error) {
            failures++;
            // The TextureView fallback keeps waiting; the hand-off timeout rolls it back.
            return true;
        }

        /** Completes every copy in flight against the surface's current content. */
        void completeCopies() {
            List<Long> due = new ArrayList<>(inFlight);
            inFlight.clear();
            for (long ticket : due) {
                FirstFrameProbe.Copy outcome = copiesFail ? FirstFrameProbe.Copy.FAILED
                    : bufferQueued ? FirstFrameProbe.Copy.COPIED : FirstFrameProbe.Copy.NO_DATA;
                probe.copied(ticket, outcome);
            }
        }

        /** Runs the scheduled retries once. */
        void runScheduled() {
            List<Runnable> due = new ArrayList<>(scheduled);
            scheduled.clear();
            for (Runnable task : due) {
                task.run();
            }
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Ignored.
     */
    public static void main(String[] args) {
        routeThenFrame();
        frameThenRoute();
        coldRetry();
        failedSubmission();
        duplicateTap();
        sameHolderResize();
        cancellation();
        staleAcknowledgements();
        replacedPlayerOrView();
        timeout();
        rollbackWithoutPhoneHolder();
        refusedRollback();
        neverAttachedPhoneView();
        failedRemoval();
        textureUpdateWithoutBuffer();
        frameProbeLifecycle();
        System.out.println("PASS: " + checks + " external hand-off checks");
    }

    /** The route fence answers first, then the first external buffer arrives. */
    private static void routeThenFrame() {
        Rig rig = new Rig();
        PlayerDisplayAccessTest.Surface external = external();
        long ticket = rig.handoff.submit(external, 0);
        check(ticket != ExternalHandoff.NONE && rig.handoff.pending(), "an initialized player accepts the submission");
        check(rig.player.queued.size() == 1 && rig.player.queued.get(0) == external,
            "only the external target is queued");
        check(rig.phoneAttached() && rig.watched.contains(rig.holder),
            "the phone view stays attached and its holder is observed");
        check(rig.fences.size() == 1, "one route fence starts after the submission");
        check(rig.handoff.commit(ticket) != null && rig.phoneAttached(), "no commit before any acknowledgement");
        rig.runFences();
        check(rig.acknowledged.isEmpty() && rig.phoneAttached(), "the route fence alone does not acknowledge");
        check(rig.handoff.commit(ticket) != null && rig.phoneAttached(), "no commit with the route fence only");
        rig.handoff.framePresented(ticket);
        check(rig.acknowledged.size() == 1 && rig.acknowledged.get(0) == ticket,
            "the first external buffer completes the acknowledgement once");
        check(rig.phoneAttached(), "an acknowledgement alone removes nothing; the owner commits");
        check(rig.handoff.commit(ticket) == null, "the acknowledged submission commits");
        check(rig.detaches == 1 && rig.parent == null && rig.access.overridden(rig.player),
            "the commit sets the override and removes the phone view once");
        check(!rig.observedRemoval && rig.watched.isEmpty(),
            "the hand-off stopped observing before its own removal destroyed the holder");
        check(!rig.handoff.pending() && rig.handoff.commit(ticket) != null && rig.detaches == 1,
            "a committed hand-off never commits again");
        check(rig.handoff.rollback() == ExternalHandoff.ROLLBACK_NONE && rig.player.queued.size() == 1,
            "a committed hand-off has nothing to roll back");
    }

    /** The first external buffer arrives first, then the route fence answers. */
    private static void frameThenRoute() {
        Rig rig = new Rig();
        long ticket = rig.handoff.submit(external(), 0);
        rig.handoff.framePresented(ticket);
        check(rig.acknowledged.isEmpty() && rig.handoff.commit(ticket) != null && rig.phoneAttached(),
            "the first buffer alone does not acknowledge or commit");
        rig.handoff.framePresented(ticket);
        check(rig.acknowledged.isEmpty(), "a repeated buffer report changes nothing");
        rig.runFences();
        check(rig.acknowledged.size() == 1 && rig.phoneAttached(), "the route fence completes the acknowledgement");
        check(rig.handoff.commit(ticket) == null && rig.detaches == 1, "then the hand-off commits");
    }

    /** A cold-booted player refuses until it is initialized; a refused submission leaves nothing outstanding. */
    private static void coldRetry() {
        Rig rig = new Rig();
        rig.player.initialized = false;
        PlayerDisplayAccessTest.Surface external = external();
        check(rig.handoff.submit(external, 0) == ExternalHandoff.NONE, "a starting player refuses the submission");
        check(!rig.handoff.pending() && rig.watched.isEmpty() && rig.fences.isEmpty() && rig.phoneAttached(),
            "a refused submission leaves no observer, no fence and the phone attached");
        check(rig.handoff.rollback() == ExternalHandoff.ROLLBACK_NONE && rig.player.queued.isEmpty(),
            "a refused submission needs no rollback");
        rig.player.initialized = true;
        long ticket = rig.handoff.submit(external, 500);
        check(ticket != ExternalHandoff.NONE && rig.player.queued.size() == 1, "the retry is accepted");
        rig.runFences();
        rig.handoff.framePresented(ticket);
        check(rig.handoff.commit(ticket) == null && rig.detaches == 1, "the retried submission commits");
    }

    /** A submission the player cannot take leaves nothing outstanding. */
    private static void failedSubmission() {
        Rig rig = new Rig();
        rig.replaced = true;
        boolean thrown = false;
        try {
            rig.handoff.submit(external(), 0);
        }
        catch (IllegalStateException expected) {
            thrown = true;
        }
        check(thrown && !rig.handoff.pending() && rig.watched.isEmpty() && rig.phoneAttached(),
            "a failed submission is reported and leaves the phone attached");
    }

    /** A repeated tap or bind retry of the same target is coalesced; another target waits. */
    private static void duplicateTap() {
        Rig rig = new Rig();
        PlayerDisplayAccessTest.Surface external = external();
        long ticket = rig.handoff.submit(external, 0);
        check(rig.handoff.submit(external, 10) == ticket && rig.player.queued.size() == 1 && rig.fences.size() == 1,
            "a duplicate submission is coalesced into the outstanding one");
        boolean thrown = false;
        try {
            rig.handoff.submit(external(), 20);
        }
        catch (IllegalStateException expected) {
            thrown = true;
        }
        check(thrown && rig.player.queued.size() == 1 && rig.handoff.ticket() == ticket,
            "another target is never queued over an outstanding one");
        check(rig.phoneAttached(), "duplicates remove nothing");
    }

    /** A phone holder callback, even a resize of the same holder, invalidates the submission. */
    private static void sameHolderResize() {
        Rig rig = new Rig();
        long ticket = rig.handoff.submit(external(), 0);
        rig.holderCallback();
        check(rig.invalidated.size() == 1 && rig.invalidated.get(0) == ticket && rig.handoff.invalidated(),
            "a same-holder resize invalidates the submission");
        rig.holderCallback();
        check(rig.invalidated.size() == 1, "the invalidation is reported once");
        rig.runFences();
        rig.handoff.framePresented(ticket);
        check(rig.acknowledged.isEmpty(), "late acknowledgements of an invalidated submission are ignored");
        check(rig.handoff.commit(ticket) != null && rig.phoneAttached(), "an invalidated submission never commits");
        check(rig.handoff.rollback() == ExternalHandoff.ROLLBACK_QUEUED, "it rolls back");
        check(rig.player.queued.size() == 2 && rig.player.queued.get(1) == rig.phoneSurface && rig.phoneAttached(),
            "the rollback queues the still-attached phone holder again");
        check(!rig.handoff.pending() && rig.watched.isEmpty(), "nothing is outstanding or observed afterwards");
    }

    /** A cancellation, such as a pause, an unplug or an output switch, rolls the submission back. */
    private static void cancellation() {
        Rig rig = new Rig();
        long ticket = rig.handoff.submit(external(), 0);
        rig.handoff.framePresented(ticket);
        check(rig.handoff.rollback() == ExternalHandoff.ROLLBACK_QUEUED, "an outstanding submission rolls back");
        check(rig.player.queued.get(rig.player.queued.size() - 1) == rig.phoneSurface && rig.phoneAttached(),
            "the phone holder is queued again and the view stays attached");
        rig.runFences();
        check(rig.acknowledged.isEmpty() && rig.handoff.commit(ticket) != null && rig.phoneAttached(),
            "the fence of a cancelled submission never commits it");
    }

    /** Acknowledgements of an earlier submission never count for a later one. */
    private static void staleAcknowledgements() {
        Rig rig = new Rig();
        long first = rig.handoff.submit(external(), 0);
        rig.handoff.rollback();
        PlayerDisplayAccessTest.Surface second = external();
        long ticket = rig.handoff.submit(second, 100);
        check(ticket != first, "every submission has its own ticket");
        // The first submission's fence answers now: it proves nothing about the second target.
        rig.fences.remove(0).run();
        rig.handoff.framePresented(first);
        check(rig.acknowledged.isEmpty() && rig.handoff.commit(first) != null && rig.phoneAttached(),
            "stale acknowledgements and a stale commit change nothing");
        rig.handoff.framePresented(ticket);
        check(rig.acknowledged.isEmpty(), "the new buffer alone does not acknowledge");
        rig.runFences();
        check(rig.acknowledged.size() == 1 && rig.acknowledged.get(0) == ticket,
            "the new submission's own fence acknowledges it");
        check(rig.handoff.commit(ticket) == null && rig.detaches == 1, "and only it commits");
    }

    /** A replaced player or phone view never commits; the phone view stays attached. */
    private static void replacedPlayerOrView() {
        Rig rig = new Rig();
        long ticket = rig.handoff.submit(external(), 0);
        rig.runFences();
        rig.handoff.framePresented(ticket);
        rig.replaced = true;
        check(rig.handoff.commit(ticket) != null && rig.phoneAttached(), "a replaced player never commits");
        check(rig.handoff.rollback() == ExternalHandoff.ROLLBACK_REFUSED && rig.phoneAttached(),
            "the rollback on a replaced player is refused, so the surface waits for shutdown");

        Rig view = new Rig();
        long viewTicket = view.handoff.submit(external(), 0);
        view.runFences();
        view.handoff.framePresented(viewTicket);
        view.holder = "phone holder 2";
        check(view.handoff.commit(viewTicket) != null && view.phoneAttached(), "a replaced phone view never commits");
    }

    /** A submission without both acknowledgements expires and rolls back. */
    private static void timeout() {
        Rig rig = new Rig();
        long ticket = rig.handoff.submit(external(), 1000);
        rig.runFences();
        check(!rig.handoff.expired(1000 + ExternalHandoff.TIMEOUT_MS - 1), "not expired before the deadline");
        check(rig.handoff.expired(1000 + ExternalHandoff.TIMEOUT_MS), "expired at the deadline");
        check(rig.handoff.commit(ticket) != null && rig.phoneAttached(), "an expired submission without a buffer never commits");
        check(rig.handoff.rollback() == ExternalHandoff.ROLLBACK_QUEUED && rig.phoneAttached(),
            "the owner rolls it back into the attached phone holder");
        check(!rig.handoff.expired(Long.MAX_VALUE), "nothing expires once rolled back");
    }

    /** Without a valid phone holder the rollback detaches the window; Unity's own holder callback rebinds it later. */
    private static void rollbackWithoutPhoneHolder() {
        Rig rig = new Rig();
        rig.handoff.submit(external(), 0);
        rig.holderValid = false;
        check(rig.handoff.rollback() == ExternalHandoff.ROLLBACK_QUEUED, "the detach is queued");
        check(rig.player.queued.get(rig.player.queued.size() - 1) == null && rig.phoneAttached(),
            "a null target detaches the window and the phone view stays attached");
    }

    /** A player that stopped accepting changes refuses the rollback. */
    private static void refusedRollback() {
        Rig rig = new Rig();
        rig.handoff.submit(external(), 0);
        rig.player.initialized = false;
        check(rig.handoff.rollback() == ExternalHandoff.ROLLBACK_REFUSED && !rig.handoff.pending(),
            "a refused rollback is reported and nothing stays outstanding");
        check(rig.phoneAttached(), "the phone view stays attached");
    }

    /** A cold start may submit before the phone view was ever attached; the commit then only sets the override. */
    private static void neverAttachedPhoneView() {
        Rig rig = new Rig();
        rig.parent = null;
        rig.holder = null;
        long ticket = rig.handoff.submit(external(), 0);
        check(rig.watched.isEmpty(), "a missing phone holder is not observed");
        rig.runFences();
        rig.handoff.framePresented(ticket);
        check(rig.handoff.commit(ticket) == null && rig.detaches == 0 && rig.access.overridden(rig.player),
            "the override is set and no view is removed");
    }

    /** A failed removal keeps the submission outstanding for the rollback into the attached phone holder. */
    private static void failedRemoval() {
        Rig rig = new Rig();
        long ticket = rig.handoff.submit(external(), 0);
        rig.runFences();
        rig.handoff.framePresented(ticket);
        rig.parent = new Object();
        check(rig.handoff.commit(ticket) != null && rig.handoff.pending() && !rig.access.overridden(rig.player),
            "a phone view of another parent is not committed and the submission stays outstanding");
        rig.parent = rig.frame;
        check(rig.handoff.rollback() == ExternalHandoff.ROLLBACK_QUEUED
            && rig.player.queued.get(rig.player.queued.size() - 1) == rig.phoneSurface && rig.phoneAttached(),
            "the rollback queues the attached phone holder");
    }

    /**
     * Review case B1: on the TextureView fallback, Android reports a texture update on a resize or when the view
     * becomes visible without testing for a producer buffer. That update and UnityMain's route confirmation both arrive
     * before Unity queued any buffer; the phone view must stay attached until a copy finds the actual buffer.
     */
    private static void textureUpdateWithoutBuffer() {
        Rig rig = new Rig();
        Copies copies = new Copies(rig);
        long ticket = rig.handoff.submit(external(), 0);
        copies.probe.await(ticket);
        check(copies.inFlight.size() == 1 && copies.inFlight.get(0) == ticket,
            "the probe copies the submitted surface at once");
        copies.completeCopies();
        check(copies.scheduled.size() == 1, "a surface without a buffer is copied again later");
        // The resize or visibility update before any producer buffer only asks for an earlier copy.
        copies.probe.hint();
        check(copies.inFlight.size() == 1 && copies.scheduled.isEmpty(), "a texture update requests one copy at once");
        copies.probe.hint();
        check(copies.inFlight.size() == 1, "only one copy is in flight at a time");
        copies.completeCopies();
        rig.runFences();
        check(rig.acknowledged.isEmpty() && rig.phoneAttached(),
            "a texture update and the route confirmation without a buffer never acknowledge the submission");
        check(rig.handoff.commit(ticket) != null && rig.phoneAttached() && rig.detaches == 0,
            "the phone view is not removed before Unity's first buffer");
        for (int i = 0; i < 10; i++) {
            copies.probe.hint();
            copies.runScheduled();
            copies.completeCopies();
        }
        check(rig.acknowledged.isEmpty() && rig.phoneAttached(), "repeated updates without a buffer change nothing");
        copies.bufferQueued = true;
        copies.runScheduled();
        copies.completeCopies();
        check(rig.acknowledged.size() == 1 && rig.acknowledged.get(0) == ticket,
            "the copy of Unity's actual buffer completes the acknowledgement");
        check(rig.handoff.commit(ticket) == null && rig.detaches == 1, "only then is the phone view removed");
        check(copies.inFlight.isEmpty() && copies.scheduled.isEmpty() && copies.probe.ticket() == ExternalHandoff.NONE,
            "the probe stops once it found the buffer");
        copies.probe.hint();
        check(copies.inFlight.isEmpty(), "a later texture update copies nothing");
    }

    /** The probe ignores stale copies, keeps waiting through copy failures and stops with its submission. */
    private static void frameProbeLifecycle() {
        Rig rig = new Rig();
        Copies copies = new Copies(rig);
        long first = rig.handoff.submit(external(), 0);
        copies.probe.await(first);
        copies.bufferQueued = true;
        rig.handoff.rollback();
        long second = rig.handoff.submit(external(), 100);
        copies.probe.await(second);
        check(copies.inFlight.size() == 1 && copies.inFlight.get(0) == first,
            "the first submission's copy is still in flight");
        copies.completeCopies();
        check(rig.acknowledged.isEmpty() && copies.inFlight.size() == 1 && copies.inFlight.get(0) == second,
            "a copy of the rolled-back submission proves nothing; the current one is copied on its own");
        copies.bufferQueued = false;
        copies.copiesFail = true;
        copies.completeCopies();
        check(copies.failures == 1 && copies.scheduled.size() == 1 && rig.phoneAttached(),
            "a failed copy keeps the phone view attached and copies again");
        copies.copiesFail = false;
        copies.probe.stop();
        copies.runScheduled();
        check(copies.inFlight.isEmpty() && copies.scheduled.isEmpty(), "a stopped probe copies nothing");
        copies.bufferQueued = true;
        rig.runFences();
        check(rig.acknowledged.isEmpty(), "without a copy the route confirmation alone acknowledges nothing");
        copies.probe.await(second);
        copies.completeCopies();
        check(rig.acknowledged.size() == 1 && rig.acknowledged.get(0) == second,
            "a new wait for the current submission finds its buffer");
    }
}
