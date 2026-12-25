using System;

#nullable enable
namespace MajdataPlay.Timer
{
    /// <summary>Brings the music back to the chart after the audio output stood still.</summary>
    /// <remarks>
    /// The chart follows the wall clock while the output is closed, for example in the background, during a call or while the
    /// device changes. A music stream that waited meanwhile is late by the whole pause, which is far more than
    /// <see cref="AudioLockedGameClock"/> corrects. This class recognizes the pause by the missing heard position.
    /// </remarks>
    internal sealed class MusicRealigner
    {
        /// <summary>The largest difference that the clock catches up on its own; the music is moved only for more.</summary>
        internal const double MaximumCatchUpSeconds = 0.2;

        /// <summary>The shortest time in which the clock removes the difference that is left.</summary>
        private const double CatchUpSeconds = 2.0;

        /// <summary>The progress behind a requested position that proves the moved music is heard, beyond any rounding.</summary>
        private const double ProgressSeconds = 0.001;

        /// <summary>Whether the heard position was missing since the clock last used it.</summary>
        private bool _isReferenceLost;

        /// <summary>The output position the music was moved to, or null when it was not moved in this interruption.</summary>
        private double? _requestedSeconds;

        /// <summary>Decides whether the clock may follow a heard position, and whether the music has to move first.</summary>
        /// <param name="clock">The chart clock, which is advanced to the current time after an interruption.</param>
        /// <param name="wallSeconds">The current wall clock time in seconds.</param>
        /// <param name="heardSeconds">The position being heard in output seconds, or null when it is unknown.</param>
        /// <param name="latencySeconds">The time from mixing a frame until it is heard.</param>
        /// <param name="seekSeconds">Receives the output position to move the music to, or null when it stays where it is.</param>
        /// <returns>True when <paramref name="heardSeconds"/> is known and belongs to the chart's position.</returns>
        internal bool TryUseReference(AudioLockedGameClock clock, double wallSeconds, double? heardSeconds, double latencySeconds,
            out double? seekSeconds)
        {
            seekSeconds = null;
            if (!clock.IsInitialized)
            {
                return heardSeconds.HasValue;
            }
            if (heardSeconds is not double heard)
            {
                _isReferenceLost = true;
                return false;
            }
            if (!_isReferenceLost)
            {
                return true;
            }
            if (heard <= _requestedSeconds + ProgressSeconds)
            {
                return false;
            }

            var gameSeconds = clock.Tick(wallSeconds, 0, false);
            var isOutOfReach = Math.Abs(heard - gameSeconds) > MaximumCatchUpSeconds;
            if (isOutOfReach && _requestedSeconds is null)
            {
                _requestedSeconds = gameSeconds + latencySeconds;
                seekSeconds = _requestedSeconds;
                return false;
            }

            _isReferenceLost = false;
            _requestedSeconds = null;
            clock.Reset(wallSeconds, gameSeconds, heard, CatchUpSeconds);
            return true;
        }
    }
}
