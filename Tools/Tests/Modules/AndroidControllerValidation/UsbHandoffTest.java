package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.concurrent.atomic.AtomicLong;

/**
 * Checks the session handoff of the generic USB host: a channel of a released binding never opens again, also not
 * from a managed reopen request that passed the host's generation check before the teardown and resumes after it, and
 * a reopen whose transport opened while the teardown began is closed again and reports false; and a replacement
 * binding of another host waits for the device without blocking its I/O thread and opens only after the previous owner
 * released every handle, however long that teardown takes, while a parked claim ends with its own binding. A
 * descriptor probe never opens a device another binding owns and runs once it was released; a replacement paused while
 * parked opens nothing until it resumes; and an exception of the open steps releases the device at once. A paused
 * host's probe never opens a device, also not when a release wakes it, and runs once on the resume; a pause during
 * the blocking recheck of a plan opens no channel and writes nothing until the resume; a probe parked on its
 * device's owner never arms the retry timer, so it never enumerates in a loop; and a resume queued behind a blocked
 * pause and overtaken by a newer pause opens nothing while paused, so the genuine resume opens the channel once. A
 * managed retry of a failed optional CDC setup that arrives after the host paused, before the pause reached the
 * channel, opens no device and sets up no line, and the genuine resume opens the channel once.
 */
public final class UsbHandoffTest {
    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /** A channel with a simulated transport that counts open connections and can block inside its open. */
    private static final class FakeChannel extends UsbChannelLifecycle {
        private static final AtomicLong HANDLES = new AtomicLong(100);

        final AtomicInteger connections = new AtomicInteger();
        final AtomicInteger closeSteps = new AtomicInteger();
        /** Every transport open, like the host's {@code openDevice()} call. */
        final AtomicInteger opens = new AtomicInteger();
        /** Every CDC line setup, which the host runs right after the device opened. */
        final AtomicInteger lineSetups = new AtomicInteger();
        /** Transport opens while the host was paused. */
        final AtomicInteger opensWhilePaused = new AtomicInteger();
        final List<String> records = Collections.synchronizedList(new ArrayList<>());
        volatile boolean bindingReleased;
        volatile CountDownLatch opening;
        volatile CountDownLatch openGate;
        /** Whether the host is resumed with this channel's binding current, as the host's UI thread records it. */
        volatile boolean hostResumed = true;
        /** Counted down when the pause steps start, or null. */
        volatile CountDownLatch pauseStarted;
        /** Blocks the pause steps, like a CDC write that does not complete, until counted down; or null. */
        volatile CountDownLatch pauseGate;
        /** Fails the CDC line setup of the next open after the device opened, like a rejected control transfer. */
        volatile boolean failLineSetup;
        private boolean transportOpen;

        FakeChannel(boolean optional) {
            super(optional);
        }

        @Override
        protected long nextHandle() {
            return HANDLES.incrementAndGet();
        }

        @Override
        protected void addressable(long opened, long retiredHandle) {
        }

