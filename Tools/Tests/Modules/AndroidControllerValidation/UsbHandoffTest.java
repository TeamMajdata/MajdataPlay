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
 * released every handle, however long that teardown takes, while a parked claim ends with its own binding.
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
        final List<String> records = Collections.synchronizedList(new ArrayList<>());
        volatile boolean bindingReleased;
        volatile CountDownLatch opening;
        volatile CountDownLatch openGate;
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

        /** Starts the host's teardown of the binding: released at once, retired on the I/O thread later. */
        void beginTeardown() {
            bindingReleased = true;
        }
    }

    public static void main(String[] args) throws Exception {
        reopenAfterTeardown();
        reopenDuringTeardown();
        resumeAfterTeardown();
        replacementWaitsForRelease();
        parkedClaimEndsWithItsBinding();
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
}
