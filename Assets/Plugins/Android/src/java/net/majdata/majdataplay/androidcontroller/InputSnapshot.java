package net.majdata.majdataplay.androidcontroller;

/** USB/UI producers and Unity consumer share one atomic snapshot. No Android dependencies. */
final class InputSnapshot {
    static final long TOUCH_MASK = (1L << 34) - 1;
    /** The physical touch bits of C1 and C2, which form the game's single center sensor. */
    static final long CENTER_MASK = 3L << 16;
    /** The status-word bit at which {@link #read} reports the center presses since the previous read. */
    static final int CENTER_CLICKS_SHIFT = 24;
    /** The largest center press count {@link #read} reports; more presses between two reads saturate. */
    static final int MAX_CENTER_CLICKS = 0xFF;
    /** A stream without a report for longer than this is treated as released. */
    private static final long STALE_MS = 500;
    /** Held masks per source, and button edges queued per source until the next {@link #read}. */
    private int keyboard, hid, pressedKeys, pressedHid;
    private long touch, pressedTouch, touchAt = -1, hidAt = -1;
    private boolean enabled, foreground = true, panel, awaitNeutral = true, keyboardConnected;
    private boolean waitingTouch, waitingHid;
    /**
     * Set when a stream expired while it was held. Its reports count as released until it reports neutral
     * once, so a stuck stream that resumes cannot press a menu; other streams are not affected.
     */
    private boolean touchGated, hidGated;
    /** The buttons Unity decoded from raw HID reports; diagnostics only, never delivered by {@link #read}. */
    private int decodedButtons;
    /** The physical touch Unity decoded from raw HID reports; diagnostics only, never delivered by {@link #read}. */
    private long decodedTouch;
    /** Whether Unity reported decoded input for the current connection. */
    private boolean decodedLive;
    /**
     * The presses of the center sensor queued until the next {@link #read}: each report in which C1 or C2 becomes held
     * while neither was held counts one, so releasing C1 and pressing C2 counts twice while sliding counts once.
     */
    private int centerClicks;

    /**
     * Records the controller state Unity decoded from raw HID reports, so the dashboard diagnostics show it. It never
     * creates edges for {@link #read}: Unity already consumed that input itself.
     *
     * @param buttons The held buttons: bits 0 to 7 are A1 to A8 and bit 8 is P1.
     * @param touch The held physical touch sensors, bits 0 to 33.
     */
    synchronized void decoded(long buttons, long touch) {
        decodedButtons = (int) (buttons & 511);
        decodedTouch = touch & TOUCH_MASK;
        decodedLive = true;
    }