        @Override
        protected void openTransport(long opening) throws IOException {
            CountDownLatch started = this.opening;
            if (started != null) {
                started.countDown();
            }
            CountDownLatch gate = openGate;
            if (gate != null) {
                try {
                    gate.await(3, TimeUnit.SECONDS);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }
            opens.incrementAndGet();
            if (!hostResumed) {
                opensWhilePaused.incrementAndGet();
            }
            lineSetups.incrementAndGet();
            if (failLineSetup) {
                failLineSetup = false;
                throw new IOException("the CDC line setup failed");
            }
            transportOpen = true;
            connections.incrementAndGet();
            announce(opening);
        }

        @Override
        protected void closeTransport() {
            if (transportOpen) {
                transportOpen = false;
                connections.decrementAndGet();
            }
        }

        @Override
        protected void record(int kind, long event) {
            records.add(kind + ":" + event);
        }

        @Override
        protected boolean runSteps(boolean close) {
            if (close && transportOpen) {
                closeSteps.incrementAndGet();
            }
            CountDownLatch started = pauseStarted;
            CountDownLatch gate = pauseGate;
            if (!close && gate != null) {
                pauseGate = null;
                if (started != null) {
                    started.countDown();
                }
                try {
                    gate.await(3, TimeUnit.SECONDS);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }
            return true;
        }

        @Override
        protected void writeClosing() {
        }

        @Override
        protected boolean closesOnPause() {
            return true;
        }

        @Override
        protected void resumeOutput() {
        }

        @Override
        protected void openFailed(String context, IOException error) {
        }

        @Override
        protected boolean released() {
            return bindingReleased;
        }

        @Override
        protected boolean resumable() {
            return hostResumed;
        }

        /** Starts the host's teardown of the binding: released at once, retired on the I/O thread later. */
        void beginTeardown() {
            bindingReleased = true;
        }
    }

    /**
     * The host of one binding's open, with a simulated device that counts connections and writes, like the real
     * host's CDC open with its startup bytes.
     */
    private static final class FakeHost implements UsbBindingOpen.Host {
        // Daemon threads, so a failed check ends the test instead of leaving the JVM waiting for the executor.
        final ExecutorService io = Executors.newSingleThreadExecutor(task -> {
            Thread thread = new Thread(task, "fake-host-io");
            thread.setDaemon(true);
            return thread;
        });
        final AtomicInteger connections = new AtomicInteger();
        final AtomicInteger writes = new AtomicInteger();
        final AtomicInteger rechecks = new AtomicInteger();
        final UsbDeviceOwnership ownership;
        final String device;
        final Object owner = new Object();
        volatile boolean current = true;
        volatile boolean resumed = true;
        volatile int status = ControllerStatus.CONNECTING;
        volatile CountDownLatch gate;
        volatile RuntimeException failure;
        volatile boolean openedWhilePaused;
        volatile CountDownLatch rechecking;

        FakeHost(UsbDeviceOwnership ownership, String device) {
            this.ownership = ownership;
            this.device = device;
        }

        @Override
        public boolean current() {
            return current;
        }

        @Override
        public boolean resumed() {
            return resumed;
        }

        @Override
        public void later(Runnable task) {
            io.execute(task);
        }

        @Override
        public boolean revalidate() {
            // Like the host's recheck, which opens the device to read its descriptor and blocks meanwhile.
            rechecks.incrementAndGet();
            CountDownLatch started = rechecking;
            if (started != null) {
                started.countDown();
            }
            CountDownLatch blocked = gate;
            if (blocked != null) {
                try {
                    blocked.await(3, TimeUnit.SECONDS);
                }
                catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }
            RuntimeException error = failure;
            if (error != null) {
                // Such as a permission query that throws while the plan is rechecked.
                throw error;
            }
            return true;
        }

        @Override
        public void open() {
            openedWhilePaused |= !resumed;
            connections.incrementAndGet();
            writes.incrementAndGet();
            status = ControllerStatus.CONNECTED;
        }

        @Override
        public void fail(String message) {
            // Like the host: the binding leaves the connecting state at once and releases its device on the I/O thread
            // once its channels closed.
            current = false;
            status = ControllerStatus.INPUT_ERROR;
            io.execute(() -> ownership.release(device, owner));
        }

        void drain() throws InterruptedException {
            for (int i = 0; i < 2; i++) {
                CountDownLatch done = new CountDownLatch(1);
                io.execute(done::countDown);
                check(done.await(3, TimeUnit.SECONDS), "the I/O thread is free");
            }
        }
    }

    public static void main(String[] args) throws Exception {
        reopenAfterTeardown();
        reopenDuringTeardown();
        resumeAfterTeardown();
        staleResumeStaysPaused();
        pausedRetryOpensNothing();
        replacementWaitsForRelease();
        parkedClaimEndsWithItsBinding();
        probeWaitsForOwner();
        pausedReplacementDefersOpen();
        failedRevalidationReleases();
        pausedProbeWaitsForResume();
        pauseDuringRecheckDefersOpen();
        parkedProbeNeverSpins();
        System.out.println("PASS: " + checks + " USB handoff checks");
    }

    private static void reopenAfterTeardown() throws Exception {
        // Codex case: SUBMIT_OPEN passed the generation check, the host was destroyed and its release finished, then
        // the reopen resumed. It must open nothing and report false.
        FakeChannel channel = new FakeChannel(true);
        channel.open();
        long requested = channel.handle;
        check(channel.connections.get() == 1, "the LED channel is open");
        channel.beginTeardown();
        check(channel.retire(), "the teardown closes the open handle");
        check(channel.connections.get() == 0, "the release finished with no connection");
        int recorded = channel.records.size();
        check(!channel.reopen(requested), "the resumed reopen reports false");
        check(channel.connections.get() == 0 && channel.handle == 0, "and leaves zero open connections");
        check(channel.records.size() == recorded, "nothing of a new handle is announced");

        // A reopen that runs after the teardown began but before the channel is retired leaves the open handle alone,
        // so the teardown still darkens it with its close steps.
        FakeChannel pending = new FakeChannel(true);
        pending.open();
        long open = pending.handle;
        pending.beginTeardown();
        check(!pending.reopen(open), "a reopen during the teardown reports false");
        check(pending.handle == open && pending.connections.get() == 1, "and keeps the handle the teardown closes");
        check(pending.retire() && pending.closeSteps.get() == 1 && pending.connections.get() == 0,
                "the teardown closes it with its close steps");

        // Even without the teardown flag, a retired channel never reopens.
        FakeChannel retired = new FakeChannel(true);
        retired.open();
        long handle = retired.handle;
        retired.retire();
        check(!retired.reopen(handle) && retired.connections.get() == 0, "a retired channel never reopens");
        boolean refused = false;
        try {
            retired.open();
        }
        catch (IOException expected) {
            refused = true;
        }
        check(refused && retired.connections.get() == 0, "nor opens");
    }

    private static void reopenDuringTeardown() throws Exception {
        // The reopen holds the channel lock and is opening its transport when the teardown begins: the teardown waits
        // for the lock, the reopen closes its new transport again and reports false, and nothing stays open.
        FakeChannel channel = new FakeChannel(true);
        channel.open();
        long requested = channel.handle;
        channel.opening = new CountDownLatch(1);
        channel.openGate = new CountDownLatch(1);
        AtomicBoolean reopened = new AtomicBoolean(true);
        Thread reopen = new Thread(() -> reopened.set(channel.reopen(requested)));
        reopen.start();
        check(channel.opening.await(2, TimeUnit.SECONDS), "the reopen is opening its transport");
        channel.beginTeardown();
        AtomicBoolean retired = new AtomicBoolean();
        Thread teardown = new Thread(() -> retired.set(channel.retire()));
        teardown.start();
        Thread.sleep(50);
        check(teardown.isAlive(), "the teardown waits for the reopen under the channel lock");
        channel.openGate.countDown();
        reopen.join(3000);
        teardown.join(3000);
        check(!reopened.get(), "the reopen that raced the teardown reports false");
        check(channel.connections.get() == 0 && channel.handle == 0, "zero connections stay open");
        check(!retired.get(), "the teardown found the raced handle already closed");
        String last = channel.records.get(channel.records.size() - 1);
        check(last.startsWith(UsbBatch.KIND_CLOSED + ":"), "the raced handle is announced closed: " + channel.records);
    }

    private static void resumeAfterTeardown() throws Exception {
        // A resume queued before the teardown never reopens a paused channel afterwards.
        FakeChannel channel = new FakeChannel(true);
        channel.open();
        channel.pause();
        check(channel.connections.get() == 0, "the pause closes the acknowledged handle");
        channel.beginTeardown();
        channel.retire();
        channel.resume();
        check(channel.connections.get() == 0 && channel.handle == 0, "a resume after the teardown opens nothing");

        // Without a teardown the pause and resume reopen the channel.
        FakeChannel live = new FakeChannel(true);
        live.open();
        live.pause();
        live.resume();
        check(live.connections.get() == 1 && live.handle != 0, "a resume reopens a paused channel");
    }

    private static void staleResumeStaysPaused() throws Exception {
        // Codex round 5 case: with a CDC write blocked inside the pause steps, the host goes pause, resume, pause, each
        // queued on its single I/O thread, and then the write is released. The queued resume must open nothing while
        // the host is paused, and the genuine resume afterwards opens the channel exactly once.
        FakeChannel channel = new FakeChannel(true);
        channel.open();
        check(channel.opens.get() == 1 && channel.connections.get() == 1, "the LED channel is open");
        ExecutorService io = Executors.newSingleThreadExecutor(task -> {
            Thread thread = new Thread(task, "UsbHandoffTest-io");
            thread.setDaemon(true);
            return thread;
        });
        CountDownLatch blocked = new CountDownLatch(1);
        CountDownLatch writeReleased = new CountDownLatch(1);
        channel.pauseStarted = blocked;
        channel.pauseGate = writeReleased;
        // Like the host's resume(boolean): the UI thread records its state, then queues the channels' transition.
        channel.hostResumed = false;
        io.execute(channel::pause);
        check(blocked.await(3, TimeUnit.SECONDS), "the pause steps wait for the blocked CDC write");
        channel.hostResumed = true;
        io.execute(channel::resume);
        channel.hostResumed = false;
        io.execute(channel::pause);
        writeReleased.countDown();
        drain(io);
        check(channel.opens.get() == 1 && channel.lineSetups.get() == 1 && channel.opensWhilePaused.get() == 0,
                "the stale resume opens no device and sets up no line while paused: " + channel.opens.get() + " opens");
        check(channel.handle == 0 && channel.connections.get() == 0, "the channel stays closed while paused");
        channel.hostResumed = true;
        io.execute(channel::resume);
        drain(io);
        check(channel.opens.get() == 2 && channel.lineSetups.get() == 2 && channel.opensWhilePaused.get() == 0,
                "the genuine resume opens the channel once: " + channel.opens.get() + " opens");
        check(channel.handle != 0 && channel.connections.get() == 1, "and it stays open");
        io.shutdownNow();
    }

    private static void pausedRetryOpensNothing() throws Exception {
        // Codex round 6 case: an optional CDC setup failed, USB enumeration is blocked, and the host pauses; its UI
        // thread records the pause before the I/O thread pauses the channel. The managed worker's retry of the failed
        // handle then arrives through SUBMIT_OPEN and must open no device and set up no line while paused.
        FakeChannel channel = new FakeChannel(true);
        channel.failLineSetup = true;
        boolean failed = false;
        try {
            channel.open();
        }
        catch (IOException expected) {
            failed = true;
        }
        check(failed && channel.opens.get() == 1 && channel.lineSetups.get() == 1, "the optional CDC setup failed");
        check(channel.handle == 0 && channel.connections.get() == 0, "and left the channel closed");
        String last = channel.records.get(channel.records.size() - 1);
        check(last.startsWith(UsbBatch.KIND_FAILED + ":"), "its failure names the new handle: " + channel.records);
        long requested = Long.parseLong(last.substring(last.indexOf(':') + 1));
        int recorded = channel.records.size();
        channel.hostResumed = false;
        check(!channel.reopen(requested), "the paused host refuses the managed retry");
        check(channel.opens.get() == 1 && channel.lineSetups.get() == 1 && channel.opensWhilePaused.get() == 0,
                "the retry opens no device and sets up no line while paused: " + channel.opens.get() + " opens");
        check(channel.handle == 0 && channel.connections.get() == 0 && channel.records.size() == recorded,
                "and announces nothing");
        // The queued pause reaches the channel, then the genuine resume opens it once.
        channel.pause();
        check(!channel.reopen(requested) && channel.opens.get() == 1, "a retry after the pause still opens nothing");
        channel.hostResumed = true;
        channel.resume();
        check(channel.opens.get() == 2 && channel.lineSetups.get() == 2 && channel.opensWhilePaused.get() == 0,
                "the genuine resume opens the channel once: " + channel.opens.get() + " opens");
        check(channel.handle != 0 && channel.connections.get() == 1, "and it stays open");

        // The same retry while resumed reopens the failed handle at once.
        FakeChannel resumed = new FakeChannel(true);
        resumed.failLineSetup = true;
        try {
            resumed.open();
        }
        catch (IOException expected) {
            // The first setup fails by design.
        }
        String failure = resumed.records.get(resumed.records.size() - 1);
        long retry = Long.parseLong(failure.substring(failure.indexOf(':') + 1));
        check(resumed.reopen(retry) && resumed.opens.get() == 2 && resumed.connections.get() == 1,
                "a resumed host's retry reopens the channel once");
    }

    /**
     * Waits until a single-thread executor ran every task queued so far.
     *
     * @param io The executor.
     * @throws InterruptedException The wait was interrupted.
     */
    private static void drain(ExecutorService io) throws InterruptedException {
        CountDownLatch done = new CountDownLatch(1);
        io.execute(done::countDown);
        check(done.await(5, TimeUnit.SECONDS), "the I/O thread is free");
    }

    private static void replacementWaitsForRelease() throws Exception {
        // Codex case: the previous host's teardown takes longer than five seconds, for example nine 600 ms blackout
        // replies. The replacement binding must not open before it ends, and its I/O thread stays free meanwhile.
        UsbDeviceOwnership ownership = new UsbDeviceOwnership();
        String device = "/dev/bus/usb/001/007";
        Object previous = new Object();
        Object replacement = new Object();
        check(ownership.claim(device, previous, () -> {
        }), "the previous binding owns the device");
        ExecutorService io = Executors.newSingleThreadExecutor();
        AtomicLong openedAt = new AtomicLong();
        AtomicLong releasedAt = new AtomicLong();
        AtomicInteger attempts = new AtomicInteger();
        CountDownLatch opened = new CountDownLatch(1);
        Runnable[] open = new Runnable[1];
        open[0] = () -> {
            attempts.incrementAndGet();
            if (!ownership.claim(device, replacement, () -> io.execute(open[0]))) {
                return;
            }
            openedAt.set(System.nanoTime());
            opened.countDown();
        };
        long started = System.nanoTime();
        io.execute(open[0]);
        Thread.sleep(50);
        check(ownership.parked(device, replacement) && opened.getCount() == 1, "the replacement claim is parked");
        CountDownLatch unrelated = new CountDownLatch(1);
        io.execute(unrelated::countDown);
        check(unrelated.await(200, TimeUnit.MILLISECONDS), "unrelated work of the replacement host still runs");
        Thread teardown = new Thread(() -> {
            try {
                Thread.sleep(5200);
            }
            catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            }
            releasedAt.set(System.nanoTime());
            ownership.release(device, previous);
        });
        teardown.start();
        check(!opened.await(5100, TimeUnit.MILLISECONDS), "nothing opens at five seconds while the teardown runs");
        check(opened.await(3, TimeUnit.SECONDS), "the replacement opens once the previous owner released");
        teardown.join();
        check(openedAt.get() >= releasedAt.get(), "it opens only after the release");
        check(openedAt.get() - started >= 5_200_000_000L, "after the whole teardown of more than five seconds");
        check(attempts.get() == 2 && ownership.owner(device) == replacement, "one parked claim resumed once");
        io.shutdown();
    }

