package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

import java.util.function.BooleanSupplier;
import java.util.function.Function;

/**
 * Checks the generic output worker that replaced the Maimoller, ceiling and LED output classes: latest-frame
 * coalescing, the failure backoff with a newer frame, prearmed terminal blackout after a lit write, prompt blackout of
 * a pending frame during a backoff, no redundant blackout on a never-lit idle handle, pause and resume with the newest
 * desired frame, frame expiry without renewal, a retry superseded during its re-arm that is never written after the
 * newer frame, the refresh of the frame written last on a lit and resumed handle, never on a never-lit one and never
 * after a pause or close, a resumed game-dark frame refreshed again, no write between a pause or close accepted during
 * a re-arm and its blackout, dark refreshes ending at the frame's expiry, and acknowledged commands with terminal
 * steps confirmed by their exact replies, never by the late reply of a gameplay command.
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
        final List<Long> writtenAt = Collections.synchronizedList(new ArrayList<>());
        volatile int attempts;
        volatile int rearms;
        volatile boolean fail;
        volatile int failNext;
        volatile CountDownLatch gate;
        volatile UsbChannelIo replies;
        volatile byte[] reply;
        volatile Function<byte[], byte[]> answers;
        volatile long replyHandle = 1;
        volatile int silentWrite = -1;
        volatile long rearmDelayMs;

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
            if (fail || failNext > 0) {
                failNext = Math.max(0, failNext - 1);
                throw new IOException("write failed");
            }
            writes.add(payload.clone());
            writtenAt.add(System.nanoTime());
            UsbChannelIo channel = replies;
            Function<byte[], byte[]> board = answers;
            byte[] answer = board != null ? board.apply(payload) : reply;
            // The board leaves one chosen write unanswered.
            if (channel != null && answer != null && writes.size() - 1 != silentWrite) {
                channel.data(replyHandle, 0, answer, 0, answer.length);
            }
            return null;
        }

        @Override
        public boolean rearm() {
            rearms++;
            if (rearmDelayMs > 0) {
                try {
                    Thread.sleep(rearmDelayMs);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }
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
        pauseKeepsNewestFrame();
        frameLifetime();
        expiryDuringBackoff();
        agedFrameExpiresByItsRenewal();
        rearmPastDeadlineDarkens();
        newerFrameSupersedesRearmedRetry();
        refreshKeepsActiveFrame();
        refreshNeverStartsOnIdleHandle();
        terminalStepsEndRefresh();
        refreshNeverWritesExpiredFrame();
        resumeKeepsGameDarkRefreshed();
        terminalDuringRearmDropsLitWrite();
        darkRefreshEndsAtExpiry();
        darkRefreshRetryEndsAtExpiry();
        darkRefreshRearmEndsAtExpiry();
        acknowledged();
        staleGameplayAck();
        strayByteNeverFences();
        unrelatedAckNeverFences();
        retiredWriterKeepsOutstandingCommand();
        retiredHandleNeverConfirms();
        settledCommandNeedsNoFence();
        System.out.println("PASS: " + checks + " USB output worker checks");
    }

    /** Returns the index of the first write equal to a frame, or -1. */
    private static int firstWrite(Device device, byte[] frame) {
        synchronized (device.writes) {
            for (int i = 0; i < device.writes.size(); i++) {
                if (Arrays.equals(device.writes.get(i), frame)) {
                    return i;
                }
            }
        }
        return -1;
    }

    /** Returns the index of the last write equal to a frame, or -1. */
    private static int lastWrite(Device device, byte[] frame) {
        synchronized (device.writes) {
            for (int i = device.writes.size() - 1; i >= 0; i--) {
                if (Arrays.equals(device.writes.get(i), frame)) {
                    return i;
                }
            }
        }
        return -1;
    }

    private static void pauseKeepsNewestFrame() throws Exception {
        // Review case: the game queues dark behind an in-flight lit write, then the Activity pauses and resumes. The
        // physical writes must never show lit again after dark.
        Device device = new Device();
        Results results = new Results();
        UsbOutputWorker worker = latest(device, results, 250, 4000);
        device.gate = new CountDownLatch(1);
        check(worker.submit(1, frame(70)), "a lit frame is accepted");
        await(() -> device.attempts == 1, "the lit write is in flight");
        check(worker.submit(2, frame(0)), "the game's dark frame is accepted behind it");
        Thread pauser = new Thread(() -> worker.terminate(false, 3000));
        pauser.start();
        Thread.sleep(30);
        CountDownLatch gate = device.gate;
        device.gate = null;
        gate.countDown();
        pauser.join(3000);
        check(worker.suspended(), "the pause suspended output");
        worker.resume();
        await(() -> device.writes.size() >= 3, "the resume wrote the newest desired frame");
        Thread.sleep(50);
        int dark = firstWrite(device, frame(0));
        check(dark >= 0 && lastWrite(device, frame(70)) < dark, "lit is never written after dark: " + device.writes.size());
        check(Arrays.equals(device.last(), frame(0)), "resuming keeps the explicit dark frame the game asked for");
        worker.stop();

        // A newer lit frame pending at the pause is the one a resume shows, never the older lit frame.
        Device newer = new Device();
        UsbOutputWorker latestFrame = latest(newer, new Results(), 250, 4000);
        newer.gate = new CountDownLatch(1);
        latestFrame.submit(1, frame(72));
        await(() -> newer.attempts == 1, "the first lit write is in flight");
        latestFrame.submit(2, frame(73));
        Thread pausing = new Thread(() -> latestFrame.terminate(false, 3000));
        pausing.start();
        Thread.sleep(30);
        CountDownLatch release = newer.gate;
        newer.gate = null;
        release.countDown();
        pausing.join(3000);
        latestFrame.resume();
        await(() -> Arrays.equals(newer.last(), frame(73)), "resuming shows the newest frame the game asked for");
        check(lastWrite(newer, frame(72)) < firstWrite(newer, frame(0)), "the older lit frame never returns");
        latestFrame.stop();
    }

    private static void frameLifetime() throws Exception {
        // A frame the game stops renewing, because Unity stalled, is darkened by the worker one second after the
        // game's last renewal, without any Unity call.
        Device device = new Device();
        Results results = new Results();
        UsbOutputWorker worker = new UsbOutputWorker("ceiling", UsbOutputWorker.LATEST_FRAME, device, results, null,
                2000, 2000, blackout(), blackout(), 1000);
        long started = System.nanoTime();
        check(worker.submit(1, frame(80)), "a lit frame is accepted");
        await(() -> device.writes.size() == 1, "the lit frame is written");
        Thread.sleep(600);
        check(device.writes.size() == 1 && worker.lit(), "a frame within its lifetime stays lit");
        await(() -> Arrays.equals(device.last(), frame(0)), "a stalled frame is darkened");
        long elapsed = (System.nanoTime() - started) / 1_000_000L;
        check(elapsed >= 950 && elapsed < 2500, "the frame expired one second after its renewal: " + elapsed + " ms");
        check(!worker.lit() && !worker.suspended(), "an expiry darkens without suspending output");

        // A renewal after the expiry shows the desired frame again; renewals keep it lit.
        check(worker.renew(0), "a renewal is accepted");
        await(() -> Arrays.equals(device.last(), frame(80)), "a renewal after the expiry shows the frame again");
        int writes = device.writes.size();
        for (int i = 0; i < 5; i++) {
            Thread.sleep(300);
            check(worker.renew(0), "renewal " + i);
        }
        check(device.writes.size() == writes, "renewed frames are neither darkened nor written again");

        // A renewal stamped long ago does not extend the frame: renewed at 1016 ms and seen at 4000 ms, it is dark.
        check(worker.renew(4000 - 1016), "a late renewal is accepted");
        long renewed = System.nanoTime();
        await(() -> Arrays.equals(device.last(), frame(0)), "a frame renewed three seconds ago is darkened");
        check((System.nanoTime() - renewed) / 1_000_000L < 1300, "it expires one second after the last fresh renewal");
        worker.stop();

        // A channel without a lifetime never expires and rejects renewals.
        Device steady = new Device();
        UsbOutputWorker plain = latest(steady, new Results(), 250, 4000);
        plain.submit(1, frame(81));
        Thread.sleep(200);
        check(!plain.renew(0) && steady.writes.size() == 1, "frames without a lifetime never expire");
        plain.stop();
    }

    private static void expiryDuringBackoff() throws Exception {
        // Codex case with production ceiling timing: a lit write fails at once, its retry waits 2000 ms, and the
        // frame's lifetime is 1000 ms. The worker must wake at the expiry and darken instead of retrying the stale lit
        // payload at 2003 ms.
        Device device = new Device();
        device.failNext = 1;
        Results results = new Results();
        UsbOutputWorker worker = new UsbOutputWorker("ceiling", UsbOutputWorker.LATEST_FRAME, device, results, null,
                2000, 2000, blackout(), blackout(), 1000);
        long started = System.nanoTime();
        check(worker.submit(1, frame(90)), "a lit frame is accepted");
        await(() -> results.has(1, UsbBatch.STATUS_FAILED), "its first write fails");
        await(() -> device.writes.size() == 1, "the expired frame is darkened");
        long darkAt = (device.writtenAt.get(0) - started) / 1_000_000L;
        check(Arrays.equals(device.writes.get(0), frame(0)), "the first successful write is dark");
        check(darkAt >= 950 && darkAt < 1500, "dark at the frame's expiry, not at the retry: " + darkAt + " ms");
        Thread.sleep(Math.max(0, 2300 - (System.nanoTime() - started) / 1_000_000L));
        check(firstWrite(device, frame(90)) < 0 && device.attempts == 2, "the stale lit payload is never retried");
        check(!worker.lit(), "the lamps are dark");

        // A renewal shows the frame again once output works.
        check(worker.renew(0), "a renewal is accepted");
        await(() -> Arrays.equals(device.last(), frame(90)), "a renewed frame is written");
        worker.stop();

        // A newer dark frame pending during the backoff is still written, also after the lit frame expired.
        Device dark = new Device();
        dark.failNext = 1;
        UsbOutputWorker darkening = new UsbOutputWorker("ceiling", UsbOutputWorker.LATEST_FRAME, dark, new Results(),
                null, 300, 300, blackout(), blackout(), 1000);
        darkening.submit(1, frame(91));
        await(() -> dark.attempts == 1, "the lit write failed");
        darkening.submit(2, frame(0));
        await(() -> dark.writes.size() == 1 && Arrays.equals(dark.last(), frame(0)), "the game's dark frame is written");
        Thread.sleep(1200);
        check(firstWrite(dark, frame(91)) < 0, "the failed lit frame never returns");
        darkening.stop();
    }

    private static void agedFrameExpiresByItsRenewal() throws Exception {
        // Codex round 3 case: a ceiling frame the game renewed 700 ms before Unity submitted it expires 300 ms after
        // the submission, at its game deadline, not one whole lifetime after the submission.
        Device device = new Device();
        UsbOutputWorker worker = new UsbOutputWorker("ceiling", UsbOutputWorker.LATEST_FRAME, device, new Results(),
                null, 2000, 2000, blackout(), blackout(), 1000);
        long started = System.nanoTime();
        check(worker.submitFrame(1, frame(95), 700), "an aged lit frame is accepted");
        await(() -> device.writes.size() == 1 && Arrays.equals(device.last(), frame(95)), "the aged frame is written");
        await(() -> Arrays.equals(device.last(), frame(0)), "the aged frame is darkened");
        long darkAt = (device.writtenAt.get(device.writtenAt.size() - 1) - started) / 1_000_000L;
        check(darkAt >= 250 && darkAt < 700, "dark at the game deadline 300 ms after the submission: " + darkAt + " ms");
        worker.stop();

        // A frame older than its lifetime is never written lit.
        Device stale = new Device();
        UsbOutputWorker expiredWorker = new UsbOutputWorker("ceiling", UsbOutputWorker.LATEST_FRAME, stale,
                new Results(), null, 2000, 2000, blackout(), blackout(), 1000);
        check(expiredWorker.submitFrame(1, frame(96), 1200), "an expired frame is accepted");
        Thread.sleep(200);
        check(firstWrite(stale, frame(96)) < 0, "a frame past its game deadline is never written lit");
        expiredWorker.stop();
    }

    private static void rearmPastDeadlineDarkens() throws Exception {
        // Codex round 3 case: renewals keep a lit ceiling frame until 2453 ms after a failed write, its retry is due at
        // 2000 ms, and the HID re-arm blocks for 604 ms. The stale lit retry at 2604 ms must never be written: the
        // worker darkens instead.
        Device device = new Device();
        device.failNext = 1;
        device.rearmDelayMs = 604;
        Results results = new Results();
        UsbOutputWorker worker = new UsbOutputWorker("ceiling", UsbOutputWorker.LATEST_FRAME, device, results, null,
                2000, 2000, blackout(), blackout(), 1000);
        long started = System.nanoTime();
        check(worker.submit(1, frame(97)), "a lit frame is accepted");
        await(() -> results.has(1, UsbBatch.STATUS_FAILED), "its first write fails");
        for (long at : new long[]{350, 700, 1050, 1453}) {
            Thread.sleep(Math.max(0, at - (System.nanoTime() - started) / 1_000_000L));
            check(worker.renew(0), "renewal at " + at + " ms");
        }
        long deadline = (System.nanoTime() - started) / 1_000_000L + 1000;
        long end = System.nanoTime() + 4_000_000_000L;
        while (device.writes.isEmpty() && System.nanoTime() < end) {
            Thread.sleep(5);
        }
        check(device.rearms == 1, "the retry re-armed the output once");
        check(device.writes.size() == 1 && Arrays.equals(device.writes.get(0), frame(0)),
                "the retry after the blocking re-arm writes dark, not the stale lit frame");
        long darkAt = (device.writtenAt.get(0) - started) / 1_000_000L;
        check(darkAt >= deadline, "the re-arm ended after the deadline " + deadline + " ms: " + darkAt + " ms");
        check(firstWrite(device, frame(97)) < 0 && !worker.lit(), "the stale lit frame is never written");
        worker.stop();
    }

    private static List<UsbOpenPlan.Step> ringBlackout(byte[] colorAck, byte[] commitAck, int deadlineMs) {
        List<UsbOpenPlan.Step> steps = new ArrayList<>();
        for (int i = 0; i < 8; i++) {
            steps.add(new UsbOpenPlan.Step(new byte[]{0x31, (byte) i, 0}, colorAck, deadlineMs));
        }
        steps.add(new UsbOpenPlan.Step(new byte[]{0x3C}, commitAck, deadlineMs));
        return steps;
    }

    private static void strayByteNeverFences() throws Exception {
        // Codex case: a gameplay 0x31 command is in flight; one unrelated byte arrives, then 35 ms of silence, then the
        // command's delayed ACK. The board answers only eight of the nine blackout commands, never step 0. The stray
        // byte must not complete the fence, so the delayed ACK is fenced and the blackout is reported unconfirmed.
        byte[] colorAck = {(byte) 0xE0, 1, 2, 0x31};
        byte[] commitAck = {(byte) 0xE0, 1, 2, 0x3C};
        List<UsbOpenPlan.Step> steps = ringBlackout(colorAck, commitAck, 300);
        Device device = new Device();
        Results results = new Results();
        UsbChannelIo replies = new UsbChannelIo(2);
        UsbOutputWorker worker = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, device, results,
                replies.forHandle(1), 0, 0, steps, steps);
        check(worker.submitCommand(1, new byte[]{0x31, 5, 1}, colorAck), "the gameplay command is accepted");
        await(() -> device.writes.size() == 1, "the gameplay command is written");
        device.replies = replies;
        device.answers = payload -> payload[0] == 0x3C ? commitAck : colorAck;
        // Blackout step 0 is the second write: the board never answers it, but answers the other eight.
        device.silentWrite = 1;
        Thread line = new Thread(() -> {
            try {
                Thread.sleep(5);
                replies.data(1, 0, new byte[]{0x55}, 0, 1);
                Thread.sleep(95);
                replies.data(1, 0, colorAck, 0, colorAck.length);
            }
            catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            }
        });
        line.start();
        check(worker.terminate(true, 6000), "the terminal action ends");
        line.join();
        check(device.writes.size() >= 2 && device.writes.get(1)[0] == 0x31, "blackout step 0 is written");
        check(!results.confirmed, "a stray byte plus a delayed gameplay ACK never confirms the blackout");

        // The same line with a board that answers all nine steps confirms the blackout: the fence took the gameplay
        // ACK, and every step is confirmed by its own reply.
        Device answering = new Device();
        Results answered = new Results();
        UsbChannelIo channel = new UsbChannelIo(2);
        UsbOutputWorker confirming = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, answering, answered,
                channel.forHandle(1), 0, 0, steps, steps);
        confirming.submitCommand(1, new byte[]{0x31, 5, 1}, colorAck);
        await(() -> answering.writes.size() == 1, "the second gameplay command is written");
        answering.replies = channel;
        answering.answers = payload -> payload[0] == 0x3C ? commitAck : colorAck;
        Thread answer = new Thread(() -> {
            try {
                Thread.sleep(5);
                channel.data(1, 0, new byte[]{0x55}, 0, 1);
                Thread.sleep(95);
                channel.data(1, 0, colorAck, 0, colorAck.length);
            }
            catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            }
        });
        answer.start();
        check(confirming.terminate(true, 6000), "the terminal action ends");
        answer.join();
        check(answered.confirmed && answering.writes.size() == 10, "a board answering all nine steps confirms it");
    }

    private static void unrelatedAckNeverFences() throws Exception {
        // Codex round 3 case: a gameplay 0x31 command is outstanding when the blackout starts. A valid but unrelated
        // 0x3C ACK arrives first, then the gameplay command's own delayed 0x31 ACK. The board answers only eight of
        // the nine blackout steps, never step 0. The 0x3C ACK must not complete the fence, so the delayed 0x31 ACK is
        // fenced instead of filling step 0: 8 genuine ACKs never report 9 steps confirmed.
        byte[] colorAck = {(byte) 0xE0, 1, 2, 0x31};
        byte[] commitAck = {(byte) 0xE0, 1, 2, 0x3C};
        List<UsbOpenPlan.Step> steps = ringBlackout(colorAck, commitAck, 300);
        Device device = new Device();
        Results results = new Results();
        UsbChannelIo replies = new UsbChannelIo(2);
        UsbOutputWorker worker = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, device, results,
                replies.forHandle(1), 0, 0, steps, steps);
        check(worker.submitCommand(1, new byte[]{0x31, 5, 1}, colorAck), "the gameplay command is accepted");
        await(() -> device.writes.size() == 1, "the gameplay command is written");
        device.replies = replies;
        device.answers = payload -> payload[0] == 0x3C ? commitAck : colorAck;
        // Blackout step 0 is the second write: the board never answers it, but answers the other eight.
        device.silentWrite = 1;
        Thread line = new Thread(() -> {
            try {
                Thread.sleep(5);
                replies.data(1, 0, commitAck, 0, commitAck.length);
                Thread.sleep(95);
                replies.data(1, 0, colorAck, 0, colorAck.length);
            }
            catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            }
        });
        line.start();
        check(worker.terminate(true, 6000), "the terminal action ends");
        line.join();
        check(device.writes.size() >= 2 && device.writes.get(1)[0] == 0x31, "blackout step 0 is written");
        check(!results.confirmed && device.writes.size() == 2,
                "an unrelated 0x3C ACK plus a delayed gameplay ACK never confirms the blackout: " + device.writes.size());

        // The fence times out without the command's own reply: only an unrelated ACK arrives, so it is unconfirmed.
        Device quiet = new Device();
        Results unsure = new Results();
        UsbChannelIo channel = new UsbChannelIo(2);
        UsbOutputWorker fencing = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, quiet, unsure,
                channel.forHandle(1), 0, 0, steps, steps);
        fencing.submitCommand(1, new byte[]{0x31, 5, 1}, colorAck);
        await(() -> quiet.writes.size() == 1, "the second gameplay command is written");
        quiet.replies = channel;
        quiet.answers = payload -> payload[0] == 0x3C ? commitAck : colorAck;
        channel.data(1, 0, commitAck, 0, commitAck.length);
        check(fencing.terminate(true, 6000) && !unsure.confirmed,
                "a fence that only saw an unrelated ACK leaves the blackout unconfirmed");
    }

    private static void retiredWriterKeepsOutstandingCommand() throws Exception {
        // Codex round 3 case: the writer of a retired handle resumes after the handle swap and marks and fences a
        // command of its own. It must never touch the current handle's outstanding command: the current gameplay
        // 0x31 stays outstanding, its delayed ACK is fenced, and 8 genuine blackout ACKs stay unconfirmed.
        byte[] colorAck = {(byte) 0xE0, 1, 2, 0x31};
        byte[] commitAck = {(byte) 0xE0, 1, 2, 0x3C};
        List<UsbOpenPlan.Step> steps = ringBlackout(colorAck, commitAck, 300);
        UsbChannelIo replies = new UsbChannelIo(2);
        UsbOutputWorker.Replies retired = replies.forHandle(1);
        Device device = new Device();
        Results results = new Results();
        UsbOutputWorker worker = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, device, results,
                replies.forHandle(2), 0, 0, steps, steps);
        check(worker.submitCommand(7, new byte[]{0x31, 5, 1}, colorAck), "the gameplay command is accepted");
        await(() -> device.writes.size() == 1, "the gameplay command is written");
        // The retired writer resumes: it marks its own command written and fences it.
        retired.written(3, commitAck);
        check(!retired.fence(0), "the retired writer's own fence finds no reply of its handle");
        check(!replies.settled(1, 3), "a settlement of the retired handle settles nothing");
        check(!replies.settled(2, 6), "a stale settlement of an earlier command settles nothing");
        device.replies = replies;
        device.replyHandle = 2;
        device.answers = payload -> payload[0] == 0x3C ? commitAck : colorAck;
        device.silentWrite = 1;
        Thread line = new Thread(() -> {
            try {
                Thread.sleep(100);
                replies.data(2, 0, colorAck, 0, colorAck.length);
            }
            catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            }
        });
        line.start();
        check(worker.terminate(true, 6000), "the terminal action ends");
        line.join();
        check(device.writes.size() >= 2 && device.writes.get(1)[0] == 0x31, "blackout step 0 is written");
        check(!results.confirmed && device.writes.size() == 2,
                "a retired writer never lets the delayed gameplay ACK confirm the blackout: " + device.writes.size());
    }

    private static void retiredHandleNeverConfirms() throws Exception {
        // Codex case: bytes of a retired handle must never satisfy the fence or confirm a step. The worker writes to
        // handle 2; every reply arrives on the retired handle 1.
        byte[] ack = {(byte) 0xE0, 1, 2, 0x31};
        List<UsbOpenPlan.Step> steps = Collections.singletonList(new UsbOpenPlan.Step(new byte[]{0x31, 0}, ack, 200));
        Device device = new Device();
        Results results = new Results();
        UsbChannelIo replies = new UsbChannelIo(2);
        UsbOutputWorker worker = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, device, results,
                replies.forHandle(2), 0, 0, steps, steps);
        device.replies = replies;
        device.reply = ack;
        // The gameplay command is answered on the worker's own handle, so the fence completes and owns the replies.
        device.replyHandle = 2;
        worker.submitCommand(1, new byte[]{0x31, 5}, ack);
        await(() -> device.writes.size() == 1, "the gameplay command is written");
        device.replyHandle = 1;
        check(worker.terminate(true, 3000), "the terminal action ends");
        check(device.writes.size() == 2 && !results.confirmed, "step replies of a retired handle confirm nothing");

        // A gameplay reply on the retired handle never completes the fence either: ownership stays ambiguous.
        Device stale = new Device();
        Results staleResults = new Results();
        UsbChannelIo channelIo = new UsbChannelIo(2);
        UsbOutputWorker fencing = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, stale, staleResults,
                channelIo.forHandle(2), 0, 0, steps, steps);
        stale.replies = channelIo;
        stale.reply = ack;
        stale.replyHandle = 1;
        fencing.submitCommand(1, new byte[]{0x31, 5}, ack);
        await(() -> stale.writes.size() == 1, "the second gameplay command is written");
        stale.replyHandle = 2;
        check(fencing.terminate(true, 3000) && !staleResults.confirmed,
                "a gameplay reply of a retired handle leaves the blackout unconfirmed");

        // The same replies on the worker's own handle confirm the blackout.
        Device own = new Device();
        Results ownResults = new Results();
        UsbChannelIo channel = new UsbChannelIo(2);
        UsbOutputWorker current = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, own, ownResults,
                channel.forHandle(2), 0, 0, steps, steps);
        own.replies = channel;
        own.reply = ack;
        own.replyHandle = 2;
        current.submitCommand(1, new byte[]{0x31, 5}, ack);
        await(() -> own.writes.size() == 1, "the gameplay command is written");
        check(current.terminate(true, 3000) && ownResults.confirmed, "replies of the worker's handle confirm it");
    }

    private static void settledCommandNeedsNoFence() throws Exception {
        // A command whose reply is no terminal reply, such as the board information query, is settled by the managed
        // worker once it parsed the reply: the blackout then starts at once and is confirmed by its own replies.
        byte[] ack = {(byte) 0xE0, 1, 2, 0x31};
        List<UsbOpenPlan.Step> steps = Collections.singletonList(new UsbOpenPlan.Step(new byte[]{0x31, 0}, ack, 400));
        Device device = new Device();
        Results results = new Results();
        UsbChannelIo replies = new UsbChannelIo(2);
        UsbOutputWorker worker = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, device, results,
                replies.forHandle(1), 0, 0, steps, steps);
        worker.submit(1, new byte[]{(byte) 0xF0});
        await(() -> device.writes.size() == 1, "the query is written");
        replies.data(1, 0, new byte[]{(byte) 0xE0, 1, 9, (byte) 0xF0, 7, 7}, 0, 6);
        check(!replies.settled(2, 1), "another handle cannot settle the command");
        check(!replies.settled(1, 0), "a settlement of another command settles nothing");
        check(replies.settled(1, 1), "the managed worker settles its command");
        device.replies = replies;
        device.reply = ack;
        long started = System.nanoTime();
        check(worker.terminate(true, 3000) && results.confirmed, "a settled command leaves the blackout confirmed");
        check(System.nanoTime() - started < 300_000_000L, "without waiting for the fence window");

        // The unsettled query leaves ownership ambiguous after its window: unconfirmed, never falsely confirmed.
        Device unsettled = new Device();
        Results ambiguous = new Results();
        UsbChannelIo channel = new UsbChannelIo(2);
        UsbOutputWorker open = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, unsettled, ambiguous,
                channel.forHandle(1), 0, 0, steps, steps);
        open.submit(1, new byte[]{(byte) 0xF0});
        await(() -> unsettled.writes.size() == 1, "the second query is written");
        channel.data(1, 0, new byte[]{(byte) 0xE0, 1, 9, (byte) 0xF0, 7, 7}, 0, 6);
        unsettled.replies = channel;
        unsettled.reply = ack;
        check(open.terminate(true, 3000) && !ambiguous.confirmed, "an unsettled query leaves the blackout unconfirmed");
    }

    private static void staleGameplayAck() throws Exception {
        // Review case: a 0x31 gameplay command is in flight when the blackout starts, and its delayed ACK is identical
        // to the reply of blackout step 0. The board never answers the blackout itself.
        byte[] ack = {(byte) 0xE0, 1, 2, 0x31};
        List<UsbOpenPlan.Step> steps = Collections.singletonList(new UsbOpenPlan.Step(new byte[]{0x31, 0}, ack, 300));
        Device device = new Device();
        Results results = new Results();
        UsbChannelIo replies = new UsbChannelIo(2);
        UsbOutputWorker worker = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, device, results,
                replies.forHandle(1), 0, 0, steps, steps);
        check(worker.submitCommand(1, new byte[]{0x31, 5}, ack), "the gameplay command is accepted");
        await(() -> device.writes.size() == 1, "the gameplay command is written");
        Thread late = new Thread(() -> {
            try {
                Thread.sleep(60);
            }
            catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            }
            replies.data(1, 0, ack, 0, ack.length);
        });
        late.start();
        check(worker.terminate(true, 3000), "the terminal action ends");
        late.join();
        check(device.writes.size() == 2 && device.writes.get(1)[0] == 0x31, "blackout step 0 is written");
        check(!results.confirmed, "the gameplay command's late ACK never confirms the blackout");

        // The same race with a board that answers the step: the fenced ACK is consumed and the step's own reply
        // confirms it.
        Device answering = new Device();
        Results answered = new Results();
        UsbChannelIo channel = new UsbChannelIo(2);
        UsbOutputWorker confirming = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, answering, answered,
                channel.forHandle(1), 0, 0, steps, steps);
        confirming.submitCommand(1, new byte[]{0x31, 6}, ack);
        await(() -> answering.writes.size() == 1, "the second gameplay command is written");
        answering.replies = channel;
        answering.reply = ack;
        Thread delayed = new Thread(() -> {
            try {
                Thread.sleep(60);
            }
            catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            }
            channel.data(1, 0, ack, 0, ack.length);
        });
        delayed.start();
        check(confirming.terminate(true, 3000) && answered.confirmed, "the step's own reply confirms the blackout");
        delayed.join();

        // A command whose reply never arrives leaves ownership ambiguous: the step is unconfirmed even when a
        // matching reply follows it.
        Device ambiguous = new Device();
        Results unsure = new Results();
        UsbChannelIo quiet = new UsbChannelIo(2);
        UsbOutputWorker silent = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, ambiguous, unsure,
                quiet.forHandle(1), 0, 0, steps, steps);
        silent.submitCommand(1, new byte[]{0x31, 7}, ack);
        await(() -> ambiguous.writes.size() == 1, "the unanswered command is written");
        ambiguous.replies = quiet;
        ambiguous.reply = ack;
        long started = System.nanoTime();
        check(silent.terminate(true, 3000), "the terminal action ends");
        check(!unsure.confirmed && ambiguous.writes.size() == 2, "an unfenced reply leaves the blackout unconfirmed");
        check(System.nanoTime() - started >= 250_000_000L, "the fence waited for the command's reply window");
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
        UsbOutputWorker worker = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, device, results,
                replies.forHandle(1), 0, 0, steps, steps);
        // The board acknowledges every write at once.
        device.replies = replies;
        device.reply = ack;
        // Commands are written in order and every write result is reported; nothing is coalesced.
        for (int i = 0; i < 5; i++) {
            check(worker.submitCommand(i, new byte[]{(byte) i}, ack), "command " + i + " is accepted");
        }
        await(() -> device.writes.size() == 5, "every command is written");
        for (int i = 0; i < 5; i++) {
            check(device.writes.get(i)[0] == i, "command " + i + " keeps its order");
            check(results.has(i, UsbBatch.STATUS_OK), "command " + i + " is reported");
        }
        // Terminal steps wait for their exact replies, which may arrive at once.
        check(worker.terminate(true, 3000) && results.confirmed, "acknowledged terminal steps are confirmed");

        check(device.writes.size() == 7, "both steps were written");

        // A missing reply ends the terminal action unconfirmed at its deadline.
        Device silent = new Device();
        Results silentResults = new Results();
        UsbChannelIo quiet = new UsbChannelIo(2);
        UsbOutputWorker unanswered = new UsbOutputWorker("ack", UsbOutputWorker.ACKNOWLEDGED, silent, silentResults,
                quiet.forHandle(1), 0, 0, steps, steps);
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

    /** Waits until a time after a start, in milliseconds. */
    private static void sleepUntil(long started, long atMs) throws InterruptedException {
        Thread.sleep(Math.max(0, atMs - (System.nanoTime() - started) / 1_000_000L));
    }

    private static void newerFrameSupersedesRearmedRetry() throws Exception {
        // Codex round 4 case: red was renewed 700 ms before its submission, so it expires 300 ms after it. Its first
        // write fails, and the retry's HID re-arm blocks from 100 ms to 500 ms. Black is accepted at 333 ms, during the
        // re-arm. The expired red must never be written after the re-arm, also not although black's later deadline was
        // accepted meanwhile: black is the only color written.
        Device device = new Device();
        device.failNext = 1;
        device.rearmDelayMs = 400;
        Results results = new Results();
        UsbOutputWorker worker = new UsbOutputWorker("ceiling", UsbOutputWorker.LATEST_FRAME, device, results, null,
                100, 100, blackout(), blackout(), 1000);
        long started = System.nanoTime();
        check(worker.submitFrame(1, frame(98), 700), "an aged red frame is accepted");
        await(() -> results.has(1, UsbBatch.STATUS_FAILED), "its first write fails");
        await(() -> device.rearms == 1, "its retry re-arms the output");
        sleepUntil(started, 333);
        check(device.writes.isEmpty(), "the re-arm still blocks at 333 ms");
        check(worker.submitFrame(2, frame(0), 0), "black is accepted during the re-arm");
        await(() -> !device.writes.isEmpty(), "a color is written after the re-arm");
        Thread.sleep(150);
        check(firstWrite(device, frame(98)) < 0, "the expired, superseded red is never written");
        check(device.writes.size() == 1 && Arrays.equals(device.writes.get(0), frame(0)), "black is the only write");
        check(results.has(1, UsbBatch.STATUS_SUPERSEDED) && results.has(2, UsbBatch.STATUS_OK),
                "the red retry is superseded and black completes");
        check(!worker.lit(), "the lamps are dark");
        worker.stop();

        // A newer lit frame accepted during the re-arm supersedes a red retry that has not expired: red is dropped and
        // only the newer color is written.
        Device lit = new Device();
        lit.failNext = 1;
        lit.rearmDelayMs = 300;
        Results litResults = new Results();
        UsbOutputWorker newer = new UsbOutputWorker("ceiling", UsbOutputWorker.LATEST_FRAME, lit, litResults, null,
                100, 100, blackout(), blackout(), 1000);
        long litStarted = System.nanoTime();
        check(newer.submitFrame(1, frame(98), 0), "a fresh red frame is accepted");
        await(() -> lit.rearms == 1, "its retry re-arms the output");
        sleepUntil(litStarted, 250);
        check(lit.writes.isEmpty() && newer.submitFrame(2, frame(99), 0), "green is accepted during the re-arm");
        await(() -> !lit.writes.isEmpty(), "a color is written after the re-arm");
        Thread.sleep(150);
        check(firstWrite(lit, frame(98)) < 0 && Arrays.equals(lit.writes.get(0), frame(99)) && lit.writes.size() == 1,
                "the superseded red retry is dropped and green is the only write");
        check(litResults.has(1, UsbBatch.STATUS_SUPERSEDED), "the red retry is reported superseded");
        newer.stop();

        // A renewal of the frame in flight itself, during the re-arm, extends its own deadline: it is written.
        Device renewed = new Device();
        renewed.failNext = 1;
        renewed.rearmDelayMs = 400;
        UsbOutputWorker same = new UsbOutputWorker("ceiling", UsbOutputWorker.LATEST_FRAME, renewed, new Results(),
                null, 100, 100, blackout(), blackout(), 1000);
        long renewedStarted = System.nanoTime();
        check(same.submitFrame(1, frame(98), 700), "an aged red frame is accepted");
        await(() -> renewed.rearms == 1, "its retry re-arms the output");
        sleepUntil(renewedStarted, 200);
        check(renewed.writes.isEmpty() && same.renew(0), "red itself is renewed during the re-arm");
        await(() -> !renewed.writes.isEmpty(), "a color is written after the re-arm");
        check(Arrays.equals(renewed.writes.get(0), frame(98)) && same.lit(), "the renewed red in flight is written");
        same.stop();
    }

    /** Creates a latest-frame worker with a 250 ms to 4 s retry, a blackout and a refresh interval. */
    private static UsbOutputWorker refreshing(Device device, Results results, long lifetimeMs, long refreshMs) {
        return new UsbOutputWorker("dao", UsbOutputWorker.LATEST_FRAME, device, results, null, 250, 4000, blackout(),
                blackout(), lifetimeMs, refreshMs);
    }

    /** Returns the milliseconds between two recorded writes. */
    private static long gapMs(Device device, int first, int second) {
        return (device.writtenAt.get(second) - device.writtenAt.get(first)) / 1_000_000L;
    }

    private static void refreshKeepsActiveFrame() throws Exception {
        // Maimoller case: the controller shows its idle lights about 500 ms after the last LED write, so an unchanged
        // lit frame is written again every 400 ms without the game submitting it, also while Unity stalls.
        Device device = new Device();
        Results results = new Results();
        UsbOutputWorker worker = refreshing(device, results, 0, 400);
        check(worker.submit(1, frame(90)), "a lit frame is accepted");
        await(() -> device.writes.size() == 1, "the lit frame is written");
        Thread.sleep(1300);
        int writes = device.writes.size();
        check(writes >= 3 && writes <= 5, "the unchanged frame is written again every 400 ms: " + writes);
        boolean same = true;
        for (int i = 1; i < writes; i++) {
            same &= Arrays.equals(device.writes.get(i), frame(90));
            long gap = gapMs(device, i - 1, i);
            check(gap >= 380 && gap < 800, "a refresh follows the previous write by 400 ms: " + gap + " ms");
        }
        check(same, "every refresh writes the frame written last");
        check(results.has(0, UsbBatch.STATUS_OK), "a refresh reports its result as an internal write");

        // A newer frame is written at once and moves the schedule: the next refresh writes it 400 ms later.
        int before = device.writes.size();
        check(worker.submit(2, frame(91)), "a newer frame is accepted");
        await(() -> device.writes.size() > before && Arrays.equals(device.last(), frame(91)), "the newer frame is written");
        int newer = device.writes.size() - 1;
        await(() -> device.writes.size() > newer + 1, "the newer frame is refreshed");
        check(Arrays.equals(device.writes.get(newer + 1), frame(91)), "the refresh writes the newer frame");
        long gap = gapMs(device, newer, newer + 1);
        check(gap >= 380 && gap < 800, "the newer frame moved the refresh schedule: " + gap + " ms");
        worker.stop();

        // A failed refresh is retried on the backoff like any frame, and the refresh resumes after the retry.
        Device failing = new Device();
        Results failed = new Results();
        UsbOutputWorker retrying = refreshing(failing, failed, 0, 400);
        retrying.submit(1, frame(92));
        await(() -> failing.writes.size() == 1, "the lit frame is written");
        failing.failNext = 1;
        await(() -> failed.has(0, UsbBatch.STATUS_FAILED), "a refresh fails");
        await(() -> failing.writes.size() >= 3, "the retried refresh succeeds and the refresh continues");
        check(Arrays.equals(failing.last(), frame(92)) && failing.rearms >= 1, "the retry re-arms and keeps the frame");
        retrying.stop();

        // Without a refresh interval an unchanged frame is written once, as before.
        Device once = new Device();
        UsbOutputWorker plain = refreshing(once, new Results(), 0, 0);
        plain.submit(1, frame(93));
        await(() -> once.writes.size() == 1, "the lit frame is written");
        Thread.sleep(600);
        check(once.writes.size() == 1, "a channel without a refresh interval writes an unchanged frame once");
        plain.stop();
    }

    private static void refreshNeverStartsOnIdleHandle() throws Exception {
        // A new handle that never showed a lit frame is never written by the refresh: neither an idle handle nor one
        // that only received the game's dark frame.
        Device idle = new Device();
        UsbOutputWorker untouched = refreshing(idle, new Results(), 0, 400);
        Thread.sleep(900);
        check(idle.attempts == 0, "an idle handle receives no refresh write");
        untouched.stop();

        Device dark = new Device();
        UsbOutputWorker darkOnly = refreshing(dark, new Results(), 0, 400);
        check(darkOnly.submit(1, frame(0)), "the game's dark frame is accepted");
        await(() -> dark.writes.size() == 1, "the dark frame is written");
        Thread.sleep(900);
        check(dark.attempts == 1 && !darkOnly.lit(), "a never-lit handle's dark frame is written once");
        darkOnly.stop();

        // Once lit, the game's later dark frame is kept too, so the controller never falls back to its idle lights.
        Device lit = new Device();
        UsbOutputWorker litFirst = refreshing(lit, new Results(), 0, 400);
        litFirst.submit(1, frame(94));
        await(() -> lit.writes.size() == 1, "the lit frame is written");
        litFirst.submit(2, frame(0));
        await(() -> lit.writes.size() == 2, "the game's dark frame is written");
        await(() -> lit.writes.size() >= 3, "the game's dark frame is refreshed after a lit frame");
        check(Arrays.equals(lit.last(), frame(0)) && lastWrite(lit, frame(94)) == 0, "the lit frame never returns");
        litFirst.stop();
    }

    private static void terminalStepsEndRefresh() throws Exception {
        // A pause or close darkens at once and ends the refresh: no frame is written after the blackout.
        Device device = new Device();
        Results results = new Results();
        UsbOutputWorker worker = refreshing(device, results, 0, 400);
        worker.submit(1, frame(95));
        await(() -> device.writes.size() >= 2, "the lit frame is refreshed");
        check(worker.terminate(false, 2000), "the pause finishes");
        int paused = device.writes.size();
        check(Arrays.equals(device.last(), frame(0)) && worker.suspended(), "the pause writes the blackout");
        Thread.sleep(900);
        check(device.writes.size() == paused, "no refresh is written after the pause: " + device.writes.size());

        // A resume shows the desired frame again, and the refresh starts over from it.
        worker.resume();
        await(() -> Arrays.equals(device.last(), frame(95)), "the resume shows the lit frame");
        int resumed = device.writes.size();
        await(() -> device.writes.size() > resumed, "the resumed frame is refreshed");
        check(Arrays.equals(device.last(), frame(95)), "the refresh writes the resumed frame");

        // A close requested right before a refresh is due darkens the lamps, and its blackout stays the last write.
        Thread.sleep(390);
        check(worker.terminate(true, 2000), "the close finishes");
        int closed = device.writes.size();
        check(Arrays.equals(device.last(), frame(0)), "the close writes the blackout last");
        Thread.sleep(900);
        check(device.writes.size() == closed, "no refresh is written after the close");
        worker.stop();

        // A refresh write that is in flight when the pause is requested finishes first; the blackout follows it and
        // nothing is written after the blackout.
        Device gated = new Device();
        UsbOutputWorker inFlight = refreshing(gated, new Results(), 0, 400);
        inFlight.submit(1, frame(96));
        await(() -> gated.writes.size() == 1, "the lit frame is written");
        gated.gate = new CountDownLatch(1);
        await(() -> gated.attempts == 2, "a refresh write is in flight");
        Thread pauser = new Thread(() -> inFlight.terminate(false, 3000));
        pauser.start();
        Thread.sleep(30);
        CountDownLatch release = gated.gate;
        gated.gate = null;
        release.countDown();
        pauser.join(3000);
        int writes = gated.writes.size();
        check(writes == 3 && Arrays.equals(gated.last(), frame(0)), "the blackout follows the refresh in flight");
        Thread.sleep(900);
        check(gated.writes.size() == writes, "no refresh is written after the blackout");
        inFlight.stop();
    }

    private static void refreshNeverWritesExpiredFrame() throws Exception {
        // With a frame lifetime the refresh keeps the frame only until it expires; then the lamps are darkened and the
        // expired frame is never written again.
        Device device = new Device();
        UsbOutputWorker worker = refreshing(device, new Results(), 1000, 400);
        long started = System.nanoTime();
        worker.submit(1, frame(97));
        await(() -> Arrays.equals(device.last(), frame(0)), "the unrenewed frame is darkened");
        long elapsed = (System.nanoTime() - started) / 1_000_000L;
        int darkened = device.writes.size();
        check(elapsed >= 950 && firstWrite(device, frame(0)) == darkened - 1, "the frame expired after its lifetime");
        check(darkened >= 2, "the frame was refreshed within its lifetime: " + darkened);
        Thread.sleep(900);
        check(device.writes.size() == darkened, "no refresh is written after the expiry");
        worker.stop();
    }

    private static void resumeKeepsGameDarkRefreshed() throws Exception {
        // Codex round 12 case: lit, then the game's explicit dark frame, then pause and resume on the same handle. The
        // resume writes the game's dark frame again and refreshes it every 400 ms, so the controller never falls back
        // to its own idle lights.
        Device device = new Device();
        UsbOutputWorker worker = refreshing(device, new Results(), 0, 400);
        check(worker.submit(1, frame(90)), "a lit frame is accepted");
        await(() -> device.writes.size() == 1, "the lit frame is written");
        check(worker.submit(2, frame(0)), "the game's dark frame is accepted");
        await(() -> device.writes.size() == 2, "the game's dark frame is written");
        check(worker.terminate(false, 2000) && worker.suspended(), "the pause finishes");
        int paused = device.writes.size();
        worker.resume();
        Thread.sleep(1250);
        int resumed = device.writes.size() - paused;
        check(resumed >= 3 && resumed <= 5, "the resume writes the game's dark frame and refreshes it: " + resumed);
        boolean dark = true;
        for (int i = paused; i < device.writes.size(); i++) {
            dark &= Arrays.equals(device.writes.get(i), frame(0));
        }
        check(dark && lastWrite(device, frame(90)) == 0, "only the game's dark frame is written after the resume");
        worker.stop();

        // A handle that never showed a lit frame is still left alone across a pause and resume.
        Device idle = new Device();
        UsbOutputWorker darkOnly = refreshing(idle, new Results(), 0, 400);
        check(darkOnly.submit(1, frame(0)), "the game's dark frame is accepted");
        await(() -> idle.writes.size() == 1, "the dark frame is written");
        check(darkOnly.terminate(false, 2000), "the pause finishes");
        darkOnly.resume();
        Thread.sleep(900);
        check(idle.attempts == 1, "a never-lit handle is not written after a resume: " + idle.attempts);
        darkOnly.stop();
    }

    private static void terminalDuringRearmDropsLitWrite() throws Exception {
        // Codex round 12 case: a lit frame's write fails and its retry blocks in the re-arm. A pause, then a close,
        // accepted during the re-arm drops the lit retry: the blackout is the only write after the request.
        for (boolean close : new boolean[]{false, true}) {
            Device device = new Device();
            device.failNext = 1;
            device.rearmDelayMs = 400;
            Results results = new Results();
            UsbOutputWorker worker = refreshing(device, results, 0, 400);
            check(worker.submit(1, frame(90)), "a lit frame is accepted");
            await(() -> results.has(1, UsbBatch.STATUS_FAILED), "its first write fails");
            await(() -> device.rearms == 1, "its retry blocks in the re-arm");
            check(device.writes.isEmpty(), "nothing is written before the terminal request");
            check(worker.terminate(close, 3000), (close ? "the close" : "the pause") + " finishes");
            check(device.writes.size() == 1 && Arrays.equals(device.writes.get(0), frame(0)),
                    "the blackout is the only write after the " + (close ? "close" : "pause") + ": "
                            + device.writes.size());
            check(firstWrite(device, frame(90)) < 0 && results.has(1, UsbBatch.STATUS_SUPERSEDED),
                    "the lit retry is dropped unwritten");
            Thread.sleep(500);
            check(device.writes.size() == 1, "nothing is written after the blackout");
            worker.stop();
        }
    }

    private static void darkRefreshEndsAtExpiry() throws Exception {
        // Codex round 12 case: on a channel with a frame lifetime, the game's dark frame after a lit one is refreshed
        // only until its lifetime ends; a renewal resumes the refresh.
        Device device = new Device();
        UsbOutputWorker worker = refreshing(device, new Results(), 1000, 400);
        long started = System.nanoTime();
        check(worker.submit(1, frame(90)), "a lit frame is accepted");
        await(() -> device.writes.size() == 1, "the lit frame is written");
        check(worker.submit(2, frame(0)), "the game's dark frame is accepted");
        await(() -> device.writes.size() == 2, "the game's dark frame is written");
        sleepUntil(started, 1300);
        int expired = device.writes.size();
        check(expired >= 3, "the dark frame is refreshed within its lifetime: " + expired);
        Thread.sleep(1200);
        check(device.writes.size() == expired, "no dark refresh is written after the expiry: "
                + (device.writes.size() - expired));
        check(worker.renew(0), "the game renews its dark frame");
        await(() -> device.writes.size() > expired, "the renewed dark frame is refreshed again");
        check(Arrays.equals(device.last(), frame(0)) && lastWrite(device, frame(90)) == 0, "only dark is refreshed");
        worker.stop();
    }

    private static void darkRefreshRetryEndsAtExpiry() throws Exception {
        // Codex final audit case N1: a 600 ms lifetime, a 150 ms refresh and a 900 ms retry delay. After the game's
        // dark frame was written, its next refresh fails; the retry is due after the dark frame's lifetime ended
        // without renewal, so it is dropped unwritten instead of writing dark 900 ms later.
        Device device = new Device();
        Results results = new Results();
        UsbOutputWorker worker = new UsbOutputWorker("dao", UsbOutputWorker.LATEST_FRAME, device, results, null, 900,
                4000, blackout(), blackout(), 600, 150);
        check(worker.submit(1, frame(90)), "a lit frame is accepted");
        await(() -> device.writes.size() == 1, "the lit frame is written");
        long submitted = System.nanoTime();
        check(worker.submit(2, frame(0)), "the game's dark frame is accepted");
        await(() -> device.writes.size() == 2, "the game's dark frame is written");
        device.failNext = 1;
        // The attempt is counted before its failure is reported, so the report itself is awaited.
        await(() -> results.has(0, UsbBatch.STATUS_FAILED), "the next dark refresh is attempted and fails");
        check(device.attempts == 3 && device.writes.size() == 2, "the dark refresh failed");
        sleepUntil(submitted, 1500);
        check(device.attempts == 3 && device.writes.size() == 2,
                "no dark write follows the lifetime's end, also not the failed refresh's retry: " + device.attempts);
        check(results.has(0, UsbBatch.STATUS_SUPERSEDED) && !worker.lit(), "the expired retry is dropped; lamps stay dark");
        worker.stop();

        // A blackout that darkens a lit frame whose lifetime ended is mandatory: its failed write is still retried.
        Device lit = new Device();
        UsbOutputWorker darkening = new UsbOutputWorker("dao", UsbOutputWorker.LATEST_FRAME, lit, new Results(), null,
                900, 4000, blackout(), blackout(), 600, 0);
        check(darkening.submit(1, frame(91)), "a lit frame is accepted");
        await(() -> lit.writes.size() == 1, "the lit frame is written");
        lit.failNext = 1;
        await(() -> lit.attempts == 2, "the expiry blackout is attempted and fails");
        check(darkening.lit(), "the lamps may still be lit");
        await(() -> lit.writes.size() == 2, "the blackout is retried after the lifetime ended");
        check(Arrays.equals(lit.last(), frame(0)) && !darkening.lit(), "the retried blackout darkens the lamps");
        darkening.stop();
    }

    private static void darkRefreshRearmEndsAtExpiry() throws Exception {
        // Codex final sign-off case N1: a 600 ms lifetime, a 150 ms refresh, a 100 ms retry and a 600 ms blocking
        // re-arm. The refresh of the game's dark frame fails at 150 ms; its retry starts at 250 ms, before the expiry,
        // but the re-arm ends at about 850 ms, after it. Without a renewal that already-applied dark frame is dropped
        // unwritten instead of being written again at 859 ms.
        Device device = new Device();
        Results results = new Results();
        UsbOutputWorker worker = new UsbOutputWorker("dao", UsbOutputWorker.LATEST_FRAME, device, results, null, 100,
                4000, blackout(), blackout(), 600, 150);
        check(worker.submit(1, frame(90)), "a lit frame is accepted");
        await(() -> device.writes.size() == 1, "the lit frame is written");
        device.rearmDelayMs = 600;
        long submitted = System.nanoTime();
        check(worker.submit(2, frame(0)), "the game's dark frame is accepted");
        await(() -> device.writes.size() == 2, "the game's dark frame is written");
        check(!worker.lit(), "the lamps are dark");
        device.failNext = 1;
        // The attempt is counted before its failure is reported, so the report itself is awaited.
        await(() -> results.has(0, UsbBatch.STATUS_FAILED), "the next dark refresh is attempted and fails");
        check(device.attempts == 3 && device.writes.size() == 2, "the dark refresh failed");
        await(() -> device.rearms == 1, "the retry starts its re-arm");
        long retriedAt = (System.nanoTime() - submitted) / 1_000_000L;
        check(retriedAt < 600, "the retry started before the expiry: " + retriedAt + " ms");
        await(() -> results.has(0, UsbBatch.STATUS_SUPERSEDED), "the re-armed dark refresh is settled");
        long settledAt = (System.nanoTime() - submitted) / 1_000_000L;
        check(settledAt >= 600, "the re-arm ended after the expiry: " + settledAt + " ms");
        sleepUntil(submitted, 1500);
        check(device.attempts == 3 && device.writes.size() == 2,
                "the already-applied dark frame is not written again after the re-arm: " + device.attempts);
        check(device.rearms == 1 && !worker.lit(), "nothing else is attempted; the lamps stay dark");
        worker.stop();

        // A blackout after a lit frame is mandatory: its failed write is retried, and written also when the re-arm
        // ends after the dark frame's lifetime, because the lamps may still be lit.
        Device lamps = new Device();
        UsbOutputWorker darkening = new UsbOutputWorker("dao", UsbOutputWorker.LATEST_FRAME, lamps, new Results(), null,
                100, 4000, blackout(), blackout(), 600, 150);
        check(darkening.submit(1, frame(91)), "a lit frame is accepted");
        await(() -> lamps.writes.size() == 1, "the lit frame is written");
        lamps.rearmDelayMs = 600;
        lamps.failNext = 1;
        long darkened = System.nanoTime();
        check(darkening.submit(2, frame(0)), "the game's dark frame is accepted");
        await(() -> lamps.attempts == 2, "the blackout is attempted and fails");
        check(darkening.lit(), "the lamps may still be lit");
        await(() -> lamps.writes.size() == 2, "the blackout is retried after the re-arm");
        long blackoutAt = (lamps.writtenAt.get(1) - darkened) / 1_000_000L;
        check(Arrays.equals(lamps.last(), frame(0)) && blackoutAt >= 600 && !darkening.lit(),
                "the mandatory blackout is written after the lifetime ended: " + blackoutAt + " ms");
        check(lamps.rearms == 1, "the blackout re-armed the output once");
        darkening.stop();
    }
}
