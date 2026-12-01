package net.majdata.majdataplay.androidcontroller;

public final class InputSnapshotTest {
    private static int checks;
    private static void eq(long expected, long actual) {
        checks++; if (expected != actual) throw new AssertionError("expected " + expected + ", got " + actual + " (#" + checks + ")");
    }
    private static InputSnapshot armed() { InputSnapshot s = new InputSnapshot(); s.enabled(true); s.read(0); return s; }
    /** Returns the center press count of a frame read by Unity. */
    private static long centerClicks(long[] frame) {
        return (frame[4] >>> InputSnapshot.CENTER_CLICKS_SHIFT) & InputSnapshot.MAX_CENTER_CLICKS;
    }
    public static void main(String[] args) {
        InputSnapshot s = new InputSnapshot();
        s.keyboard(1, true); eq(0, s.read(0)[0]); // off by default
        s.enabled(true); eq(0, s.read(0)[0]); // enabling a held key must not press a menu
        s.keyboard(0, true); s.keyboard(1, true); eq(1, s.read(1)[0]); eq(0, s.read(2)[2]);
        s.keyboard(0, true); eq(0, s.read(3)[0]);
        s = armed(); s.keyboard(1, true); s.keyboard(0, true);
        eq(0,s.diagnostic(1)[0]); eq(2,s.diagnostic(1)[3]); // monitor must not consume a short input pulse
        long[] f = s.read(1); eq(1, f[0]); eq(1, f[2]); eq(0, s.read(2)[0]); // short pulse exactly once
        s = armed(); s.keyboard(1, true); s.hid(1, 1); s.read(1); s.keyboard(0, false);
        eq(1, s.read(2)[0]); eq(0, s.read(2)[2]); // one source cannot release the other
        s.hid(0, 3); eq(0, s.read(3)[0]);
        // Input Unity decoded from raw HID reports (Maimoller) reaches the diagnostics only, never the game edges.
        s = armed();
        s.decoded(1 | 256, (1L << 16) | (1L << 33));
        long[] decoded = s.diagnostic(1000);
        eq(1 | 256, decoded[0]);
        eq((1L << 16) | (1L << 33), decoded[1]);
        eq(3, decoded[3]);
        eq(1 | 256, s.diagnostic(5000)[0]); // a decoded stream reports changes only, so it never goes stale
        long[] game = s.read(5001);
        eq(0, game[0]);
        eq(0, game[1]);
        eq(0, game[2]);
        eq(0, game[3]);
        s.disconnect();
        eq(0, s.diagnostic(5002)[0]);
        eq(0, s.diagnostic(5002)[3]);
        s.decoded(2, 0);
        s.foreground(false);
        eq(0, s.diagnostic(5003)[0]);
        s = armed(); s.touch(1L << 33, 1); eq(1L << 33, s.read(1)[1]);
        eq(1L<<33,s.diagnostic(2)[1]); eq(1,s.diagnostic(2)[3]);
        eq(1L << 33, s.read(501)[1]); eq(0, s.read(502)[1]); eq(0, s.read(503)[4]); // stale sensor release
        eq(0,s.diagnostic(504)[1]); eq(0,s.diagnostic(504)[3]);
        // Review sequence: press 1 ms, release 2 ms, dashboard read 503 ms, neutral report 504 ms, poll 505 ms.
        s = armed(); s.touch(1, 1); s.touch(0, 2);
        long[] d = s.diagnostic(503); eq(0, d[1]); eq(0, d[2]); eq(0, d[3]); // stale stream observed, not applied
        s.touch(0, 504); f = s.read(505); eq(1, f[1]); eq(1, f[3]); eq(0, s.read(506)[3]); // the edge survives once
        s = armed(); s.hid(1, 1); s.hid(0, 2); s.diagnostic(503); s.hid(0, 504);
        f = s.read(505); eq(1, f[0]); eq(1, f[2]); // same for IO4 buttons
        s = armed(); s.touch(1, 1); s.touch(0, 2);
        for (int t = 3; t < 2000; t += 7) s.diagnostic(t); // repeated dashboard refreshes change nothing
        f = s.read(2000); eq(1, f[3]); // a released press is still delivered after its stream went quiet
        s = armed(); s.touch(1, 1); s.read(1);
        d = s.diagnostic(600); eq(0, d[1]); eq(1, d[2]); // a stale held stream is reported as gated...
        s.touch(1, 601); eq(1, s.read(601)[1]); // ...but only read() expires it; a fresh report still holds
        s = armed(); s.hid(255, 1); s.read(1); eq(0, s.read(502)[0]);
        s = armed(); s.keyboard(256,true); s.keyboard(0,true); eq(256,s.read(1)[0]); eq(0,s.read(2)[0]);
        s = armed(); s.hid(256,1); eq(256,s.read(1)[0]); eq(0,s.read(2)[2]);
        s.panel(true); eq(0,s.read(3)[0]); s.panel(false); eq(0,s.read(4)[0]);
        s.hid(0,5); s.hid(256,6); eq(256,s.read(6)[0]);
        s = armed(); s.hid(0, 1); s.read(1); s.keyboard(1, true); s.keyboard(0, true);
        eq(1, s.read(502)[0]); // expired HID cannot erase a fresh keyboard pulse
        s = armed(); s.touch(1, 0); s.read(0); s.read(501);
        s.touch(1, 502); eq(0, s.read(502)[1]); // stale held reports cannot re-press a menu
        s.touch(0, 503); s.touch(1, 504); eq(1, s.read(504)[1]);
        s = armed(); s.touch(3, 0); s.panel(true); eq(0, s.read(1)[1]);
        s.panel(false); eq(0, s.read(2)[1]); s.touch(0, 3); s.touch(3, 4); eq(3, s.read(4)[1]);
        s.foreground(false); eq(0, s.read(5)[1]); s.foreground(true); eq(0, s.read(6)[1]);
        s.touch(0, 7); s.touch(2, 8); eq(2, s.read(8)[1]);
        s.disconnect(); eq(0, s.read(9)[1]);
        s = armed(); s.touch(1L << 16, 0); eq(1L << 16, s.read(0)[3]);
        s.touch(3L << 16, 1); eq(0, s.read(1)[3]);
        s.touch(1L << 17, 2); eq(0, s.read(2)[3]);
        s.touch(0, 3); s.touch(1L << 17, 4); eq(1L << 17, s.read(4)[3]);
        // Review case M5: the center press count between two reads. C1, release, C2 is two presses of the center,
        // while sliding C1 -> C1+C2 -> C2 is one; the low status bits stay unchanged.
        s = armed(); s.touch(0, 0); s.read(0);
        s.touch(1L << 16, 1); s.touch(0, 2); s.touch(1L << 17, 3);
        s.diagnostic(3); eq(2, centerClicks(s.read(3)));
        s.touch(0, 4); s.read(4);
        s.touch(1L << 16, 5); s.touch(3L << 16, 6); s.touch(1L << 17, 7);
        long[] slide = s.read(7);
        eq(1, centerClicks(slide)); eq(1, slide[4] & 3);
        eq(0, centerClicks(s.read(8))); // read() consumes the count
        s.touch(0, 9); s.touch(1L << 16, 10); s.diagnostic(10); s.diagnostic(11);
        eq(1, centerClicks(s.read(11))); // diagnostic() never consumes it
        s.touch(0, 12);
        for (int i = 0; i < 300; i++) { s.touch(1L << (16 + (i & 1)), 13 + 2 * i); s.touch(0, 14 + 2 * i); }
        long[] burst = s.read(700);
        eq(InputSnapshot.MAX_CENTER_CLICKS, centerClicks(burst)); eq(1, burst[4] & 0xFFFFFF); // saturated
        s.foreground(false); s.touch(1L << 16, 701); eq(0, centerClicks(s.read(701))); // nothing counts in the background
        s = armed(); s.awaitStreams(true, true); s.read(0);
        s.touch(1, 1); eq(0, s.read(1)[1]); // first report held during connection: suppress
        s.touch(0, 2); s.touch(1, 3); eq(0, s.read(3)[1]); // still waiting for HID's initial report
        s.hid(0, 4); s.touch(0, 5); s.touch(1, 6); eq(1, s.read(6)[1]);
        // Review sequence: HID held at 1 ms goes quiet, touch pressed 500 ms, released 501 ms, poll 503 ms.
        s = armed(); s.hid(1, 1); s.touch(1, 500); s.touch(0, 501);
        f = s.read(503); eq(1, f[3]); eq(1, f[1]); eq(0, f[0] & ~1L); // the stale HID cannot erase the touch press
        eq(0, s.read(504)[0]); // and its own held state is released
        s.hid(1, 505); eq(0, s.read(505)[0]); // a stuck HID resuming held cannot press a menu
        s.hid(0, 506); s.hid(1, 507); eq(1, s.read(507)[2]); // after a neutral report it presses again
        // Symmetric: touch held at 1 ms goes quiet, IO4 button pressed 500 ms, released 501 ms, poll 503 ms.
        s = armed(); s.touch(1, 1); s.hid(1, 500); s.hid(0, 501);
        f = s.read(503); eq(1, f[2]); eq(1, f[0]); eq(0, f[1] & ~1L); // the stale touch cannot erase the button press
        eq(0, s.read(504)[1]);
        s.touch(1, 505); eq(0, s.read(505)[1]); s.touch(0, 506); s.touch(1, 507); eq(1, s.read(507)[3]);
        // A held touch keeps holding while only the HID stream goes stale.
        s = armed(); s.hid(2, 1); s.touch(4, 2); s.read(2); s.touch(4, 400);
        f = s.read(503); eq(4, f[1]); eq(0, f[0]);
        // Text focus after an unpolled mapped key-down: no held key, no pulse and no click reach the game.
        s = armed(); s.keyboard(1, true); s.keyboardMuted(0, true);
        f = s.read(1); eq(0, f[0]); eq(0, f[2]);
        s = armed(); s.touch(8, 1); s.hid(2, 1); s.keyboard(1, true); s.keyboardMuted(0, true);
        f = s.read(2); eq(8, f[3]); eq(2, f[2]); eq(2, f[0]); // touch and IO4 presses survive the focus change
        for (int i = 0; i < 34; i++) {
            s = armed(); s.touch(1L << i, 0); s.touch(0, 1); f = s.read(2);
            eq(1L << i, f[1]); eq(1L << i, f[3]); eq(0, s.read(3)[1]);
        }
        for (int i = 0; i < 8; i++) {
            s = armed(); s.keyboard(1 << i, true); f = s.read(0);
            eq(1 << i, f[0]); eq(1 << i, f[2]);
            for (int n = 0; n < 120; n++) { s.keyboard(1 << i, true); eq(0, s.read(n)[2]); }
        }
        // The last two words hold exactly the state held now: a press released before the read is only an edge.
        s = armed(); s.touch(1L << 5, 0); s.touch(0, 1); s.hid(4, 1); s.hid(0, 2); f = s.read(3);
        eq(7, f.length); eq(1L << 5, f[1]); eq(1L << 5, f[3]); eq(0, f[6]); eq(4, f[0]); eq(4, f[2]); eq(0, f[5]);
        s.touch(1L << 6, 4); s.hid(8, 4); f = s.read(5); eq(1L << 6, f[6]); eq(8, f[5]); eq(1L << 6, f[3]);
        f = s.read(6); eq(1L << 6, f[6]); eq(8, f[5]); eq(0, f[3]); eq(0, f[2]); // still held, no new edge
        s.panel(true); f = s.read(7); eq(0, f[5]); eq(0, f[6]); // the gate also clears the held words
        eq(90, DisplayGeometry.angle(false)); eq(270, DisplayGeometry.angle(true));
        // Check all corners and the centre. 4K must fill exactly like 1080p;
        // changing direction must not crop or stretch a circle on a 16:9 monitor.
        for (int[] output : new int[][]{{1920,1080},{3840,2160},{1280,720},{2560,1440}}) {
            int w = output[0], h = output[1];
            for (boolean reverse : new boolean[]{false,true}) {
                float[] m = DisplayGeometry.textureMatrix(w,h,reverse);
                int[][] src = {{0,0},{w,0},{w,h},{0,h},{w/2,h/2}};
                int[][] dst = reverse ? new int[][]{{0,h},{0,0},{w,0},{w,h},{w/2,h/2}}
                        : new int[][]{{w,0},{w,h},{0,h},{0,0},{w/2,h/2}};
                for (int i=0;i<src.length;i++) {
                    eq(dst[i][0], Math.round(m[0]*src[i][0]+m[1]*src[i][1]+m[2]));
                    eq(dst[i][1], Math.round(m[3]*src[i][0]+m[4]*src[i][1]+m[5]));
                }
                float xScale = Math.abs(m[3])*w/DisplayGeometry.BUFFER_WIDTH;
                float yScale = Math.abs(m[1])*h/DisplayGeometry.BUFFER_HEIGHT;
                eq(Math.round(xScale*10000), Math.round(yScale*10000));
            }
        }
        try { DisplayGeometry.textureMatrix(0,1080,false); throw new AssertionError("zero width accepted"); }
        catch (IllegalArgumentException expected) { checks++; }
        System.out.println("InputSnapshot/DisplayGeometry: " + checks + " checks passed");
    }
}
