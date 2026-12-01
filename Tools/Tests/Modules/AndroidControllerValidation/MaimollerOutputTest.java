package net.majdata.majdataplay.androidcontroller;

import java.util.Arrays;
import java.util.function.BooleanSupplier;

/**
 * Checks the Maimoller LED output channel: a report is kept until it was written, a failed write is retried with the
 * newest report on the channel's own backoff without closing input, and closing writes a pending final blackout before
 * the HID handle closes.
 */
public final class MaimollerOutputTest {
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
            Thread.sleep(5);
        }
        check(condition.getAsBoolean(), message);
    }

    /** Returns a Unity-encoded report whose first payload byte identifies it. */
    private static byte[] frame(int marker) {
        byte[] report = new byte[26];
        report[1] = (byte) marker;
        return report;
    }

    /** Returns the report the connection writes for {@link #frame(int)}: report ID 1 and a 25-byte payload. */
    private static byte[] wire(int marker) {
        return MaimollerProfile.sizeOutput(frame(marker), 1, 25);
    }

    public static void main(String[] args) throws Exception {
        // A device without an LED output report accepts nothing, so Unity keeps its frame pending.
        UsbIo.Hid silent = new UsbIo.Hid();
        MaimollerProfile.Connection none = new MaimollerProfile.Connection(silent, true, -1, 0);
        check(!none.hidOutput(frame(1)), "no LED output report: the frame is rejected");
        none.close();

        // A healthy write is delivered once.
        UsbIo.Hid hid = new UsbIo.Hid();
        MaimollerProfile.Connection connection = new MaimollerProfile.Connection(hid, true, 1, 25);
        check(connection.hidOutput(frame(10)), "a frame is accepted");
        await(() -> Arrays.equals(hid.last, wire(10)), "the frame is written with the descriptor's report ID");
        check(connection.lightsConnected() && !connection.lightsFailed(), "delivered output reports a connected channel");

        // A failed write keeps the newest frame and retries it on the backoff, re-arming the output channel.
        hid.fail = true;
        int before = hid.attempts.get();
        check(connection.hidOutput(frame(11)), "a frame is accepted while the write will fail");
        await(() -> hid.attempts.get() > before && connection.lightsFailed(), "the failed write is reported");
        int failedAttempts = hid.attempts.get();
        check(connection.hidOutput(frame(12)), "a newer frame replaces the retained one");
        Thread.sleep(MaimollerProfile.Connection.FIRST_OUTPUT_RETRY_MS / 3);
        check(hid.attempts.get() == failedAttempts, "a newer frame waits for the backoff instead of retrying at once");
        check(!hid.closed, "a failed LED write never closes input");
        hid.fail = false;
        await(() -> Arrays.equals(hid.last, wire(12)), "the retry delivers the newest frame, not the failed one");
        check(hid.resets > 0, "the retry re-armed the output channel");
        check(connection.lightsConnected() && !connection.lightsFailed(), "the channel recovered");

        // Closing writes the pending blackout first, then closes the handle.
        check(connection.hidOutput(frame(0)), "the final blackout is accepted");
        connection.close();
        check(Arrays.equals(hid.last, wire(0)), "the final blackout was written before the handle closed");
        check(hid.closed, "closing closes the HID handle");
        check(!connection.hidOutput(frame(13)), "a closed connection accepts no frame");

        // Closing during a backoff still writes the pending blackout at once.
        UsbIo.Hid flaky = new UsbIo.Hid();
        MaimollerProfile.Connection retrying = new MaimollerProfile.Connection(flaky, false, 0, 30);
        flaky.fail = true;
        retrying.hidOutput(frame(20));
        await(() -> retrying.lightsFailed(), "the write failed and a retry waits");
        flaky.fail = false;
        retrying.hidOutput(frame(0));
        long started = System.nanoTime();
        retrying.close();
        check(Arrays.equals(flaky.last, MaimollerProfile.sizeOutput(frame(0), 0, 30)),
                "the blackout pending during a backoff is written on close");
        check(System.nanoTime() - started < 900_000_000L && flaky.closed, "closing does not wait for the backoff");
        // Review case M3: the Activity is torn down after a lit frame without Unity's blackout. Closing writes one
        // blackout with the descriptor's report ID and length before the handle closes.
        UsbIo.Hid torn = new UsbIo.Hid();
        MaimollerProfile.Connection lit = new MaimollerProfile.Connection(torn, true, 1, 25);
        check(lit.hidOutput(frame(30)), "a lit frame is accepted");
        await(() -> torn.writes == 1, "the lit frame is written");
        lit.close();
        check(torn.writes == 2 && Arrays.equals(torn.last, wire(0)) && torn.last.length == 26,
                "closing after a lit frame writes exactly one blackout");
        check(torn.closed, "the handle closes after the blackout");

        // A lit frame still pending at close is never shown: only the blackout is written.
        UsbIo.Hid pending = new UsbIo.Hid();
        MaimollerProfile.Connection late = new MaimollerProfile.Connection(pending, false, 0, 30);
        late.hidOutput(frame(40));
        await(() -> pending.writes == 1, "the first lit frame is written");
        pending.fail = true;
        late.hidOutput(frame(41));
        await(() -> late.lightsFailed(), "the second lit frame waits for a retry");
        pending.fail = false;
        late.close();
        check(pending.writes == 2 && Arrays.equals(pending.last, MaimollerProfile.sizeOutput(frame(0), 0, 30)),
                "a lit pending frame is replaced by the blackout");

        // Without a lit frame nothing extra is written.
        UsbIo.Hid dark = new UsbIo.Hid();
        MaimollerProfile.Connection idle = new MaimollerProfile.Connection(dark, true, 1, 25);
        idle.close();
        check(dark.writes == 0 && dark.closed, "closing a dark connection writes nothing");
        System.out.println("PASS: " + checks + " Maimoller output checks");
    }
}
