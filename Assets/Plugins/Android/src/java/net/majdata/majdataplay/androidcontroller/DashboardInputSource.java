package net.majdata.majdataplay.androidcontroller;

/** The controller state the phone dashboard observes. Implementations never consume input edges queued for Unity. */
interface DashboardInputSource {
    /**
     * Observes held buttons, held physical touch, the neutral-gate flag and connection flags.
     *
     * @param now The current uptime in milliseconds.
     * @return Four values: held buttons (ring bits 0 to 7, P1 at bit 8), held touch, 1 while input is gated, and
     *         connection flags (1 touch, 2 buttons).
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

    /**
     * Tells the source whether the external dashboard is shown, so it accepts diagnostics only for that dashboard.
     *
     * @param active Whether the dashboard is shown; false clears the diagnostics.
     */
    default void dashboardActive(boolean active) {
    }
}
