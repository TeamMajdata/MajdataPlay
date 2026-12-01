package net.majdata.majdataplay.androidcontroller;

import android.os.SystemClock;
import java.util.concurrent.*;
import java.util.function.Supplier;

/** Shares the IO4 input handle; USB output never runs on Unity or the UI thread. */
final class CeilingOutput {
    private final Supplier<UsbIo.Hid> transport;
    private final ScheduledExecutorService worker = Executors.newSingleThreadScheduledExecutor();
    private volatile boolean enabled = true, foreground = true, destroyed;
    private volatile int brightness = 100, state;
    private volatile long sent;
    private volatile Frame latest;
    private UsbIo.Hid current;
    private int last = -1;
    private long retryAt;
    private static final class Frame {
        final int rgb; final long time;
        Frame(int rgb) { this.rgb = rgb; time = SystemClock.uptimeMillis(); }
    }
    CeilingOutput(Supplier<UsbIo.Hid> transport) {
        this.transport = transport;
        worker.scheduleWithFixedDelay(this::poll, 0, 33, TimeUnit.MILLISECONDS);
    }
    void submit(int[] colors) {
        if (colors != null && colors.length == 9) latest = new Frame(LedFrames.ceiling(colors));
    }
    void settings(boolean enabled, int brightness) {
        this.enabled = enabled; this.brightness = Math.max(0, Math.min(100, brightness));
    }
    void foreground(boolean value) { foreground = value; }
    /** Returns the output state: 0 waiting for IO4, 1 idle, 2 following game lighting, 3 output failed. */
    int state() { return state; }

    /**
     * Returns whether the IO4 handle is open and its last ceiling write succeeded, so a submitted frame reaches it.
     *
     * @return True while idle or following game lighting.
     */
    boolean ready() {
        int current = state;
        return current == 1 || current == 2;
    }
    private void poll() {
        if (destroyed) return;
        UsbIo.Hid port = transport.get();
        if (port != current) { current = port; last = -1; retryAt = 0; }
        if (port == null) { state = 0; return; }
        long now = SystemClock.uptimeMillis();
        if (now < retryAt) return;
        int rgb = 0; boolean seen = false;
        if (enabled && foreground) {
            Frame frame = latest;
            if (frame != null && now - frame.time < 1000) { rgb = frame.rgb; seen = true; }
            rgb = LedFrames.scale(rgb, brightness);
        }
        try {
            if (last != rgb) { port.writeCeiling(rgb); last = rgb; sent++; }
            state = seen ? 2 : 1;
        } catch (Exception error) {
            // Output failures must not disconnect buttons/touch or queue old colours.
            state = 3; retryAt = now + 2000; last = -1;
        }
    }
    void destroy() {
        if (destroyed) return;
        destroyed = true;
        worker.execute(() -> {
            UsbIo.Hid port = transport.get();
            if (port != null) try { port.writeCeiling(0); } catch (Exception ignored) {}
        });
        worker.shutdown();
    }
}
