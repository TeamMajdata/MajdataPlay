package net.majdata.majdataplay.androidcontroller;

/** Receives controller input and failures from transport reader threads. Implementations must be thread-safe. */
interface ControllerSink {
    /**
     * Publishes the held physical touch sensors.
     *
     * @param mask Bits 0 to 33: A1 to A8, B1 to B8, C1, C2, D1 to D8 and E1 to E8.
     */
    void touch(long mask);

    /**
     * Publishes the held buttons.
     *
     * @param mask Bits 0 to 7 for A1 to A8 and bit 8 for P1.
     */
    void buttons(int mask);

    /**
     * Publishes one raw HID input report decoded in Unity.
     *
     * @param report The report, starting with its report ID (zero for an unnumbered report).
     * @param length The number of valid bytes.
     */
    void hidReport(byte[] report, int length);

    /**
     * Reports that an input reader failed; the connection's input transports must be reopened.
     *
     * @param message A diagnostic message for the log; never shown to users.
     */
    void inputFailed(String message);
}
