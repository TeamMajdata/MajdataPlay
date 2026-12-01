package net.majdata.majdataplay.androidcontroller;

import android.hardware.usb.UsbManager;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.Executors;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.TimeUnit;
import java.util.function.BooleanSupplier;

/**
 * Checks that the Oniimai lighting workers keep a steady color while Unity resubmits it every 400 ms, longer than
 * their one-second staleness timeout, and still blank after Unity stops submitting.
 */
public final class LightingHeartbeatTest {
    /** The resubmission interval of Unity's lighting heartbeat, in milliseconds. */
    private static final long HEARTBEAT_MS = 400;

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

    public static void main(String[] args) throws Exception {
        int[] frame = new int[9];
        java.util.Arrays.fill(frame, 0x204080);
        ceiling(frame);
        ring(frame);
        System.out.println("PASS: " + checks + " lighting heartbeat checks");
    }

    /** The IO4 ceiling light keeps a steady heartbeat color past one second. */
    private static void ceiling(int[] frame) throws Exception {
        UsbIo.Hid port = new UsbIo.Hid();
        CeilingOutput output = new CeilingOutput(() -> port);
        ScheduledExecutorService producer = Executors.newSingleThreadScheduledExecutor();
        producer.scheduleAtFixedRate(() -> output.submit(frame), 0, HEARTBEAT_MS, TimeUnit.MILLISECONDS);
        try {
            await(() -> port.rgb == 0x204080, "the steady color reaches the ceiling");
            check(output.ready(), "the ceiling channel accepts frames");
            int writes = port.writes;
            Thread.sleep(1500);
            check(port.rgb == 0x204080 && port.writes == writes, "a steady color resubmitted every 400 ms never goes dark");
            producer.shutdownNow();
            await(() -> port.rgb == 0, "without submissions the ceiling blanks after the timeout");
        }
        finally {
            producer.shutdownNow();
            output.destroy();
        }
    }

    /** The LED board keeps a steady heartbeat color past one second. */
    private static void ring(int[] frame) throws Exception {
        List<byte[]> packets = Collections.synchronizedList(new ArrayList<>());
        UsbIo.Cdc.opened = port -> port.onWrite = encoded -> {
            byte[] packet = LedTest.decode(encoded);
            packets.add(packet);
            if ((packet[3] & 255) != 0x7d) {
                byte[] data = (packet[3] & 255) == 0xf0 ? "15070-04xx".getBytes(StandardCharsets.US_ASCII) : new byte[0];
                port.receive(LedTest.ack(packet[0] & 255, packet[3] & 255, 1, 1, data));
            }
        };
        LedOutput output = new LedOutput(new UsbManager());
        check(!output.ready(), "a stopped LED board accepts no frame");
        ScheduledExecutorService producer = Executors.newSingleThreadScheduledExecutor();
        producer.scheduleAtFixedRate(() -> output.submit(frame), 0, HEARTBEAT_MS, TimeUnit.MILLISECONDS);
        try {
            output.settings(100, 0, false, false);
            output.start(new UsbIo.Port(), 17, 0);
            await(() -> LedOutputTest.rgb(packets, 0) == 0x204080, "the steady color reaches the ring");
            check(output.ready(), "the LED board accepts frames once open");
            Thread.sleep(1500);
            check(LedOutputTest.rgb(packets, 0) == 0x204080, "a steady ring color resubmitted every 400 ms never goes dark");
            producer.shutdownNow();
            await(() -> LedOutputTest.rgb(packets, 0) == 0, "without submissions the ring blanks after the timeout");
        }
        finally {
            producer.shutdownNow();
            output.destroy();
        }
        check(!output.ready(), "a destroyed LED board accepts no frame");
    }
}