    private static void probeWaitsForOwner() {
        // Codex round 3 case: 1 ms into the previous host's teardown, while its CDC connection is still open, the
        // replacement host enumerates. Its descriptor probe must not open the device and counts no attempt; it probes
        // once the previous binding released the device, holding the device meanwhile.
        UsbDeviceOwnership ownership = new UsbDeviceOwnership();
        UsbDescriptorProbes probes = new UsbDescriptorProbes();
        String device = "/dev/bus/usb/001/009";
        Object previous = new Object();
        Object prober = new Object();
        AtomicInteger opens = new AtomicInteger();
        AtomicInteger enumerations = new AtomicInteger();
        AtomicBoolean heldWhileReading = new AtomicBoolean();
        UsbDeviceDescriptor full = new UsbDeviceDescriptor(device, 0x0CA3, 0x0021, "Rosen", "onii-mai", true,
                Collections.emptyList(), true);
        UsbDescriptorProbes.Describer describer = () -> {
            opens.incrementAndGet();
            heldWhileReading.set(ownership.owner(device) == prober);
            return full;
        };
        check(ownership.claim(device, previous, () -> {
        }), "the previous host's binding owns the device during its teardown");
        check(probes.probe(ownership, device, prober, 9, 1, true, describer, enumerations::incrementAndGet) == null,
                "nothing is published before the first probe");
        check(probes.probe(ownership, device, prober, 9, 2, true, describer, enumerations::incrementAndGet) == null,
                "an enumeration again while the teardown runs publishes nothing either");
        check(opens.get() == 0, "the device is never opened for a probe while another binding owns it");
        check(probes.attempts(9) == 0 && probes.nextRetryDelay(2) == 0, "a deferred probe spends no retry budget");
        check(ownership.parked(device, prober), "the probe waits for the release");
        ownership.release(device, previous);
        check(enumerations.get() == 1, "the release enumerates again once");
        check(probes.probe(ownership, device, prober, 9, 5300, true, describer, enumerations::incrementAndGet) == full,
                "the probe runs once the device is free");
        check(opens.get() == 1 && heldWhileReading.get() && ownership.owner(device) == null,
                "the probe holds the device while it reads and frees it afterwards");
        check(probes.probe(ownership, device, prober, 9, 5400, true, describer, enumerations::incrementAndGet) == full
                && opens.get() == 1, "a complete probe is kept without opening again");

        // A binding that claims while a probe reads waits for it instead of opening the device concurrently.
        UsbDescriptorProbes later = new UsbDescriptorProbes();
        Object binding = new Object();
        AtomicInteger bindingResumed = new AtomicInteger();
        UsbDeviceDescriptor read = later.probe(ownership, device, prober, 10, 0, true, () -> {
            check(!ownership.claim(device, binding, bindingResumed::incrementAndGet), "the binding parks");
            return full;
        }, () -> {
        });
        check(read == full && bindingResumed.get() == 1, "the binding resumes once the probe released the device");
        check(ownership.claim(device, binding, () -> {
        }), "and then owns it");
    }

