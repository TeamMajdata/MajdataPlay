package net.majdata.majdataplay.androidcontroller;

import android.view.Surface;

/**
 * Moves the owning Activity's Unity player between the phone and an external surface. Implemented by the Activity
 * that owns the controller session; only called on the Android UI thread.
 */
interface DisplayRoute {
    /**
     * Moves Unity's primary output to an external surface, or back to the phone.
     *
     * @param surface The external surface, or null to return to the phone.
     * @return True when the owning player accepted the surface change.
     */
    boolean displaySurface(Surface surface);

    /**
     * Confirms that the owning player ran the surface change it queued, using the two-stage UnityMain Looper fence of
     * {@link PlayerFence}.
     *
     * @param onConfirmed Runs on the UI thread after the owning player's Looper ran the change; never runs once the
     *                    owning Activity is finishing or destroyed.
     */
    void confirmRoute(Runnable onConfirmed);
}
