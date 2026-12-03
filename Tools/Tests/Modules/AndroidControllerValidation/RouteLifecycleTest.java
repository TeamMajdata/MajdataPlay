package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;
import java.util.function.LongConsumer;

/**
 * Checks the live stop of an external route while its Activity keeps running: the owning player's {@link PlayerFence}
 * acknowledgement releases the external surface, refused detaches are retried, and the stopped session leaves the
 * shutdown list once drained. An engine shutdown still waits for {@code finishDestroy}. While a stopped session's detach
 * is refused, Unity still reads its render session, also after the feature was switched off or on again USB-only.
 */
public final class RouteLifecycleTest {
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
     * A substitute Unity player: {@code displayChanged} posts the surface change to the {@code Looper} of its
     * {@code UnityMain} thread, and {@code invokeOnMainThread} feeds a separate job queue.
     */
    private static final class EnginePlayer implements PlayerFence.Player {
        /** The {@code Looper} message queue of the main thread. */
        final ArrayDeque<Runnable> looper = new ArrayDeque<>();
        /** The {@code invokeOnMainThread} job queue. */
        final ArrayDeque<Runnable> mainJobs = new ArrayDeque<>();
        /** Whether {@code displayChanged} accepts a change. */
        boolean accepts = true;
        /** The number of detach requests. */
        int detaches;
        /** The number of phone rebinds, which retry a refused hand-off rollback. */
        int rebinds;
        /** True while a job runs on the main thread. */
        private boolean onMainThread;

        @Override
        public void scheduleOnPlayerMain(Runnable job) {
            mainJobs.add(job);
        }

        @Override
        public boolean postOnOwningMainLooper(Runnable job) {
            if (!onMainThread) {
                return false;
            }
            looper.add(job);
            return true;
        }

        /**
         * Requests the phone output, like {@code displayChanged(0, null)}.
         *
         * @return Whether the change was queued.
         */
        boolean detach() {
            detaches++;
            if (accepts) {
                looper.add(() -> {
                });
            }
            return accepts;
        }

        /**
         * Queues the phone holder again, like the rollback of a hand-off that was not committed.
         *
         * @return Whether the change was queued.
         */
        boolean rebind() {
            rebinds++;
            if (accepts) {
                looper.add(() -> {
                });
            }
            return accepts;
        }

        /** Runs frames and {@code Looper} messages until both queues are empty. */
        void run() {
            while (!mainJobs.isEmpty() || !looper.isEmpty()) {
                while (!mainJobs.isEmpty()) {
                    runOnMain(mainJobs.poll());
                }
                if (!looper.isEmpty()) {
                    runOnMain(looper.poll());
                }
            }
        }

        /**
         * Runs a job on the main thread.
         *
         * @param job The job.
         */
        private void runOnMain(Runnable job) {
            onMainThread = true;
            try {
                job.run();
            }
            finally {
                onMainThread = false;
            }
        }
    }

    /** One display controller of a session: its retirement, lifecycle, player and UI thread. */
    private static final class Route {
        /** The owning player. */
        final EnginePlayer player;
        /** The UI thread queue. */
        final ArrayDeque<Runnable> ui = new ArrayDeque<>();
        /** Whether the owning Activity still runs. */
        boolean alive = true;
        /** The render session Unity reads; only a queued detach ends it. */
        final RenderSession session = new RenderSession();
        /** The surfaces waiting for release. */
        final SurfaceRetirement retirement;
        /** The lifecycle under test. */
        final RouteLifecycle lifecycle;
        /** The number of released surfaces. */
        int released;
        /** The current uptime. */
        long now = 1000;
        /** Receives every epoch the player confirmed, like the delegate's {@code routeApplied}. */
        LongConsumer onRouteApplied = epoch -> {
        };
        /** Whether the player drops the fences of this route, like a lost acknowledgement. */
        boolean dropFences;

        /** Creates the route of one session with its own player. */
        Route() {
            this(new EnginePlayer());
        }