    private static void pausedReplacementDefersOpen() throws Exception {
        // Codex round 3 case: host A tears down, host B's binding parks, B pauses, then A releases. B must open no
        // connection and write nothing while paused, and open cleanly once it resumes.
        UsbDeviceOwnership ownership = new UsbDeviceOwnership();
        String device = "/dev/bus/usb/001/010";
        Object previous = new Object();
        check(ownership.claim(device, previous, () -> {
        }), "host A's binding owns the device during its teardown");
        FakeHost b = new FakeHost(ownership, device);
        UsbBindingOpen opening = new UsbBindingOpen(ownership, device, b.owner, b);
        b.later(opening::start);
        b.drain();
        check(ownership.parked(device, b.owner) && b.connections.get() == 0, "host B's claim is parked");
        b.resumed = false;
        ownership.release(device, previous);
        b.drain();
        check(b.connections.get() == 0 && b.writes.get() == 0, "a paused host opens and writes nothing on the release");
        check(opening.deferred() && ownership.owner(device) == null, "the open waits for the resume, the device free");
        Thread.sleep(50);
        check(b.connections.get() == 0, "still nothing opens while paused");
        b.resumed = true;
        opening.resume();
        b.drain();
        check(b.connections.get() == 1 && b.writes.get() == 1 && !b.openedWhilePaused, "the resume opens cleanly");
        check(ownership.owner(device) == b.owner && !opening.deferred(), "host B owns the device after the resume");
        opening.resume();
        b.drain();
        check(b.connections.get() == 1, "a second resume opens nothing again");
        b.io.shutdown();
    }

