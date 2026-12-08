package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.List;

/** Checks the detach handshake that keeps retired external surfaces alive until Unity stops using them. */
public final class SurfaceRetirementTest {
    private static int checks;
    private static void check(boolean ok, String message) { checks++; if (!ok) throw new AssertionError(message + " (#" + checks + ")"); }

    /** A substitute for {@code displaySurface(null)} that counts calls and returns a scripted answer. */
    private static final class Player {
        boolean accepts = true;
        int detaches;
        boolean detach() { detaches++; return accepts; }
    }

    /**
     * A substitute Unity player with Unity's two queues on its {@code UnityMain} thread: the {@code Looper} message queue
     * that {@code displayChanged} posts {@code J0} to, and the separate {@code m_MainThreadJobs} queue that
     * {@code invokeOnMainThread} feeds. A frame drains the job queue without dequeuing any {@code Looper} message.
     */
    private static final class EnginePlayer implements PlayerFence.Player {
        final ArrayDeque<Runnable> looper = new ArrayDeque<>();
        final ArrayDeque<Runnable> mainJobs = new ArrayDeque<>();
        /** False for a main thread that runs no {@code Looper}. */
        boolean hasLooper = true;
        /** True while a job runs on this player's {@code UnityMain} thread. */
        private boolean onMainThread;
        /** Queues a job as {@code invokeOnMainThread} does when called from the UI thread. */
        @Override public void scheduleOnPlayerMain(Runnable job) { mainJobs.add(job); }
        /** Posts to the tail of this player's {@code Looper}, like {@code new Handler(Looper.myLooper()).post}. */
        @Override public boolean postOnOwningMainLooper(Runnable job) {
            if (!onMainThread || !hasLooper) return false;
            looper.add(job);
            return true;
        }
        /** Posts a surface change ({@code J0}) to this player's {@code Looper}, as {@code displayChanged} does. */
        void displayChanged(Runnable change) { looper.add(change); }
        /** Pumps one frame: drains {@code m_MainThreadJobs} on the main thread, like {@code executeMainThreadJobs}. */
        void frame() { while (!mainJobs.isEmpty()) runOnMain(mainJobs.poll()); }
        /** Dequeues and runs the head {@code Looper} message; returns false when the queue is empty. */
        boolean loopOnce() {
            if (looper.isEmpty()) return false;
            runOnMain(looper.poll());
            return true;
        }
        private void runOnMain(Runnable job) {
            onMainThread = true;
            try { job.run(); } finally { onMainThread = false; }
        }
    }

    /** A substitute Android UI thread: posted jobs run when it drains its queue. */
    private static final class UiThread {
        final ArrayDeque<Runnable> jobs = new ArrayDeque<>();
        void post(Runnable job) { jobs.add(job); }
        void drain() { while (!jobs.isEmpty()) jobs.poll().run(); }
    }

    /** One Activity: its player and its tracker, wired like {@code ExternalDisplayController} and {@code confirmDisplayRoute}. */
    private static final class ActivityStub {
        final EnginePlayer player = new EnginePlayer();
        final SurfaceRetirement retirement;
        /** False once the Activity is finishing or destroyed; its fence then never confirms. */
        boolean alive = true;
        int confirmed;

        ActivityStub(String name, UiThread ui, List<String> log, List<Throwable> errors) {
            retirement = new SurfaceRetirement(() -> {
                // displayChanged(0, null) posts the detach (J0) to this player's Looper and returns true.
                player.displayChanged(() -> log.add(name + " detach ran"));
                return true;
            }, () -> false, epoch -> PlayerFence.confirm(player, ui::post, () -> alive, () -> {
                confirmed++;
                log.add(name + " confirmed");
                acknowledge(epoch);
            }), errors::add);
        }

        private void acknowledge(long epoch) { retirement.acknowledge(epoch); }
    }