        /**
         * Creates the route of one session.
         *
         * @param player The owning player, shared by the sessions of one Activity.
         */
        Route(EnginePlayer player) {
            this.player = player;
            // The detach supplier of ExternalDisplayController: displaySurface(null), then the session follows it.
            retirement = new SurfaceRetirement(() -> {
                boolean queued = player.detach();
                session.detach(queued);
                return queued;
            }, player::rebind, this::confirm, error -> {
                throw new AssertionError(error);
            });
            lifecycle = new RouteLifecycle(retirement, epoch -> onRouteApplied.accept(epoch));
        }

        /**
         * Starts the owning player's confirmation of an epoch, as the controller does.
         *
         * @param epoch The published epoch.
         */
        private void confirm(long epoch) {
            if (dropFences) {
                return;
            }
            PlayerFence.confirm(player, ui::add, () -> alive, () -> {
                if (lifecycle.retiring()) {
                    lifecycle.acknowledge(epoch, now);
                }
            });
        }

        /** Binds an external surface, as the controller does after Unity accepted it. */
        void bind() {
            retirement.replacementRequested();
            retirement.routeChanged(now);
            session.bound();
        }

        /**
         * Commits a two-phase hand-off as {@code commitHandoff} does, after the owning player confirmed its route and
         * the first external frame.
         */
        void commitHandOff() {
            retirement.replacementRequested();
            lifecycle.handOffCommitted(now);
            session.bound();
        }

        /** Closes the external window as {@code closeMonitor} does: detach, then retire the referenced surface. */
        void close() {
            retirement.requestDetach(now);
            retirement.retire(() -> released++);
        }

        /** Lets the player and the UI thread run every queued job. */
        void pump() {
            player.run();
            while (!ui.isEmpty()) {
                ui.poll().run();
            }
        }
    }

    /**
     * Reads the render session Unity polls, as {@code AndroidControllerBridge.displaySession()} does.
     *
     * @param retiring The stopped sessions that still retire surfaces.
     * @param live The live session, or null while the feature is off.
     * @return The render session, or {@link RenderSession#NONE} while the phone owns the output.
     */
    private static long displaySession(RetiringSessions<Route> retiring, Route live) {
        long session = live == null ? RenderSession.NONE : live.session.current();
        return retiring.displaySession(session, route -> route.session.current());
    }