    private static void failedRevalidationReleases() throws Exception {
        // Codex round 3 case: the permission query throws while host B rechecks its plan. B must leave the connecting
        // state and release the device at once, so the replacement parked behind it opens.
        UsbDeviceOwnership ownership = new UsbDeviceOwnership();
        String device = "/dev/bus/usb/001/011";
        FakeHost b = new FakeHost(ownership, device);
        b.gate = new CountDownLatch(1);
        b.failure = new SecurityException("the permission query failed");
        UsbBindingOpen failing = new UsbBindingOpen(ownership, device, b.owner, b);
        b.later(failing::start);
        long end = System.nanoTime() + 3_000_000_000L;
        while (ownership.owner(device) != b.owner && System.nanoTime() < end) {
            Thread.sleep(2);
        }
        check(ownership.owner(device) == b.owner, "host B owns the device while it rechecks its plan");
        FakeHost c = new FakeHost(ownership, device);
        UsbBindingOpen replacement = new UsbBindingOpen(ownership, device, c.owner, c);
        c.later(replacement::start);
        c.drain();
        check(ownership.parked(device, c.owner) && c.connections.get() == 0, "the replacement parks behind host B");
        b.gate.countDown();
        b.drain();
        c.drain();
        check(b.status == ControllerStatus.INPUT_ERROR && b.connections.get() == 0,
                "host B leaves the connecting state with no channel open");
        check(c.connections.get() == 1 && ownership.owner(device) == c.owner,
                "the parked replacement opens without waiting for an explicit destroy");
        b.io.shutdown();
        c.io.shutdown();
    }