    public static void main(String[] args) {
        List<String> released = new ArrayList<>();
        List<Throwable> errors = new ArrayList<>();
        Player player = new Player();
        List<Long> confirmations = new ArrayList<>();
        SurfaceRetirement r = new SurfaceRetirement(player::detach, () -> false, confirmations::add, errors::add);
        long start = r.epoch();
        check(r.pending() == 0 && r.tick(0, true) == -1, "starts empty and idle");

        // Unplug: bind (epoch +1), detach (epoch +2), retire the old monitor.
        long bindEpoch = r.routeChanged(0);
        check(r.requestDetach(1000) && player.detaches == 1, "the detach is queued");
        long detachEpoch = r.epoch();
        check(detachEpoch == bindEpoch + 1 && bindEpoch > start, "epochs increase per accepted surface change");
        r.retire(() -> released.add("monitor"));
        check(r.acknowledge(bindEpoch) == 0 && released.isEmpty(), "an older acknowledgement keeps the surface");
        check(r.acknowledge(detachEpoch) == 1 && released.equals(List.of("monitor")), "the detach acknowledgement releases it");
        check(r.acknowledge(detachEpoch) == 0 && released.size() == 1, "a repeated acknowledgement releases nothing twice");

        // Running player without an acknowledgement: no blind release, and an accepted detach is never issued again.
        // Only the confirmation of the same epoch is started again, at most once per timeout.
        released.clear(); player.detaches = 0; confirmations.clear();
        r.requestDetach(10_000); long first = r.epoch();
        r.retire(() -> released.add("unacknowledged"));
        check(confirmations.equals(List.of(first)), "the accepted detach starts one confirmation of its epoch");
        check(r.tick(10_000 + SurfaceRetirement.ACK_TIMEOUT_MS - 1, true) == 1 && player.detaches == 1,
                "nothing happens before the acknowledgement timeout");
        r.tick(10_000 + SurfaceRetirement.ACK_TIMEOUT_MS, true);
        check(player.detaches == 1 && r.epoch() == first && r.reconfirmations() == 1
                && confirmations.equals(List.of(first, first)) && released.isEmpty() && r.pending() == 1,
                "after the timeout only the same epoch is confirmed again; displayChanged(0, null) is not called again");
        for (long t = 20_000; t < 120_000; t += 1000) r.tick(t, true);
        check(released.isEmpty() && r.pending() == 1 && player.detaches == 1,
                "a running player never loses an unacknowledged surface to a timer, and never gets a second detach");
        boolean sameEpoch = true;
        for (long confirmed : confirmations) sameEpoch &= confirmed == first;
        check(sameEpoch && r.reconfirmations() == confirmations.size() - 1
                && confirmations.size() <= 2 + (120_000 - 20_000) / SurfaceRetirement.ACK_TIMEOUT_MS + 1,
                "the repeated confirmations are coalesced: one per timeout, all for the same epoch");
        int beforePausedTicks = confirmations.size();
        r.tick(200_000, false);
        check(player.detaches == 1 && confirmations.size() == beforePausedTicks && released.isEmpty(),
                "nothing is started again while the phone does not own the output");
        check(r.acknowledge(r.epoch()) == 1 && released.equals(List.of("unacknowledged")), "a late acknowledgement releases it");
        check(r.acknowledge(first) == 0 && released.size() == 1, "a second fence of the same epoch releases nothing twice");
        check(r.tick(300_000, true) == -1, "idle again");

        // displaySurface(null) == false: no epoch, no release; a bounded retry until Unity accepts the detach.
        released.clear(); player.detaches = 0; player.accepts = false;
        long refusedFrom = r.epoch();
        check(!r.requestDetach(400_000) && r.detachPending() && r.epoch() == refusedFrom, "a refused detach publishes no epoch");
        r.retire(() -> released.add("refused"));
        check(r.acknowledge(Long.MAX_VALUE - 1) == 0 && released.isEmpty(), "no acknowledgement can release an unqueued detach");
        check(r.tick(400_500, true) == SurfaceRetirement.DETACH_RETRY_MS && player.detaches == 2, "the detach is retried");
        r.tick(400_600, false);
        check(released.isEmpty(), "pausing does not release a surface Unity still holds");
        player.accepts = true;
        r.tick(401_000, true);
        long accepted = r.epoch();
        check(!r.detachPending() && accepted > refusedFrom && released.isEmpty(), "the accepted retry publishes the detach epoch");
        check(r.acknowledge(accepted) == 1 && released.equals(List.of("refused")), "only its acknowledgement releases the surface");

        // Review case B5: the refusal retry backs off but never stops while the surface waits.
        released.clear(); player.detaches = 0; player.accepts = false;
        r.requestDetach(500_000); r.retire(() -> released.add("never detached"));
        long t = 500_000;
        while (r.tick(t, true) == SurfaceRetirement.DETACH_RETRY_MS) t += SurfaceRetirement.DETACH_RETRY_MS;
        check(player.detaches == SurfaceRetirement.DETACH_FAST_ATTEMPTS && released.isEmpty(),
                "the fast retries end after the bound");
        check(r.nextDelay(t) == SurfaceRetirement.DETACH_RETRY_MAX_MS, "later retries back off to the cap");
        for (int i = 0; i < 100; i++) { t += SurfaceRetirement.DETACH_RETRY_MAX_MS; r.tick(t, true); }
        check(player.detaches == SurfaceRetirement.DETACH_FAST_ATTEMPTS + 100 && r.detachPending() && released.isEmpty()
                && r.nextDelay(t) == SurfaceRetirement.DETACH_RETRY_MAX_MS, "more than 60 refusals keep retrying");
        // Unity accepts a late retry; the owning player's acknowledgement then drains the surface.
        long lateFrom = r.epoch();
        player.accepts = true;
        t += SurfaceRetirement.DETACH_RETRY_MAX_MS;
        check(r.tick(t, true) == SurfaceRetirement.ACK_TIMEOUT_MS && !r.detachPending() && r.epoch() > lateFrom,
                "an accepted late retry publishes the detach epoch");
        check(r.acknowledge(r.epoch()) == 1 && released.equals(List.of("never detached")) && r.tick(t + 1, true) == -1,
                "its acknowledgement releases the surface after more than 60 refusals");
        // A replacement surface accepted by Unity supersedes a refused detach; its acknowledgement releases.
        released.clear(); player.accepts = false;
        r.requestDetach(t + 2); r.retire(() -> released.add("never detached"));
        r.replacementRequested();
        long replacement = r.routeChanged(t + 61_000);
        check(!r.detachPending() && r.pending() == 1, "binding the replacement does not release by itself");
        check(r.acknowledge(replacement) == 1 && released.equals(List.of("never detached")), "the replacement acknowledgement releases");

        // Direct -> texture fallback inside one monitor: the layer waits while the replacement binds.
        released.clear(); player.accepts = true;
        r.requestDetach(600_000); r.retire(() -> released.add("direct layer"));
        long replacementBind = r.routeChanged(600_001);
        check(r.acknowledge(replacementBind) == 1 && released.equals(List.of("direct layer")),
                "acknowledging a later replacement bind also confirms the earlier detach");

        // Review case B3: an accepted detach followed by a pause, without an engine acknowledgement. Unity may defer
        // its pause or return after a timeout, so neither the pause nor any time spent paused releases the surface.
        released.clear();
        r.requestDetach(700_000); r.retire(() -> released.add("queued"));
        player.accepts = false; r.requestDetach(700_001); r.retire(() -> released.add("unqueued"));
        for (long paused = 700_002; paused < 800_000; paused += 500) r.tick(paused, false);
        check(released.isEmpty() && r.pending() == 2, "accepted detach + pause without an acknowledgement: releases == 0");

        // Engine shutdown (after super.onDestroy) drains everything, including unqueued surfaces.
        check(r.releaseAll() == 2 && released.equals(List.of("queued", "unqueued")) && r.pending() == 0 && !r.detachPending(),
                "post-shutdown drain releases all");

        // Review sequence: two due entries, the first throws; the second still runs once and nothing escapes.
        released.clear(); errors.clear(); player.accepts = true;
        r.requestDetach(800_000);
        r.retire(() -> { throw new RuntimeException("first release failed"); });
        r.retire(() -> released.add("second"));
        int count = -1;
        try { count = r.acknowledge(r.epoch()); }
        catch (Throwable escaped) { check(false, "a release exception escaped: " + escaped); }
        check(count == 2 && released.equals(List.of("second")) && r.pending() == 0, "the second callback runs once");
        check(errors.size() == 1 && "first release failed".equals(errors.get(0).getMessage()), "the failure is reported");
        r.retire(() -> released.add("after"));
        check(r.releaseAll() == 1 && released.equals(List.of("second", "after")), "the tracker keeps working");

        // A throwing detach is reported and treated as refused.
        errors.clear();
        SurfaceRetirement broken = new SurfaceRetirement(() -> { throw new IllegalStateException("player gone"); }, () -> false, epoch -> {}, errors::add);
        check(!broken.requestDetach(0) && broken.detachPending() && errors.size() == 1, "a throwing detach counts as refused");

        // A release callback may retire again without corrupting the pending list.
        released.clear();
        SurfaceRetirement nested = new SurfaceRetirement(() -> true, () -> false, epoch -> {}, errors::add);
        nested.requestDetach(0);
        nested.retire(() -> { released.add("outer"); nested.retire(() -> released.add("inner")); });
        check(nested.acknowledge(nested.epoch()) == 1 && nested.pending() == 1, "re-entrant retire is kept");
        nested.requestDetach(1);
        check(nested.acknowledge(nested.epoch()) == 1 && released.equals(List.of("outer", "inner")), "and released later");

        // A recreated Activity gets a new tracker that inherits no epoch and never reuses one.
        SurfaceRetirement recreated = new SurfaceRetirement(() -> true, () -> false, epoch -> {}, errors::add);
        check(recreated.epoch() == SurfaceRetirement.NONE, "a new tracker starts without an epoch");
        check(recreated.routeChanged(0) > nested.epoch(), "epochs are process-wide");

        // Review case B3: a replacement controller with no route change is asked to acknowledge epochs while the
        // replaced Activity's controller still holds a retired surface its own player may render into.
        released.clear(); errors.clear();
        SurfaceRetirement old = new SurfaceRetirement(() -> true, () -> false, epoch -> {}, errors::add);
        old.routeChanged(0);
        check(old.requestDetach(1), "the old player queued the detach");
        long oldEpoch = old.epoch();
        old.retire(() -> released.add("old monitor"));
        SurfaceRetirement successor = new SurfaceRetirement(() -> true, () -> false, epoch -> {}, errors::add);
        // The successor's own epoch, the old controller's epoch, or any later epoch confirms nothing on the
        // successor, and the old tracker is never handed them.
        check(successor.epoch() == SurfaceRetirement.NONE && successor.epoch() != oldEpoch,
                "the successor does not inherit the old controller's epoch");
        check(successor.acknowledge(successor.epoch()) == 0 && successor.acknowledge(oldEpoch) == 0
                && successor.acknowledge(Long.MAX_VALUE - 1) == 0, "the successor confirms nothing it did not publish");
        check(released.isEmpty() && old.pending() == 1, "old controller releases == 0 after the successor's acknowledgement");
        // An epoch published by another tracker never confirms the old tracker either, even when it is newer.
        long newer = successor.routeChanged(2);
        check(newer > oldEpoch && old.acknowledge(newer) == 0 && released.isEmpty(), "a foreign newer epoch releases nothing");
        for (long t2 = 3; t2 < 60_000; t2 += 500) old.tick(t2, false);
        check(released.isEmpty(), "no timer releases the old surface either");
        // Only the old Activity's own finishDestroy, after its super.onDestroy(), releases it.
        check(old.releaseAll() == 1 && released.equals(List.of("old monitor")) && old.pending() == 0,
                "the old controller's finishDestroy releases it once (releases == 1)");
        check(successor.acknowledge(newer) == 0 && successor.pending() == 0, "the successor acknowledges its own epoch");

        playerBoundFence(errors);
        delayedFenceKeepsPhoneRendering(errors);
        refusedRollbackRetriesRebind(errors);
        refusedRollbackReleasedByLaterRoute(errors);
        System.out.println("SurfaceRetirement: " + checks + " checks passed");
    }