    /**
     * Reads the route epoch Unity polls, as {@code AndroidControllerBridge.displayEpoch()} does.
     *
     * @param retiring The stopped sessions that still retire surfaces.
     * @param live The live session, or null while the feature is off.
     * @return The route epoch.
     */
    private static long displayEpoch(RetiringSessions<Route> retiring, Route live) {
        long epoch = live == null ? SurfaceRetirement.NONE : live.retirement.epoch();
        return retiring.displayEpoch(epoch, route -> route.retirement.epoch());
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        Object activity = new Object();

        // A live opt-out with the HDMI route bound: the acknowledgement releases it while the Activity runs.
        RetiringSessions<String> shuttingDown = new RetiringSessions<>();
        Route hdmi = new Route();
        hdmi.bind();
        hdmi.pump();
        int[] drained = new int[1];
        shuttingDown.add("hdmi", activity);
        hdmi.lifecycle.stop(() -> true, () -> {
            drained[0]++;
            shuttingDown.remove("hdmi");
        });
        hdmi.close();
        check(!hdmi.lifecycle.settle(hdmi.now), "a retired surface keeps the session waiting");
        check(!hdmi.lifecycle.live() && hdmi.lifecycle.retiring(), "a stopped route opens nothing but keeps retiring");
        check(shuttingDown.contains("hdmi") && hdmi.released == 0, "the surface waits for the player's acknowledgement");
        hdmi.pump();
        check(hdmi.released == 1, "the player's acknowledgement releases the HDMI surface while the Activity runs");
        check(drained[0] == 1 && shuttingDown.size() == 0, "the drained session leaves the shutdown list");
        hdmi.lifecycle.settle(hdmi.now);
        check(drained[0] == 1, "a session reports drained once");
        check(hdmi.lifecycle.tick(hdmi.now + 10_000, true) == -1, "a drained route needs no tick");

        // A session that never held a surface leaves at once.
        Route empty = new Route();
        shuttingDown.add("empty", activity);
        empty.lifecycle.stop(() -> true, () -> shuttingDown.remove("empty"));
        check(empty.lifecycle.settle(empty.now), "an empty route drains when it stops");
        check(shuttingDown.size() == 0, "an empty session is not kept until the Activity is destroyed");

        // A refused detach is retried while stopped; its later acknowledgement drains the session.
        Route refused = new Route();
        refused.bind();
        refused.pump();
        refused.player.accepts = false;
        shuttingDown.add("refused", activity);
        refused.lifecycle.stop(() -> true, () -> shuttingDown.remove("refused"));
        refused.close();
        refused.lifecycle.settle(refused.now);
        check(refused.retirement.detachPending() && shuttingDown.contains("refused"), "a refused detach keeps waiting");
        refused.player.accepts = true;
        refused.now += SurfaceRetirement.DETACH_RETRY_MS;
        check(refused.lifecycle.tick(refused.now, true) >= 0, "the retry queues the detach and waits for its acknowledgement");
        check(refused.player.detaches == 2, "the stopped route retried the detach");
        refused.pump();
        check(refused.released == 1 && shuttingDown.size() == 0, "the retried detach's acknowledgement drains the session");

        // While a newer session of the Activity owns the route, the stopped one issues no detach but still acknowledges.
        Route blocked = new Route();
        blocked.bind();
        blocked.pump();
        blocked.player.accepts = false;
        boolean[] routeFree = {false};
        shuttingDown.add("blocked", activity);
        blocked.lifecycle.stop(() -> routeFree[0], () -> shuttingDown.remove("blocked"));
        blocked.close();
        blocked.player.accepts = true;
        blocked.now += SurfaceRetirement.DETACH_RETRY_MS;
        check(blocked.lifecycle.tick(blocked.now, true) == RouteLifecycle.BLOCKED_RECHECK_MS,
            "a blocked route only checks again later");
        check(blocked.player.detaches == 1, "a blocked route never detaches the newer session's output");
        routeFree[0] = true;
        blocked.lifecycle.tick(blocked.now, true);
        blocked.pump();
        check(blocked.released == 1 && shuttingDown.size() == 0, "once free, the route detaches and drains");

        // Review case B5: the feature is re-enabled on the same Activity in USB-only mode while the stopped session's
        // detach is refused more than 60 times. The new session claims no surface, so the old one keeps retrying and
        // drains once Unity accepts; a newer session that claims the route still blocks it.
        Route usbOnly = new Route();
        usbOnly.bind();
        usbOnly.pump();
        usbOnly.player.accepts = false;
        Object[] liveOwner = {null};
        boolean[] liveClaims = {false};
        shuttingDown.add("usbOnly", activity);
        usbOnly.lifecycle.stop(() -> RouteLifecycle.routeFree(activity, liveOwner[0], liveClaims[0]),
            () -> shuttingDown.remove("usbOnly"));
        usbOnly.close();
        liveOwner[0] = activity;
        check(!RouteLifecycle.routeFree(activity, activity, true) && RouteLifecycle.routeFree(activity, activity, false)
            && RouteLifecycle.routeFree(activity, new Object(), true), "only a same-Activity route claim blocks");
        for (int i = 0; i < 100; i++) {
            usbOnly.now += SurfaceRetirement.DETACH_RETRY_MAX_MS;
            check(usbOnly.lifecycle.tick(usbOnly.now, true) > 0, "a refused detach keeps the stopped route ticking");
        }
        check(usbOnly.player.detaches == 101 && usbOnly.retirement.detachPending() && shuttingDown.contains("usbOnly"),
            "a USB-only session of the same Activity never suppresses more than 60 retries");
        liveClaims[0] = true;
        int claimedDetaches = usbOnly.player.detaches;
        usbOnly.now += SurfaceRetirement.DETACH_RETRY_MAX_MS;
        check(usbOnly.lifecycle.tick(usbOnly.now, true) == RouteLifecycle.BLOCKED_RECHECK_MS
            && usbOnly.player.detaches == claimedDetaches, "a newer session that claims the route blocks the retry");
        liveClaims[0] = false;
        usbOnly.player.accepts = true;
        usbOnly.now += SurfaceRetirement.DETACH_RETRY_MAX_MS;
        usbOnly.lifecycle.tick(usbOnly.now, true);
        usbOnly.pump();
        check(usbOnly.released == 1 && !shuttingDown.contains("usbOnly"),
            "the accepted late retry drains the prior session's retired surface");

        // Review case M1: an external session is active, Unity refuses its detach, and the user switches the feature off
        // and then on again in USB-only mode. Until Unity queued the detach it may still render into the external
        // surface, so it must keep reading the stopped session; then the phone owns the output again.
        RetiringSessions<Route> retiring = new RetiringSessions<>();
        Route external = new Route();
        external.bind();
        external.pump();
        long externalSession = external.session.current();
        check(displaySession(retiring, external) == externalSession && externalSession != RenderSession.NONE,
            "the live external session owns the output");
        external.player.accepts = false;
        Route[] live = {null};
        retiring.add(external, activity);
        // A USB-only session of the same Activity claims no surface, so the stopped one keeps retrying.
        external.lifecycle.stop(() -> RouteLifecycle.routeFree(activity, live[0] == null ? null : activity, false),
            () -> retiring.remove(external));
        external.close();
        external.lifecycle.settle(external.now);
        long refusedEpoch = external.retirement.epoch();
        check(external.retirement.detachPending() && retiring.contains(external), "the opt-out's detach is refused");
        check(displaySession(retiring, null) == externalSession,
            "master opt-out: the refused detach keeps the session nonzero");
        check(displayEpoch(retiring, null) == refusedEpoch, "master opt-out: the stopped session's epoch stays visible");
        Route usbOnlyLive = new Route();
        live[0] = usbOnlyLive;
        check(usbOnlyLive.session.current() == RenderSession.NONE, "the USB-only session reports session 0 itself");
        check(displaySession(retiring, usbOnlyLive) == externalSession,
            "USB-only re-enable: the refused detach keeps the session nonzero");
        check(displayEpoch(retiring, usbOnlyLive) == refusedEpoch, "USB-only re-enable: the stopped epoch stays visible");
        for (int i = 0; i < 70; i++) {
            external.now += SurfaceRetirement.DETACH_RETRY_MAX_MS;
            external.lifecycle.tick(external.now, true);
            check(displaySession(retiring, usbOnlyLive) == externalSession, "every refused retry keeps it nonzero");
        }
        external.player.accepts = true;
        external.now += SurfaceRetirement.DETACH_RETRY_MAX_MS;
        external.lifecycle.tick(external.now, true);
        check(!external.retirement.detachPending()
            && displaySession(retiring, usbOnlyLive) == RenderSession.RETURNING
            && displaySession(retiring, null) == RenderSession.RETURNING,
            "the session reads RETURNING once Unity queued the detach, also beside a live session that reads 0");
        check(displayEpoch(retiring, usbOnlyLive) == external.retirement.epoch()
            && external.retirement.epoch() != refusedEpoch, "Unity notices the accepted detach through the epoch");
        check(external.session.phoneReady() && displaySession(retiring, usbOnlyLive) == RenderSession.NONE,
            "the confirmed phone surface hands the output to the phone");
        external.pump();
        check(external.released == 1 && retiring.size() == 0, "the acknowledgement drains the stopped session");
        check(displaySession(retiring, usbOnlyLive) == RenderSession.NONE
            && displaySession(retiring, null) == RenderSession.NONE, "the phone owns the output afterwards");
        Route newer = new Route();
        newer.bind();
        retiring.add(external, activity);
        external.session.bound();
        check(displaySession(retiring, newer) == newer.session.current(), "a live external session takes precedence");
        retiring.remove(external);

        // RETURNING is never collapsed into 0 by another session, and any positive session wins over it.
        Route returning = new Route();
        returning.session.bound();
        returning.session.detach(true);
        Route refusedStopped = new Route();
        long refusedSession = refusedStopped.session.bound();
        retiring.add(returning, activity);
        check(displaySession(retiring, usbOnlyLive) == RenderSession.RETURNING,
            "a returning stopped session beside a live 0 reads RETURNING");
        check(displaySession(retiring, returning) == RenderSession.RETURNING, "a returning live session reads RETURNING");
        retiring.add(refusedStopped, activity);
        check(displaySession(retiring, usbOnlyLive) == refusedSession,
            "a stopped session that may still render externally wins over RETURNING");
        check(displaySession(retiring, newer) == newer.session.current(), "a live external session wins over both");
        retiring.remove(refusedStopped);
        returning.session.phoneReady();
        check(displaySession(retiring, usbOnlyLive) == RenderSession.NONE, "the phone owns the output once confirmed");
        retiring.remove(returning);

        // Review case M1: a hand-off rollback is refused, the user switches the feature off and on again, and the
        // replacement session of the same Activity confirms a route on the shared player. The old session retries
        // nothing over the replacement's route, and the confirmed route releases its surface and drains it.
        EnginePlayer shared = new EnginePlayer();
        Route oldOwner = new Route(shared);
        shared.accepts = false;
        oldOwner.retirement.retireRefusedRollback(() -> oldOwner.released++);
        boolean[] replacementClaims = {false};
        int[] oldDrained = {0};
        retiring.add(oldOwner, activity);
        oldOwner.lifecycle.stop(() -> RouteLifecycle.routeFree(activity, activity, replacementClaims[0]), () -> {
            oldDrained[0]++;
            retiring.remove(oldOwner);
        });
        check(!oldOwner.lifecycle.settle(oldOwner.now) && oldOwner.lifecycle.nextDelay(oldOwner.now) >= 0,
            "a refused rollback keeps the stopped session waiting and ticking");
        Route replacement = new Route(shared);
        replacement.onRouteApplied = epoch -> oldOwner.lifecycle.routeConfirmedElsewhere(epoch, oldOwner.now);
        replacementClaims[0] = true;
        shared.accepts = true;
        oldOwner.now += SurfaceRetirement.DETACH_RETRY_MS;
        check(oldOwner.lifecycle.tick(oldOwner.now, true) == RouteLifecycle.BLOCKED_RECHECK_MS && shared.rebinds == 0,
            "the stopped session never rebinds the phone over the replacement's route");
        replacement.bind();
        check(oldOwner.released == 0 && retiring.contains(oldOwner),
            "the old surface stays until the shared player confirmed the replacement's route");
        replacement.pump();
        check(oldOwner.released == 1 && oldDrained[0] == 1 && !retiring.contains(oldOwner),
            "the confirmed replacement route releases the old surface and drains the old session");
        check(!oldOwner.retirement.detachPending() && oldOwner.retirement.pending() == 0
            && oldOwner.lifecycle.nextDelay(oldOwner.now) == -1 && shared.rebinds == 0 && shared.detaches == 0,
            "nothing waits or retries afterwards");
        check(replacement.lifecycle.routeConfirmedElsewhere(oldOwner.retirement.epoch() + 1, replacement.now) == 0,
            "a live session ignores routes of other sessions");

        // Review case M1 (final sign-off): the replacement commits a two-phase hand-off, whose route and first frame
        // the shared player confirmed before the commit, and the post-commit fence that would notify the stopped
        // session is lost. The replacement's own retirement waits for nothing, so no fence is ever started again; the
        // commit itself passes the confirmed route on, and the old session drains without another route switch.
        EnginePlayer handOffPlayer = new EnginePlayer();
        Route strandedOwner = new Route(handOffPlayer);
        handOffPlayer.accepts = false;
        strandedOwner.retirement.retireRefusedRollback(() -> strandedOwner.released++);
        boolean[] handOffClaims = {false};
        int[] strandedDrained = {0};
        retiring.add(strandedOwner, activity);
        strandedOwner.lifecycle.stop(() -> RouteLifecycle.routeFree(activity, activity, handOffClaims[0]), () -> {
            strandedDrained[0]++;
            retiring.remove(strandedOwner);
        });
        Route committing = new Route(handOffPlayer);
        committing.onRouteApplied = epoch -> strandedOwner.lifecycle.routeConfirmedElsewhere(epoch,
            strandedOwner.now);
        // The submission claims the route; the player accepted it and confirmed the route and the first frame.
        handOffClaims[0] = true;
        handOffPlayer.accepts = true;
        committing.dropFences = true;
        committing.commitHandOff();
        committing.pump();
        check(strandedOwner.released == 1 && strandedDrained[0] == 1 && !retiring.contains(strandedOwner),
            "the committed hand-off releases the stopped session's surface without its post-commit fence");
        for (int i = 0; i < 20; i++) {
            strandedOwner.now += SurfaceRetirement.ACK_TIMEOUT_MS;
            check(strandedOwner.lifecycle.tick(strandedOwner.now, true) == -1,
                "the drained stopped session polls nothing for 60 s");
        }
        check(strandedOwner.retirement.pending() == 0 && !strandedOwner.retirement.detachPending()
            && committing.retirement.pending() == 0 && committing.lifecycle.nextDelay(committing.now) == -1,
            "nothing waits on either session");
        check(handOffPlayer.detaches == 0 && handOffPlayer.rebinds == 0,
            "the old session drained without another route switch");

        // Without a replacement, the stopped session retries the refused rollback itself and drains.
        EnginePlayer alone = new EnginePlayer();
        Route lonely = new Route(alone);
        alone.accepts = false;
        lonely.retirement.retireRefusedRollback(() -> lonely.released++);
        int[] lonelyDrained = {0};
        lonely.lifecycle.stop(() -> true, () -> lonelyDrained[0]++);
        lonely.now += SurfaceRetirement.DETACH_RETRY_MS;
        check(lonely.lifecycle.tick(lonely.now, true) >= 0 && alone.rebinds == 1 && lonely.released == 0,
            "a refused rebind is retried while the session is stopped");
        alone.accepts = true;
        lonely.now += SurfaceRetirement.DETACH_RETRY_MS;
        lonely.lifecycle.tick(lonely.now, true);
        lonely.pump();
        check(alone.rebinds == 2 && alone.detaches == 0 && lonely.released == 1 && lonelyDrained[0] == 1,
            "the accepted rebind's acknowledgement releases the surface and drains the session");

        // The engine shutdown: acknowledgements are ignored and finishDestroy releases after super.onDestroy().
        Route destroyed = new Route();
        destroyed.bind();
        destroyed.pump();
        destroyed.lifecycle.destroy();
        destroyed.close();
        shuttingDown.add("destroyed", activity);
        destroyed.pump();
        check(destroyed.released == 0, "a destroyed route never releases on an acknowledgement");
        check(destroyed.lifecycle.nextDelay(destroyed.now) == -1, "a destroyed route schedules nothing");
        for (String session : shuttingDown.finish(activity)) {
            check(session.equals("destroyed"), "finishDestroy returns the Activity's session");
        }
        check(destroyed.lifecycle.finishDestroy() == 1 && destroyed.released == 1, "finishDestroy releases the surface");
        check(shuttingDown.size() == 0, "the destroyed session left the shutdown list");

        // A stopped route whose Activity is destroyed before the acknowledgement waits for the engine shutdown.
        Route interrupted = new Route();
        interrupted.bind();
        interrupted.pump();
        int[] interruptedDrained = new int[1];
        shuttingDown.add("interrupted", activity);
        interrupted.lifecycle.stop(() -> true, () -> interruptedDrained[0]++);
        interrupted.close();
        interrupted.alive = false;
        interrupted.pump();
        check(interrupted.released == 0 && interruptedDrained[0] == 0, "a finishing Activity never confirms");
        check(shuttingDown.finish(activity).size() == 1, "the waiting session belongs to its Activity");
        check(interrupted.lifecycle.finishDestroy() == 1 && interruptedDrained[0] == 0,
            "the engine shutdown releases it without reporting drained");
        check(shuttingDown.finish(new Object()).isEmpty(), "another Activity's shutdown releases nothing");
        System.out.println("RouteLifecycle: " + checks + " checks passed");
    }
}