    private static void parkedClaimEndsWithItsBinding() {

        // A replacement host destroyed while it waits never opens: its release ends the parked claim.
        UsbDeviceOwnership ownership = new UsbDeviceOwnership();
        String device = "/dev/bus/usb/001/008";
        Object previous = new Object();
        Object abandoned = new Object();
        Object later = new Object();
        AtomicInteger resumed = new AtomicInteger();
        ownership.claim(device, previous, () -> {
        });
        check(!ownership.claim(device, abandoned, resumed::incrementAndGet), "the claim is parked");
        ownership.release(device, abandoned);
        check(!ownership.parked(device, abandoned), "the release of the waiting binding ends its claim");
        ownership.release(device, later);
        check(ownership.owner(device) == previous, "a binding that never owned the device releases nothing");
        ownership.release(device, previous);
        check(resumed.get() == 0 && ownership.owner(device) == null, "the ended claim never resumes");
        check(ownership.claim(device, later, () -> {
        }) && ownership.claim(device, later, () -> {
        }), "a free device is claimed, also again by its owner");
    }

    private static void pausedProbeWaitsForResume() {
        // Codex round 4 case: host B's descriptor probe is parked behind host A's binding, B pauses, then A releases.
        // The release wakes B's probe, which must not open the device while B is paused; B's resume probes it once.
        UsbDeviceOwnership ownership = new UsbDeviceOwnership();
        UsbDescriptorProbes probes = new UsbDescriptorProbes();
        String device = "/dev/bus/usb/001/012";
        Object previous = new Object();
        Object prober = new Object();
        AtomicBoolean resumed = new AtomicBoolean(true);
        AtomicLong clock = new AtomicLong(1);
        AtomicInteger opens = new AtomicInteger();
        AtomicInteger opensWhilePaused = new AtomicInteger();
        AtomicInteger enumerations = new AtomicInteger();
        UsbDeviceDescriptor full = new UsbDeviceDescriptor(device, 0x0CA3, 0x0021, "Rosen", "onii-mai", true,
                Collections.emptyList(), true);
        UsbDescriptorProbes.Describer describer = () -> {
            opens.incrementAndGet();
            if (!resumed.get()) {
                opensWhilePaused.incrementAndGet();
            }
            return full;
        };
        // Like the host's enumeration: every one probes with the host's resumed state at that moment.
        Runnable[] refresh = new Runnable[1];
        refresh[0] = () -> {
            enumerations.incrementAndGet();
            probes.probe(ownership, device, prober, 12, clock.get(), resumed.get(), describer, refresh[0]);
        };
        check(ownership.claim(device, previous, () -> {
        }), "host A's binding owns the device during its teardown");
        refresh[0].run();
        check(ownership.parked(device, prober) && probes.parked(12) && opens.get() == 0,
                "host B's probe is parked behind host A");
        resumed.set(false);
        clock.set(300);
        ownership.release(device, previous);
        check(enumerations.get() == 2, "the release enumerates again once");
        check(opens.get() == 0 && ownership.owner(device) == null,
                "the woken probe never opens the device while host B is paused");
        check(probes.parked(12) && probes.attempts(12) == 0 && probes.nextRetryDelay(300) == 0,
                "the probe waits for the resume, spends no attempt and arms no retry timer");
        refresh[0].run();
        check(opens.get() == 0, "another enumeration while paused, such as a permission reply, opens nothing either");
        resumed.set(true);
        clock.set(5000);
        refresh[0].run();
        check(opens.get() == 1 && opensWhilePaused.get() == 0 && !probes.parked(12),
                "the resume's enumeration probes the device once");
        check(ownership.owner(device) == null, "and frees the device afterwards");
        refresh[0].run();
        check(opens.get() == 1, "the complete probe is kept without opening again");
    }