    /**
     * Unity 6000.3.17f1's phone return, modelled after its decompiled {@code displayChanged}, {@code J0}, {@code K0} and
     * {@code U.surfaceCreated}: {@code J0} runs on the {@code UnityMain} {@code Looper} and posts {@code K0} to the UI
     * thread; {@code K0} re-adds the phone view only when it has no parent, whose new surface then hands itself to the
     * player, and always queues {@code nativeRecreateGfxState(0, null)}. A second detach therefore finds the view
     * attached, gets no new surface callback, and leaves the player without a render target.
     */
    private static final class UnityPhone {
        final EnginePlayer player = new EnginePlayer();
        final UiThread ui;
        /** Whether the phone {@code SurfaceView} has a parent. */
        boolean phoneAttached;
        /** The surface the player renders into: "hdmi", "phone" or null. */
        String renderTarget = "hdmi";
        int detaches;
        int surfaceCallbacks;

        UnityPhone(UiThread ui) { this.ui = ui; }

        /** {@code displayChanged(0, null)}: queues {@code J0} and returns true. */
        boolean detach() {
            detaches++;
            player.displayChanged(() -> ui.post(this::k0));
            return true;
        }

        /** {@code K0.run} on the UI thread. */
        private void k0() {
            if (!phoneAttached) {
                phoneAttached = true;
                // The re-added view creates its surface on a later traversal; U.surfaceCreated then hands it over.
                ui.post(() -> {
                    surfaceCallbacks++;
                    player.displayChanged(() -> renderTarget = "phone");
                });
            }
            player.displayChanged(() -> renderTarget = null);
        }

