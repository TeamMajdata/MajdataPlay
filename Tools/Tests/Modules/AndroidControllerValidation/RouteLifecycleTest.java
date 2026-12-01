package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayDeque;

/**
 * Checks the live stop of an external route while its Activity keeps running: the owning player's {@link PlayerFence}
 * acknowledgement releases the external surface, refused detaches are retried, and the stopped session leaves the
 * shutdown list once drained. An engine shutdown still waits for {@code finishDestroy}.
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
        final EnginePlayer player = new EnginePlayer();
        /** The UI thread queue. */
        final ArrayDeque<Runnable> ui = new ArrayDeque<>();
        /** Whether the owning Activity still runs. */
        boolean alive = true;
        /** The surfaces waiting for release. */
        final SurfaceRetirement retirement;
        /** The lifecycle under test. */
        final RouteLifecycle lifecycle;
        /** The number of released surfaces. */
        int released;
        /** The current uptime. */
        long now = 1000;

        /** Creates the route of one session. */
        Route() {
            retirement = new SurfaceRetirement(player::detach, this::confirm, error -> {
                throw new AssertionError(error);
            });
            lifecycle = new RouteLifecycle(retirement);
        }

        /**
         * Starts the owning player's confirmation of an epoch, as the controller does.
         *
         * @param epoch The published epoch.
         */
        private void confirm(long epoch) {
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
