package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.function.BooleanSupplier;

/**
 * Checks the generic output worker that replaced the Maimoller, ceiling and LED output classes: latest-frame
 * coalescing, the failure backoff with a newer frame, prearmed terminal blackout after a lit write, prompt blackout of
 * a pending frame during a backoff, no redundant blackout on a never-lit idle handle, pause and resume, and acknowledged
 * commands with terminal steps confirmed by their exact replies.
 */
public final class UsbOutputWorkerTest {
    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    private static void await(BooleanSupplier condition, String message) throws InterruptedException {
        long end = System.currentTimeMillis() + 3000;
        while (!condition.getAsBoolean() && System.currentTimeMillis() < end) {
            Thread.sleep(2);
        }
        check(condition.getAsBoolean(), message);
    }

    /** A device writer that records writes and can fail or block. */
    private static final class Device implements UsbOutputWorker.Writer {
        final List<byte[]> writes = Collections.synchronizedList(new ArrayList<>());
        volatile int attempts;
        volatile int rearms;
        volatile boolean fail;
        volatile CountDownLatch gate;
        volatile UsbChannelIo replies;
        volatile byte[] reply;

        @Override
        public byte[] write(byte[] payload) throws IOException {
            attempts++;
            CountDownLatch blocked = gate;
            if (blocked != null) {
                try {
                    blocked.await(2, TimeUnit.SECONDS);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }
            if (fail) {
                throw new IOException("write failed");
            }
            writes.add(payload.clone());
            UsbChannelIo channel = replies;
            byte[] answer = reply;
            if (channel != null && answer != null) {
                channel.data(1, 0, answer, 0, answer.length);
            }
            return null;
        }

        @Override
        public boolean rearm() {
            rearms++;
            return true;
        }

        byte[] last() {
            synchronized (writes) {
                return writes.isEmpty() ? null : writes.get(writes.size() - 1);
            }
        }
    }

    /** A listener that records completions and terminal outcomes. */
    private static final class Results implements UsbOutputWorker.Listener {
        final List<long[]> completions = Collections.synchronizedList(new ArrayList<>());
        volatile int terminals;
        volatile boolean confirmed;

        @Override
        public void completed(long operation, int status, byte[] returned) {
            completions.add(new long[]{operation, status});
        }

        @Override
        public void terminal(boolean confirmedSteps, String detail) {
            confirmed = confirmedSteps;
            terminals++;
        }