        /** Runs the {@code Looper} and the UI thread until both are idle, without pumping any frame. */
        void settleWithoutFrames() {
            while (player.loopOnce() || !ui.jobs.isEmpty()) ui.drain();
        }
    }

    /**
     * Review case M1: a hand-off rollback that the player refused keeps its surface and retries the phone rebind,
     * never a detach, until the player queues it; only the acknowledgement of that change releases the surface. An
     * earlier epoch never releases it, a replacement surface supersedes the retry, and the engine shutdown still
     * releases a waiting one.
     */
    private static void refusedRollbackRetriesRebind(List<Throwable> errors) {
        List<String> released = new ArrayList<>();
        List<Long> fences = new ArrayList<>();
        List<Throwable> failures = new ArrayList<>();
        int[] detaches = {0};
        int[] rebinds = {0};
        boolean[] accepts = {false};
        SurfaceRetirement retirement = new SurfaceRetirement(() -> { detaches[0]++; return true; },
                () -> { rebinds[0]++; return accepts[0]; }, fences::add, failures::add);
        long earlier = retirement.routeChanged(0);
        retirement.retireRefusedRollback(() -> released.add("rolled back"));
        check(retirement.acknowledge(earlier) == 0 && released.isEmpty(), "an earlier epoch never releases a refused rollback");
        check(retirement.detachPending() && retirement.nextDelay(0) == SurfaceRetirement.DETACH_RETRY_MS,
                "the refused rollback is retried, so its route keeps ticking");
        for (long t = 500; t <= 10_000; t += 500) retirement.tick(t, true);
        check(rebinds[0] == 20 && detaches[0] == 0 && released.isEmpty() && retirement.reconfirmations() == 0,
                "every retry rebinds the phone, never detaches, and releases nothing while refused");
        accepts[0] = true;
        int confirmations = fences.size();
        retirement.tick(10_500, true);
        check(!retirement.detachPending() && fences.size() == confirmations + 1 && released.isEmpty(),
                "the accepted rebind publishes an epoch and waits for its confirmation");
        check(retirement.acknowledge(fences.get(fences.size() - 1)) == 1 && released.equals(List.of("rolled back")),
                "its acknowledgement releases the surface once");
        check(retirement.nextDelay(11_000) == -1, "nothing waits afterwards");

        accepts[0] = false;
        retirement.retireRefusedRollback(() -> released.add("replaced"));
        retirement.replacementRequested();
        check(!retirement.detachPending() && retirement.nextDelay(12_000) == -1,
                "a replacement surface cancels the retry");
        long next = retirement.routeChanged(12_000);
        check(retirement.acknowledge(next) == 1 && released.get(released.size() - 1).equals("replaced"),
                "the next accepted route change releases it once acknowledged");
        retirement.retireRefusedRollback(() -> released.add("shutdown"));
        check(retirement.releaseAll() == 1 && released.get(released.size() - 1).equals("shutdown")
                && !retirement.detachPending(), "the engine shutdown releases a waiting one and ends the retry");
        check(failures.isEmpty(), "no callback failed");
        errors.addAll(failures);
    }

