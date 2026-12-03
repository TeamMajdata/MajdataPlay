#nullable enable
namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Keeps the dashboard statistics of the current game and retains its final result through the result scenes.
    /// Independent of rendering and USB: leaving a result must reset even with the external display off.
    /// </summary>
    /// <typeparam name="T">The statistics frame type.</typeparam>
    internal sealed class DashboardStatsRetention<T> where T : class
    {
        /// <summary>Records whether the previous advance was in a game scene.</summary>
        private bool _inGame;
        /// <summary>The game instance the retained frame belongs to, or zero.</summary>
        private int _session;

        /// <summary>Gets the latest captured frame, or null when nothing is retained.</summary>
        public T? Frame { get; private set; }
        /// <summary>Gets whether <see cref="Frame"/> is the exact final result.</summary>
        public bool IsFinal { get; private set; }

        /// <summary>Advances the retention state for the current scene.</summary>
        /// <param name="inGame">True while the game scene is active.</param>
        /// <param name="inResult">True while a result scene is active.</param>
        /// <param name="session">The game instance ID, or zero while it is unavailable.</param>
        /// <returns>True when the retained frame was cleared and the dashboard artwork should reset.</returns>
        public bool Advance(bool inGame, bool inResult, int session)
        {
            if (inGame)
            {
                // A scene can reload directly from Game to Game (retry/practice).
                // A zero ID during teardown must not erase the just-completed record.
                var changed = !_inGame || (session != 0 && session != _session);
                if (changed)
                {
                    Clear();
                }
                _inGame = true;
                if (session != 0)
                {
                    _session = session;
                }
                return changed;
            }
            _inGame = false;
            if (inResult && IsFinal)
            {
                return false;
            }
            var hadRecord = Frame is not null || _session != 0;
            Clear();
            return hadRecord;
        }

        /// <summary>Captures a frame unless the final result is already retained.</summary>
        /// <param name="frame">The captured frame.</param>
        /// <param name="final">True when the frame is the exact final result.</param>
        public void Capture(T frame, bool final)
        {
            if (IsFinal)
            {
                // A later sample cannot replace the exact final snapshot.
                return;
            }
            Frame = frame;
            IsFinal = final;
        }

        /// <summary>Clears the retained frame and session.</summary>
        private void Clear()
        {
            Frame = null;
            IsFinal = false;
            _session = 0;
        }
    }
}
