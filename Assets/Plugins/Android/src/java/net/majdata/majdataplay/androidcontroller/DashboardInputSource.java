package net.majdata.majdataplay.androidcontroller;

/** The controller state the phone dashboard observes. Implementations never consume input edges queued for Unity. */
interface DashboardInputSource {
    /**
     * Observes held buttons, held physical touch, the neutral-gate flag and connection flags, as
     * {@link InputSnapshot#diagnostic(long)} does.
     *
     * @param now The current uptime in milliseconds.
     * @return Four values: held buttons, held touch, 1 while input is gated, and connection flags (1 touch, 2 buttons).
     */
    long[] diagnostic(long now);

    /**
     * Returns the controller status code.
     *
     * @return One of the controller codes of {@link ControllerStatus}.
     */
    int status();

    /**
     * Returns whether the lighting transport is running.
     *
     * @return True while lights are delivered to the controller.
     */
    boolean lightsConnected();
}