    /**
     * Review case M1: another tracker of the same player, such as the session of a re-enable, confirms a route. Only an
     * epoch published after the refusal releases the surface and ends the retry; an earlier epoch, the tracker's own
     * epoch and {@link SurfaceRetirement#NONE} release nothing, and a surface retired afterwards keeps waiting.
     */
    private static void refusedRollbackReleasedByLaterRoute(List<Throwable> errors) {
        List<String> released = new ArrayList<>();
        List<Throwable> failures = new ArrayList<>();
        SurfaceRetirement other = new SurfaceRetirement(() -> true, () -> true, epoch -> {}, failures::add);
        SurfaceRetirement old = new SurfaceRetirement(() -> false, () -> false, epoch -> {}, failures::add);
        long own = old.routeChanged(0);
        long before = other.routeChanged(0);
        old.retireRefusedRollback(() -> released.add("refused"));
        check(old.routeConfirmedElsewhere(before) == 0 && old.routeConfirmedElsewhere(own) == 0
                && old.routeConfirmedElsewhere(SurfaceRetirement.NONE) == 0 && released.isEmpty() && old.detachPending(),
                "an epoch published before the refusal, its own epoch or none releases nothing");
        long later = other.routeChanged(1);
        check(old.routeConfirmedElsewhere(later) == 1 && released.equals(List.of("refused")),
                "a later route of the shared player releases the surface");
        check(!old.detachPending() && old.pending() == 0 && old.nextDelay(1) == -1, "and ends the retry");
        old.retireRefusedRollback(() -> released.add("after"));
        check(old.routeConfirmedElsewhere(later) == 0 && old.detachPending() && old.pending() == 1,
                "a surface retired after that route keeps waiting");
        check(old.releaseAll() == 1, "the engine shutdown releases it");
        check(failures.isEmpty(), "no callback failed");
        errors.addAll(failures);
    }

