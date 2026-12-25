#nullable enable
using System;

namespace MajdataPlay.Scenes.List
{
    /// <summary>Maintains ListManager's recommendation and inactivity timers across UI hosts.</summary>
    internal static class ListOnlineTiming
    {
        /// <summary>The inactivity interval after which the cabinet returns to Login.</summary>
        private const int MAX_ALLOWED_INACTIVE_TIME_MIN = 5;

        // How often the List checks for recommendation feeds to fetch again (SongStorage refetches those older
        // than 10 minutes), so the server's 30-minute impression window does not lapse while the player browses
        private const float RECOMMEND_REFRESH_CHECK_SEC = 60f;

        /// <summary>Refreshes stale feeds at the selection screen's normal interval.</summary>
        /// <param name="elapsed">The elapsed interval for this selection screen.</param>
        /// <param name="deltaTime">The current unscaled frame duration.</param>
        internal static void RefreshRecommendations(ref float elapsed, float deltaTime)
        {
            if (float.IsFinite(deltaTime) && deltaTime > 0f)
            {
                elapsed += deltaTime;
            }
            if (elapsed >= RECOMMEND_REFRESH_CHECK_SEC)
            {
                elapsed = 0f;
                _ = SongStorage.RefreshStaleRecommendAsync();
            }
        }

        /// <summary>Advances the idle timer while the carousel is stationary.</summary>
        /// <param name="elapsed">Seconds since the last input.</param>
        /// <param name="deltaTime">The current unscaled frame duration.</param>
        /// <param name="online">Whether account sessions are enabled.</param>
        /// <returns>Whether the current player has timed out.</returns>
        internal static bool ShouldLogout(ref float elapsed, float deltaTime, bool online)
        {
            if (float.IsFinite(deltaTime) && deltaTime > 0f)
            {
                elapsed += deltaTime;
            }
            return online && TimeSpan.FromSeconds(elapsed) > TimeSpan.FromMinutes(MAX_ALLOWED_INACTIVE_TIME_MIN);
        }
    }
}
