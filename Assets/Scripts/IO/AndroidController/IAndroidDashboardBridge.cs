#nullable enable
namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// The external display and phone dashboard calls of the Java controller session. The player implementation calls the
    /// generated wrapper of <c>AndroidControllerBridge</c>; tests supply a fake. Every member is called on the Unity main
    /// thread.
    /// </summary>
    internal interface IAndroidDashboardBridge
    {
        /// <summary>Configures external display output.</summary>
        /// <param name="output">Whether the game may render to an attached external display.</param>
        /// <param name="rotationDegrees">The external rotation: 90 or 270.</param>
        /// <param name="frameRate">The game frame rate requested for the external window.</param>
        /// <param name="availability">The renderer availability code, see <see cref="ExternalDisplayAvailability"/>.</param>
        void SetExternalDisplay(bool output, int rotationDegrees, int frameRate, int availability);

        /// <summary>Returns the external display session that owns Unity's output.</summary>
        /// <returns>
        /// The positive session while an external display owns the output, <see cref="ExternalDisplayOwnership.Returning"/>
        /// while the output returns to the phone and the phone surface is not confirmed yet, or zero once the phone owns
        /// the output.
        /// </returns>
        long DisplaySession();

        /// <summary>Returns the external display that waits for Unity's permission to take the output.</summary>
        /// <returns>The candidate identifier, or zero while no display waits.</returns>
        long DisplayPending();

        /// <summary>Allows Java to route Unity's output to a waiting external display; stale identifiers are ignored.</summary>
        /// <param name="candidate">The identifier returned by <see cref="DisplayPending"/>.</param>
        void AuthorizeExternalDisplay(long candidate);

        /// <summary>Returns the epoch of the last surface change Java queued to Unity.</summary>
        /// <returns>The route epoch, or zero before the first change.</returns>
        long DisplayEpoch();

        /// <summary>Reports the settled external render size.</summary>
        /// <param name="session">The external display session the size belongs to.</param>
        /// <param name="width">The render width in pixels.</param>
        /// <param name="height">The render height in pixels.</param>
        void ReportRenderSize(long session, int width, int height);

        /// <summary>Returns the phone's real display size, oriented like the Activity window.</summary>
        /// <returns>The width and height, or null or zeros when unknown.</returns>
        int[]? PhoneDisplaySize();

        /// <summary>Shows the latest game statistics on the dashboard.</summary>
        /// <param name="statsJson">The statistics document.</param>
        void SetStats(string statsJson);

        /// <summary>Shows one dashboard artwork slot.</summary>
        /// <param name="kind">The slot, <see cref="DashboardArtworkQueue.Cover"/> or <see cref="DashboardArtworkQueue.Graph"/>.</param>
        /// <param name="png">The encoded PNG, or an empty array to clear the slot.</param>
        /// <returns>True when a live session took the artwork.</returns>
        bool SetArtwork(int kind, byte[] png);

        /// <summary>Replaces the localized dashboard and status text.</summary>
        /// <param name="languageTag">The BCP 47 language tag used for number and date formatting.</param>
        /// <param name="catalogJson">A JSON object mapping localization keys to resolved strings.</param>
        void SetDashboardText(string languageTag, string catalogJson);

        /// <summary>Loads the saved dashboard layout document.</summary>
        /// <param name="layoutJson">The versioned layout and draft document, or null for the default layout.</param>
        void SetDashboardLayout(string? layoutJson);

        /// <summary>Takes the dashboard layout document changed by the user since the previous call.</summary>
        /// <returns>The changed document, or null when nothing changed.</returns>
        string? TakeDashboardLayoutChange();
    }
}