    /**
     * Regression for the "Show game on phone" freeze: the phone holder reattaches before a delayed fence. The player
     * runs its {@code Looper} (the detach, {@code K0} and the new phone surface) but pumps no frame for longer than
     * {@link SurfaceRetirement#ACK_TIMEOUT_MS}, so the fence job waits in {@code m_MainThreadJobs}. The timeout must
     * not issue {@code displayChanged(0, null)} again: exactly one detach, the phone keeps rendering, and the HDMI
     * surface is released exactly once when the delayed fence finally confirms.
     */
    private static void delayedFenceKeepsPhoneRendering(List<Throwable> errors) {
        UiThread ui = new UiThread();
        UnityPhone unity = new UnityPhone(ui);
        int[] hdmiReleases = {0};
        SurfaceRetirement[] holder = new SurfaceRetirement[1];
        SurfaceRetirement retirement = new SurfaceRetirement(unity::detach, () -> false,
                epoch -> PlayerFence.confirm(unity.player, ui::post, () -> true, () -> holder[0].acknowledge(epoch)),
                errors::add);
        holder[0] = retirement;

        check(retirement.requestDetach(0) && unity.detaches == 1, "Show game on phone: the detach is accepted");
        retirement.retire(() -> hdmiReleases[0]++);
        unity.settleWithoutFrames();
        check(unity.phoneAttached && unity.surfaceCallbacks == 1 && "phone".equals(unity.renderTarget),
                "the phone view reattached and its new surface became the render target");
        check(hdmiReleases[0] == 0 && unity.player.mainJobs.size() == 1, "the fence is still delayed in the job queue");

        // The fence stays unanswered past the timeout while the player runs.
        for (long now = 100; now <= 4 * SurfaceRetirement.ACK_TIMEOUT_MS; now += 100) {
            retirement.tick(now, true);
            unity.settleWithoutFrames();
        }
        check(unity.detaches == 1, "exactly one displayChanged(0, null) call");
        check("phone".equals(unity.renderTarget) && unity.surfaceCallbacks == 1,
                "the phone keeps rendering: no second detach recreated the graphics state without a surface");
        check(hdmiReleases[0] == 0 && retirement.pending() == 1 && retirement.reconfirmations() >= 1,
                "the HDMI surface stays alive while only its confirmation is started again");

        // The player pumps frames again: every fence confirms, and the HDMI surface is released once.
        for (int frame = 0; frame < 5; frame++) {
            unity.player.frame();
            unity.settleWithoutFrames();
        }
        check(hdmiReleases[0] == 1 && retirement.pending() == 0 && unity.detaches == 1
                && "phone".equals(unity.renderTarget), "exactly one HDMI release, one detach, and the phone still renders");
        check(retirement.tick(5 * SurfaceRetirement.ACK_TIMEOUT_MS, true) == -1, "nothing waits afterwards");

        // The defect this guards against: a second detach on the reattached view leaves no render target.
        UnityPhone reissued = new UnityPhone(new UiThread());
        reissued.detach();
        reissued.settleWithoutFrames();
        reissued.detach();
        reissued.settleWithoutFrames();
        check(reissued.renderTarget == null && reissued.surfaceCallbacks == 1,
                "the model reproduces the freeze of a second displayChanged(0, null)");
    }

