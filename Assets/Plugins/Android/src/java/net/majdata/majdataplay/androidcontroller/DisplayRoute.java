package net.majdata.majdataplay.androidcontroller;

import android.view.Surface;
import android.view.SurfaceView;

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

    /**
     * Returns the owning player's phone {@link SurfaceView}, which receives the game while the phone owns it.
     *
     * @return The view, or null when the player has none.
     */
    SurfaceView phoneSurfaceView();

    /**
     * Returns whether the owning player's preserved phone content can be removed, see {@link PhoneContentReveal}. An
     * external surface is only used when it can, since the phone would otherwise keep an old picture on return.
     *
     * @return True when the removal is available.
     */
    boolean canRevealPhoneContent();

    /**
     * Removes the preserved phone content of the owning player, see {@link PhoneContentReveal}.
     *
     * @return Null when the player accepted the removal, otherwise why it failed.
     */
    String revealPhoneContent();
}