    synchronized void enabled(boolean value) { enabled = value; resetGate(); }
    synchronized void foreground(boolean value) {
        foreground = value;
        resetGate();
        if (!value) {
            // Unity releases decoded input in the background too; show it released until Unity reports again.
            decodedButtons = 0;
            decodedTouch = 0;
        }
    }
    synchronized void panel(boolean value) { panel = value; resetGate(); }
    synchronized void awaitStreams(boolean touch, boolean hid) { waitingTouch = touch; waitingHid = hid; resetGate(); }
    private void resetGate() { pressedKeys = pressedHid = 0; pressedTouch = 0; centerClicks = 0; awaitNeutral = true; }
    private boolean active() { return enabled && foreground && !panel; }
    private void changed(int oldButtons, long oldTouch, boolean fromHid) {
        int buttons = keyboard | hid;
        if (!active()) { resetGate(); return; }
        if (awaitNeutral) {
            if (!waitingTouch && !waitingHid && buttons == 0 && touch == 0) awaitNeutral = false;
            return;
        }
        if (fromHid) pressedHid |= buttons & ~oldButtons;
        else pressedKeys |= buttons & ~oldButtons;
        long risingTouch = touch & ~oldTouch;
        // The game has one center zone: moving a finger from C1 to C2 is not another click.
        if ((oldTouch & CENTER_MASK) != 0) risingTouch &= ~CENTER_MASK;
        else if ((touch & CENTER_MASK) != 0 && centerClicks < MAX_CENTER_CLICKS) centerClicks++;
        pressedTouch |= risingTouch;
    }
    synchronized void keyboard(int mask, boolean connected) {
        int before = keyboard | hid;
        keyboard = mask & 511; keyboardConnected = connected;
        changed(before, touch, false);
    }
    /**
     * Applies the keyboard mask left after a Unity text field took focus, and drops keyboard presses that
     * the game has not polled yet. Touch and IO4 edges stay queued.
     */
    synchronized void keyboardMuted(int mask, boolean connected) {
        keyboard = mask & 511; keyboardConnected = connected; pressedKeys = 0;
    }
    synchronized void hid(int mask, long now) {
        int before = keyboard | hid;
        int value = mask & 511;
        if (hidGated) { if (value == 0) hidGated = false; else value = 0; }
        hid = value; hidAt = now; waitingHid = false; changed(before, touch, true);
    }
    synchronized void touch(long mask, long now) {
        long before = touch;
        long value = mask & TOUCH_MASK;
        if (touchGated) { if (value == 0) touchGated = false; else value = 0; }
        touch = value; touchAt = now; waitingTouch = false; changed(keyboard | hid, before, false);
    }
    synchronized void disconnect() {
        touch = 0; hid = 0; keyboard = 0; touchAt = hidAt = -1; waitingTouch = waitingHid = false;
        touchGated = hidGated = false; resetGate();
        decodedButtons = 0;
        decodedTouch = 0;
        decodedLive = false;
    }
    private static boolean stale(long at, long now) { return at >= 0 && now - at > STALE_MS; }
    /**
     * Drops the held state of a stream that stopped reporting. Only that stream is released and gated; the
     * other streams keep their held state, and every press already queued for the game stays queued.
     */
    private void expire(long now) {
        if (stale(touchAt, now)) {
            if (touch != 0) touchGated = true;
            touch = 0; touchAt = -1;
        }
        if (stale(hidAt, now)) {
            if (hid != 0) hidGated = true;
            hid = 0; hidAt = -1;
        }
    }
    /**
     * held-or-pulse buttons, held-or-pulse raw touch, button edges, touch edges, connection flags, then the buttons
     * and raw touch held right now. The held words never include a pulse, so a press released before this read is
     * only visible through the first four words. Bits {@link #CENTER_CLICKS_SHIFT} and up of the connection flags hold
     * the presses of the center sensor since the previous read, saturated at {@link #MAX_CENTER_CLICKS}; the edge words
     * latch C1 and C2 once each, so they cannot tell a second press of the center apart from the first.
     */
    synchronized long[] read(long now) {
        expire(now);
        if (awaitNeutral && active() && !waitingTouch && !waitingHid && (keyboard | hid) == 0 && touch == 0) awaitNeutral = false;
        boolean send = active() && !awaitNeutral;
        long status = (touchAt >= 0 ? 1 : 0) | (hidAt >= 0 || keyboardConnected ? 2 : 0);
        if (send) status |= (long) centerClicks << CENTER_CLICKS_SHIFT;
        long[] result = {send ? (keyboard | hid | pressedKeys | pressedHid) : 0,
            send ? touch | pressedTouch : 0, send ? pressedKeys | pressedHid : 0, send ? pressedTouch : 0, status,
            send ? keyboard | hid : 0, send ? touch : 0};
        pressedKeys = pressedHid = 0; pressedTouch = 0; centerClicks = 0;
        return result;
    }
    /**
     * Observes held buttons, held raw touch, the neutral-gate flag and connection flags for UI, including the input
     * Unity decoded from raw HID reports. Strictly read-only: it never expires streams or consumes edges queued for
     * {@link #read}.
     */
    synchronized long[] diagnostic(long now) {
        boolean touchStale = stale(touchAt, now), hidStale = stale(hidAt, now);
        long liveTouch = touchStale ? 0 : touch;
        int liveHid = hidStale ? 0 : hid;
        // A stale held stream is gated at the next read; report that without applying it.
        boolean gated = awaitNeutral || touchGated || hidGated || (touchStale && touch != 0) || (hidStale && hid != 0);
        long flags = (touchAt >= 0 && !touchStale ? 1 : 0) | ((hidAt >= 0 && !hidStale) || keyboardConnected ? 2 : 0);
        if (decodedLive) {
            // A decoded stream reports only changes, so its held state never goes stale.
            flags |= 3;
        }
        return new long[]{keyboard | liveHid | decodedButtons, liveTouch | decodedTouch, gated ? 1 : 0, flags};
    }
}