    private static void pauseDuringRecheckDefersOpen() throws Exception {
        // Codex round 4 case: host B owns the device and its plan recheck blocks while it reads the descriptor when B
        // pauses. B must open no channel and write no startup bytes before it resumes, and then open exactly once.
        UsbDeviceOwnership ownership = new UsbDeviceOwnership();
        String device = "/dev/bus/usb/001/013";
        FakeHost b = new FakeHost(ownership, device);
        b.gate = new CountDownLatch(1);
        b.rechecking = new CountDownLatch(1);
        UsbBindingOpen opening = new UsbBindingOpen(ownership, device, b.owner, b);
        b.later(opening::start);
        check(b.rechecking.await(3, TimeUnit.SECONDS), "host B rechecks its plan");
        check(ownership.owner(device) == b.owner, "while it owns the device");
        b.resumed = false;
        b.gate.countDown();
        b.drain();
        check(b.connections.get() == 0 && b.writes.get() == 0,
                "a pause during the blocking recheck opens no channel and writes no startup bytes");
        check(opening.deferred() && ownership.owner(device) == null, "the open waits for the resume, the device free");
        Thread.sleep(50);
        check(b.connections.get() == 0 && b.writes.get() == 0, "still nothing opens while paused");
        b.gate = null;
        b.resumed = true;
        opening.resume();
        b.drain();
        check(b.rechecks.get() == 2, "the resume rechecks the plan once more");
        check(b.connections.get() == 1 && b.writes.get() == 1 && !b.openedWhilePaused, "and then opens once");
        check(ownership.owner(device) == b.owner && !opening.deferred(), "host B owns the device after the resume");
        opening.resume();
        b.drain();
        check(b.connections.get() == 1 && b.rechecks.get() == 2, "a second resume opens nothing again");
        b.io.shutdown();
    }

