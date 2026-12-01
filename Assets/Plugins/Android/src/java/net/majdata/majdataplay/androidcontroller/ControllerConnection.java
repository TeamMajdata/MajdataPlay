package net.majdata.majdataplay.androidcontroller;

/** The open transports of one controller binding. Closing releases every handle the connection opened. */
abstract class ControllerConnection {
    /**
     * Returns whether this connection reports touch input.
     *
     * @return True when a touch stream is open.
     */
    abstract boolean touchStream();

    /**
     * Returns whether this connection reports button input through a USB stream.
     *
     * @return True when a button stream is open.
     */
    abstract boolean buttonStream();

    /**
     * Returns whether buttons arrive as Android key events from the controller's keyboard interface.
     *
     * @return True in keyboard button mode.
     */
    boolean keyboardButtons() {
        return false;
    }

    /**
     * Submits one lighting frame for protocols implemented in Java. An accepted frame is shown for a limited time, so
     * Unity resubmits its current frame periodically.
     *
     * @param rgb Eight ring colors followed by the cabinet light, packed as {@code 0xRRGGBB}.
     * @return True when an open lighting channel accepted the frame; false without one or while it connects.
     */
    boolean lights(int[] rgb) {
        return false;
    }

    /**
     * Sends one raw HID output report encoded in Unity.
     *
     * @param report The full report, starting with its report ID (zero for an unnumbered report).
     * @return True when the report was queued.
     */
    boolean hidOutput(byte[] report) {
        return false;
    }

    /**
     * Returns whether lighting output is delivered.
     *
     * @return True while a lighting transport runs without failure.
     */
    boolean lightsConnected() {
        return false;
    }

    /**
     * Returns whether lighting output failed; input keeps running.
     *
     * @return True while lighting waits for a reconnect.
     */
    boolean lightsFailed() {
        return false;
    }

    /**
     * Tells the connection whether the Activity is in the foreground; background lighting is blanked.
     *
     * @param foreground Whether the Activity is resumed.
     */
    void foreground(boolean foreground) {
    }

    /** Releases every handle this connection opened. Idempotent; never called on the UI thread. */
    abstract void close();
}
