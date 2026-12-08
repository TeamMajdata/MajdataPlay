package net.majdata.majdataplay.androidcontroller;

import java.util.function.BooleanSupplier;

/**
 * Gives one Back gesture to the dashboard editor while it is open. No Android dependencies.
 *
 * <p>Unity turns predictive Back into a {@code KEYCODE_BACK} down/up pair whose repeat count is already 1, so the
 * press is claimed by state, not by its repeat count. Every later down until the release, such as a held key's
 * repeats, is consumed without firing again; the release fires the dashboard action once unless it was cancelled.
 */
final class DashboardBackKey {
    private boolean pending;

    /**
     * Handles a Back key-down.
     * @param ownsBack Returns whether the dashboard editor currently owns Back; asked only for a new press.
     * @return True when the event is consumed and must not reach the game.
     */
    public boolean down(BooleanSupplier ownsBack) {
        if (pending) return true;
        pending = ownsBack.getAsBoolean();
        return pending;
    }

    /**
     * Handles a Back key-up.
     * @param cancelled Whether the gesture was cancelled, for example an abandoned predictive Back.
     * @param back Runs the dashboard Back action; called at most once per gesture.
     * @return True when the release belongs to a claimed press and is consumed.
     */
    public boolean up(boolean cancelled, Runnable back) {
        if (!pending) return false;
        pending = false;
        if (!cancelled) back.run();
        return true;
    }

    /** Forgets a claimed press, for example when the Activity pauses before its release arrives. */
    public void reset() { pending = false; }

    /** Returns whether a claimed press waits for its release. */
    public boolean pending() { return pending; }
}
