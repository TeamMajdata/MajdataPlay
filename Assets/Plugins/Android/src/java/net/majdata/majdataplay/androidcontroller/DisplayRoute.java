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
     * Returns whether an external surface can be handed over in two phases, see {@link ExternalHandoff}. The public
     * one-step change removes the phone view while Unity may still render into it, so without the two-phase change the
     * game stays on the phone.
     *
     * @return True when {@link #submitSurface}, {@link #commitSurface()} and {@link #rebindPhone} are available.
     */
    boolean canHandOff();

    /**
     * Queues an external surface for the owning player's primary window while its phone view stays attached and its
     * phone surface callbacks stay effective, see {@link PlayerDisplayAccess#submit}.
     *
     * @param surface The external surface.
     * @return True when the owning player queued the change; false while its native player is not initialized yet.
     * @throws IllegalStateException The owning player was replaced or cannot take the change.
     */
    boolean submitSurface(Surface surface);

    /**
     * Commits a submitted external surface: sets the owning player's override and removes its phone view, see
     * {@link PlayerDisplayAccess#commit}.
     *
     * @return Null when committed, otherwise why nothing was changed.
     */
    String commitSurface();

    /**
     * Queues the phone surface for the owning player's primary window, or detaches the window, without touching its
     * phone view; rolls back a submitted surface that was not committed.
     *
     * @param phoneSurface The valid phone surface, or null to detach until the player's own holder callback rebinds it.
     * @return True when the owning player queued the change.
     * @throws IllegalStateException The owning player was replaced or cannot take the change.
     */
    boolean rebindPhone(Surface phoneSurface);

    /**
     * Confirms that the owning player ran the surface change it queued, using the two-stage UnityMain Looper fence of
     * {@link PlayerFence}.
     *
     * @param onConfirmed Runs on the UI thread after the owning player's Looper ran the change; never runs once the
     *                    owning Activity is finishing or destroyed.
     */
    void confirmRoute(Runnable onConfirmed);

    /**
     * Reports that the owning player confirmed a route epoch this controller published, so the stopped sessions of
     * the same Activity, which share that player, release the surfaces Unity left before it, see
     * {@link ExternalDisplayController#routeConfirmedElsewhere(long)}.
     *
     * @param epoch The confirmed epoch.
     */
    void routeApplied(long epoch);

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