    private static void parkedProbeNeverSpins() {
        // Codex round 4 case: a descriptor read is incomplete, then a binding holds the device. The overdue probe
        // must not schedule a 1 ms timer again and again: for one second the host enumerates only on the retry
        // deadlines of another attachment's incomplete probe, which stay untouched, never opens the held device, and
        // probes it once the binding released it.
        UsbDeviceOwnership ownership = new UsbDeviceOwnership();
        UsbDescriptorProbes probes = new UsbDescriptorProbes();
        String held = "/dev/bus/usb/001/014";
        String other = "/dev/bus/usb/001/015";
        Object prober = new Object();
        Object binding = new Object();
        AtomicLong clock = new AtomicLong();
        AtomicInteger heldOpens = new AtomicInteger();
        AtomicInteger otherOpens = new AtomicInteger();
        AtomicInteger enumerations = new AtomicInteger();
        UsbDeviceDescriptor heldPartial = new UsbDeviceDescriptor(held, 0x0CA3, 0x0021, "Rosen", "onii-mai", true,
                Collections.emptyList(), false);
        UsbDeviceDescriptor otherPartial = new UsbDeviceDescriptor(other, 0x0CA3, 0x0021, "Rosen", "onii-mai", true,
                Collections.emptyList(), false);
        Runnable[] refresh = new Runnable[1];
        refresh[0] = () -> {
            enumerations.incrementAndGet();
            probes.probe(ownership, held, prober, 14, clock.get(), true, () -> {
                heldOpens.incrementAndGet();
                return heldPartial;
            }, refresh[0]);
            probes.probe(ownership, other, prober, 15, clock.get(), true, () -> {
                otherOpens.incrementAndGet();
                return otherPartial;
            }, () -> {
            });
        };
        refresh[0].run();
        check(heldOpens.get() == 1 && otherOpens.get() == 1, "both first reads are incomplete");
        check(probes.nextRetryDelay(0) == UsbDescriptorProbes.FIRST_RETRY_MS, "both retry after 250 ms");
        clock.set(10);
        check(ownership.claim(held, binding, () -> {
        }), "a binding holds the device of the first incomplete probe");

        // The host's single probe callback, driven by the retry deadline after each enumeration.
        long timer = UsbDescriptorProbes.FIRST_RETRY_MS;
        int before = enumerations.get();
        while (timer != 0 && timer <= 1250 && enumerations.get() - before <= 50) {
            clock.set(timer);
            refresh[0].run();
            long delay = probes.nextRetryDelay(timer);
            timer = delay > 0 ? timer + delay : 0;
        }
        check(enumerations.get() - before == 2,
                "one second of the overdue held probe enumerates only on the other probe's deadlines: "
                        + (enumerations.get() - before));
        check(heldOpens.get() == 1 && probes.attempts(14) == 1 && probes.parked(14),
                "the held device is never opened and its probe stays parked without spending attempts");
        check(otherOpens.get() == 3 && !probes.parked(15) && probes.nextRetryDelay(1250) == 500,
                "the other attachment keeps its own backoff: 250, 750, then 1750 ms");

        clock.set(1300);
        int beforeRelease = enumerations.get();
        ownership.release(held, binding);
        check(enumerations.get() - beforeRelease == 1, "the release wakes the parked probe with one enumeration");
        check(heldOpens.get() == 2 && probes.attempts(14) == 2 && !probes.parked(14),
                "which probes the released device once");
        check(otherOpens.get() == 3, "without probing the other attachment before its deadline");
        check(probes.nextRetryDelay(1300) == 450, "the woken probe has a deadline again, 1800 ms, after the other one's 1750 ms");
    }
}