    /**
     * Review case B3, rounds 4 and 5: the detach acknowledgement is bound to the player that queued the detach and is
     * ordered behind that detach ({@code J0}) on the player's {@code UnityMain} {@code Looper}. A still-running old player
     * can never confirm the replacement's epoch, and frames that drain {@code m_MainThreadJobs} while {@code J0} is still
     * queued on the {@code Looper} confirm nothing.
     */
    private static void playerBoundFence(List<Throwable> errors) {
        UiThread ui = new UiThread();
        List<String> log = new ArrayList<>();
        List<String> released = new ArrayList<>();
        ActivityStub old = new ActivityStub("old", ui, log, errors);
        ActivityStub replacement = new ActivityStub("replacement", ui, log, errors);

        // An accepted bind is confirmed by the binding Activity's own player only, after its Looper ran the bind.
        replacement.player.displayChanged(() -> log.add("replacement bind ran"));
        replacement.retirement.routeChanged(0);
        check(replacement.player.mainJobs.size() == 1 && old.player.mainJobs.isEmpty(), "a bind queues its fence on its own player");
        replacement.player.frame(); ui.drain();
        check(replacement.confirmed == 0 && replacement.player.looper.size() == 2, "the marker waits behind the bind");
        while (replacement.player.loopOnce()) ui.drain();
        check(replacement.confirmed == 1 && old.confirmed == 0
                        && log.equals(List.of("replacement bind ran", "replacement confirmed")),
                "the bind is confirmed by the replacement's player after its Looper ran it");

        // Unplug: the accepted detach posts J0 to the owning player's Looper and queues the fence job on that player only.
        log.clear();
        check(replacement.retirement.requestDetach(1), "the replacement's detach is queued");
        replacement.retirement.retire(() -> released.add("replacement monitor"));
        check(replacement.player.looper.size() == 1 && replacement.player.mainJobs.size() == 1
                        && old.player.looper.isEmpty() && old.player.mainJobs.isEmpty(),
                "accepted detach: J0 and the fence job are queued on the owning player only");

        // The old player keeps running arbitrary frames: it holds no job of the replacement and confirms nothing.
        for (int frame = 0; frame < 300; frame++) { old.player.frame(); while (old.player.loopOnce()) ui.drain(); ui.drain(); }
        check(released.isEmpty() && replacement.retirement.pending() == 1 && replacement.confirmed == 1,
                "a foreign player running 300 frames confirms nothing (releases == 0)");

        // The replacement's player has pumped no frame since: J0 is still queued, so nothing may be released.
        for (long t = 2; t < 2 + SurfaceRetirement.ACK_TIMEOUT_MS; t += 100) replacement.retirement.tick(t, false);
        ui.drain();
        check(released.isEmpty() && log.isEmpty(), "with J0 still queued on the owning player, releases == 0");

        // Round 5: ten frame dispatches drain m_MainThreadJobs, with UI turns in between, before the Looper dequeues J0.
        // The fence job only appends its marker to the Looper tail, behind J0.
        for (int frame = 0; frame < 10; frame++) { replacement.player.frame(); ui.drain(); }
        check(released.isEmpty() && log.isEmpty() && replacement.player.mainJobs.isEmpty()
                        && replacement.player.looper.size() == 2,
                "frames that drain m_MainThreadJobs before J0 runs confirm nothing (releases == 0)");
        for (int frame = 0; frame < 300; frame++) { old.player.frame(); ui.drain(); }
        check(released.isEmpty(), "300 more old-player frames confirm nothing (releases == 0)");

        // The Looper runs J0 (the native detach); the marker behind it has not run yet.
        check(replacement.player.loopOnce(), "the Looper dequeues J0");
        ui.drain();
        check(log.equals(List.of("replacement detach ran")) && released.isEmpty(), "J0 ran; the marker is still queued");
        // The Looper dequeues the marker, which returns to the UI thread.
        check(replacement.player.loopOnce() && released.isEmpty(), "the marker only posts to the UI thread");
        ui.drain();
        check(released.equals(List.of("replacement monitor")) && replacement.retirement.pending() == 0
                        && log.equals(List.of("replacement detach ran", "replacement confirmed")),
                "after the Looper ran J0 and then the marker, releases == 1");

        // The old Activity queued its detach and then began finishing before its marker ran. Its Looper still runs the
        // detach and the marker, but the fence confirms nothing; only its finishDestroy() releases the surface.
        released.clear();
        check(old.retirement.requestDetach(10), "the old player queued its detach");
        old.retirement.retire(() -> released.add("old monitor"));
        old.player.frame(); ui.drain();
        old.alive = false;
        while (old.player.loopOnce()) ui.drain();
        for (int frame = 0; frame < 10; frame++) { old.player.frame(); ui.drain(); }
        check(released.isEmpty() && old.confirmed == 0, "a finishing Activity's fence never confirms (releases == 0)");
        check(old.retirement.releaseAll() == 1 && released.equals(List.of("old monitor")),
                "finishDestroy() releases the old surface once (releases == 1)");

        // A replacement destroyed after its marker posted to the UI thread, before the UI thread ran it.
        released.clear();
        check(replacement.retirement.requestDetach(20), "another detach is queued");
        replacement.retirement.retire(() -> released.add("during destroy"));
        replacement.player.frame();
        // J0 runs, then the marker posts the confirmation to the UI thread.
        while (replacement.player.loopOnce()) {
            continue;
        }
        check(ui.jobs.size() == 1 && released.isEmpty(), "the confirmation waits on the UI thread");
        replacement.alive = false;
        ui.drain();
        check(released.isEmpty() && replacement.retirement.pending() == 1,
                "a destroyed Activity's fence never confirms (releases == 0)");
        check(replacement.retirement.releaseAll() == 1 && released.equals(List.of("during destroy")),
                "finishDestroy() releases it instead (releases == 1)");

        // A fence job that finds no UnityMain Looper cannot order a marker behind J0 and confirms nothing.
        released.clear();
        ActivityStub noLooper = new ActivityStub("no looper", ui, log, errors);
        noLooper.player.hasLooper = false;
        check(noLooper.retirement.requestDetach(30), "a detach is queued");
        noLooper.retirement.retire(() -> released.add("no looper"));
        for (int frame = 0; frame < 10; frame++) {
            noLooper.player.frame();
            while (noLooper.player.loopOnce()) ui.drain();
            ui.drain();
        }
        check(released.isEmpty() && noLooper.confirmed == 0, "without a UnityMain Looper, releases == 0");
        check(noLooper.retirement.releaseAll() == 1 && released.equals(List.of("no looper")), "finishDestroy() releases it");

        // A fence started by a finishing Activity queues nothing at all.
        ActivityStub finishing = new ActivityStub("finishing", ui, log, errors);
        finishing.alive = false;
        check(finishing.retirement.requestDetach(40) && finishing.player.mainJobs.isEmpty(),
                "a finishing Activity starts no fence");

        // A confirmation that fails to start is reported; the surface stays until a later confirmation or shutdown.
        errors.clear(); released.clear();
        SurfaceRetirement failing = new SurfaceRetirement(() -> true, () -> false,
                epoch -> { throw new IllegalStateException("no player"); }, errors::add);
        check(failing.requestDetach(0) && errors.size() == 1, "a failing confirmation start is reported, not thrown");
        failing.retire(() -> released.add("unconfirmed"));
        check(released.isEmpty() && failing.releaseAll() == 1, "and releases nothing by itself");
    }
}