        boolean has(long operation, int status) {
            synchronized (completions) {
                for (long[] completion : completions) {
                    if (completion[0] == operation && completion[1] == status) {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    private static byte[] frame(int marker) {
        byte[] report = new byte[26];
        report[0] = 1;
        report[1] = (byte) marker;
        return report;
    }

    private static List<UsbOpenPlan.Step> blackout() {
        return Collections.singletonList(new UsbOpenPlan.Step(frame(0), null, 1000));
    }

    private static UsbOutputWorker latest(Device device, Results results, long first, long max) {
        return new UsbOutputWorker("test", UsbOutputWorker.LATEST_FRAME, device, results, null, first, max, blackout(),
                blackout());
    }

    public static void main(String[] args) throws Exception {
        latestFrame();
        terminalBlackout();
        pauseAndResume();
        acknowledged();
        System.out.println("PASS: " + checks + " USB output worker checks");
    }

    private static void latestFrame() throws Exception {
        // A healthy write is delivered once and reported.
        Device device = new Device();
        Results results = new Results();
        UsbOutputWorker worker = latest(device, results, 250, 4000);
        check(worker.submit(1, frame(10)), "a frame is accepted");
        await(() -> Arrays.equals(device.last(), frame(10)), "the frame is written");
        await(() -> results.has(1, UsbBatch.STATUS_OK), "its write is reported");

        // While a write is in flight, newer frames replace each other: only the newest follows.
        device.gate = new CountDownLatch(1);
        worker.submit(2, frame(20));
        await(() -> device.attempts == 2, "the blocked write is in flight");
        check(worker.submit(3, frame(21)) && worker.submit(4, frame(22)), "newer frames are accepted meanwhile");
        CountDownLatch gate = device.gate;
        device.gate = null;
        gate.countDown();
        await(() -> Arrays.equals(device.last(), frame(22)), "the newest frame follows the write in flight");
        check(device.attempts == 3, "the replaced frame is never written");
        check(results.has(3, UsbBatch.STATUS_SUPERSEDED), "the replaced frame is reported superseded");

        // A failure reports, keeps the newest frame and retries it on the backoff after re-arming output.
        device.fail = true;
        int before = device.attempts;
        worker.submit(5, frame(30));
        await(() -> results.has(5, UsbBatch.STATUS_FAILED), "the failed write is reported");
        int failed = device.attempts;
        check(failed == before + 1, "one attempt per failure");
        check(worker.submit(6, frame(31)), "a newer frame replaces the failed one during the backoff");
        Thread.sleep(80);
        check(device.attempts == failed, "the newer frame waits for the backoff instead of retrying at once");
        device.fail = false;
        await(() -> Arrays.equals(device.last(), frame(31)), "the retry delivers the newest frame");
        check(device.rearms > 0, "the retry re-armed the output");
        worker.stop();
        check(!worker.submit(7, frame(40)), "a stopped worker accepts nothing");

        // The backoff doubles up to its bound.
        Device flaky = new Device();
        flaky.fail = true;
        Results flakyResults = new Results();
        UsbOutputWorker doubling = latest(flaky, flakyResults, 20, 40);
        doubling.submit(1, frame(1));
        await(() -> flaky.attempts >= 4, "failed writes keep retrying on the bounded backoff");
        doubling.stop();
    }

    private static void terminalBlackout() throws Exception {
        // Review case M3: after a lit write, closing writes exactly one blackout before the handle is released.
        Device torn = new Device();
        Results results = new Results();
        UsbOutputWorker lit = latest(torn, results, 250, 4000);
        lit.submit(1, frame(30));
        await(() -> torn.writes.size() == 1, "the lit frame is written");
        check(lit.lit(), "a lit frame marks the handle lit");
        check(lit.terminate(true, 2000), "the close steps finish in time");
        check(torn.writes.size() == 2 && Arrays.equals(torn.last(), frame(0)), "closing writes exactly one blackout");
        check(results.confirmed && results.terminals == 1, "the blackout is confirmed by its write");
        check(!lit.submit(2, frame(31)), "a closed worker rejects newer lit frames");

        // A blackout pending during a backoff is written promptly, without waiting for the backoff.
        Device flaky = new Device();
        Results flakyResults = new Results();
        UsbOutputWorker retrying = latest(flaky, flakyResults, 5000, 5000);
        flaky.fail = true;
        retrying.submit(1, frame(20));
        await(() -> flakyResults.has(1, UsbBatch.STATUS_FAILED), "the write failed and a retry waits");
        flaky.fail = false;
        long started = System.nanoTime();
        check(retrying.terminate(true, 2000), "closing during the backoff finishes");
        check(System.nanoTime() - started < 900_000_000L, "closing does not wait for the backoff");
        check(Arrays.equals(flaky.last(), frame(0)) && flaky.writes.size() == 1,
                "the attempted lit frame is darkened; the pending lit frame is never shown");
        check(flakyResults.has(1, UsbBatch.STATUS_SUPERSEDED) || flakyResults.has(1, UsbBatch.STATUS_FAILED),
                "the dropped frame was reported");

        // A blackout serializes behind the write in flight.
        Device slow = new Device();
        Results slowResults = new Results();
        UsbOutputWorker inFlight = latest(slow, slowResults, 250, 4000);
        slow.gate = new CountDownLatch(1);
        inFlight.submit(1, frame(50));
        await(() -> slow.attempts == 1, "a lit write is in flight");
        Thread closer = new Thread(() -> inFlight.terminate(true, 3000));
        closer.start();
        Thread.sleep(50);
        check(slow.writes.isEmpty(), "the blackout waits for the write in flight");
        CountDownLatch gate = slow.gate;
        slow.gate = null;
        gate.countDown();
        closer.join(3000);
        check(slow.writes.size() == 2 && Arrays.equals(slow.writes.get(0), frame(50))
                && Arrays.equals(slow.writes.get(1), frame(0)), "the blackout follows the write in flight");

        // Review case M3: a never-lit idle handle is left alone.
        Device dark = new Device();
        Results darkResults = new Results();
        UsbOutputWorker idle = latest(dark, darkResults, 250, 4000);
        check(idle.terminate(true, 2000) && dark.attempts == 0, "closing a never-lit handle writes nothing");
        check(darkResults.confirmed && darkResults.terminals == 1, "an idle close counts as confirmed");

        // A handle whose last write was the blackout itself is not lit any more.
        Device blank = new Device();
        UsbOutputWorker blanked = latest(blank, new Results(), 250, 4000);
        blanked.submit(1, frame(5));
        blanked.submit(2, frame(0));
        await(() -> Arrays.equals(blank.last(), frame(0)), "the game blacked out on its own");
        await(() -> !blanked.lit(), "an explicit blackout clears the lit state");
        int writes = blank.writes.size();
        blanked.terminate(true, 2000);
        check(blank.writes.size() == writes, "no redundant blackout after the game's own blackout");
    }

    private static void pauseAndResume() throws Exception {
        Device device = new Device();
        Results results = new Results();
        UsbOutputWorker worker = latest(device, results, 250, 4000);
        worker.submit(1, frame(60));
        await(() -> device.writes.size() == 1, "the lit frame is written");
        check(worker.terminate(false, 2000), "the pause steps finish");
        check(Arrays.equals(device.last(), frame(0)) && worker.suspended(), "pausing darkens and suspends output");
        check(!worker.submit(2, frame(61)), "a paused worker rejects lit frames");
        worker.resume();
        await(() -> Arrays.equals(device.last(), frame(60)), "resuming shows the last lit frame again");
        check(worker.submit(3, frame(62)), "a resumed worker accepts frames");
        await(() -> Arrays.equals(device.last(), frame(62)), "and writes them");
        worker.stop();
    }

    private static void acknowledged() throws Exception {
        Device device = new Device();
        Results results = new Results();
        UsbChannelIo replies = new UsbChannelIo(2);
        byte[] ack = {(byte) 0xE0, 1, 2, 3};
        List<UsbOpenPlan.Step> steps = Arrays.asList(new UsbOpenPlan.Step(new byte[]{0x31}, ack, 500),
                new UsbOpenPlan.Step(new byte[]{0x3C}, ack, 500));
        UsbOutputWorker worker = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, device, results, replies, 0,
                0, steps, steps);
        // Commands are written in order and every write result is reported; nothing is coalesced.
        for (int i = 0; i < 5; i++) {
            check(worker.submit(i, new byte[]{(byte) i}), "command " + i + " is accepted");
        }
        await(() -> device.writes.size() == 5, "every command is written");
        for (int i = 0; i < 5; i++) {
            check(device.writes.get(i)[0] == i, "command " + i + " keeps its order");
            check(results.has(i, UsbBatch.STATUS_OK), "command " + i + " is reported");
        }
        // Terminal steps wait for their exact replies, which may arrive at once.
        device.replies = replies;
        device.reply = ack;
        check(worker.terminate(true, 3000) && results.confirmed, "acknowledged terminal steps are confirmed");
        check(device.writes.size() == 7, "both steps were written");

        // A missing reply ends the terminal action unconfirmed at its deadline.
        Device silent = new Device();
        Results silentResults = new Results();
        UsbChannelIo quiet = new UsbChannelIo(2);
        UsbOutputWorker unanswered = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, silent, silentResults,
                quiet, 0, 0, steps, steps);
        unanswered.submit(1, new byte[]{1});
        await(() -> silent.writes.size() == 1, "the command is written");
        long started = System.nanoTime();
        check(unanswered.terminate(true, 3000), "the terminal action ends");
        check(!silentResults.confirmed && silent.writes.size() == 2, "a missing reply stops at the first step");
        check(System.nanoTime() - started >= 400_000_000L, "the step waited for its deadline");

        // A full command queue rejects, so the managed worker retries.
        Device blocked = new Device();
        blocked.gate = new CountDownLatch(1);
        UsbOutputWorker full = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, blocked, new Results(), null, 0,
                0, steps, steps);
        int accepted = 0;
        for (int i = 0; i < UsbOutputWorker.MAX_COMMANDS + 5; i++) {
            if (full.submit(i, new byte[]{1})) {
                accepted++;
            }
        }
        check(accepted <= UsbOutputWorker.MAX_COMMANDS + 1, "the command queue is bounded");
        blocked.gate.countDown();
        full.stop();
    }
}
