using System;

#nullable enable
namespace MajdataPlay.Timer
{
    /// <summary>Brings the music back to the chart after the audio output or the music stood still.</summary>
    /// <remarks>
    /// The chart follows the wall clock while the output is closed, for example in the background, during a call or while the
    /// device changes. A music stream that waited meanwhile is late by the whole pause, which is far more than
    /// <see cref="AudioLockedGameClock"/> corrects. This class recognizes the pause by the missing heard position. When only the
    /// music stood still, because its decoder got no processor time, it is behind the answer track instead.
    /// </remarks>
    internal sealed class MusicRealigner
    {
        /// <summary>The largest difference that the clock catches up on its own; the music is moved only for more.</summary>
        internal const double MaximumCatchUpSeconds = 0.2;

        /// <summary>The number of times the music is moved for one interruption before the rest is left to the clock.</summary>
        internal const int MaximumSeekCount = 3;

        /// <summary>The largest difference between music and answers that counts as together.</summary>
        internal const double MaximumAnswerLeadSeconds = 0.02;

        /// <summary>The time for which music and answers have to be apart, so that a seek in progress is not mistaken for it.</summary>
        internal const double MinimumApartSeconds = 0.25;

        /// <summary>The shortest time in which the clock removes the difference that is left.</summary>
        private const double CatchUpSeconds = 2.0;

        /// <summary>The progress behind a requested position that proves the moved music is heard, beyond any rounding.</summary>
        private const double ProgressSeconds = 0.001;

        /// <summary>The error of a heard position that is accepted when deciding whether the moved music is heard.</summary>
        private const double ToleranceSeconds = 0.05;

        /// <summary>Whether the clock must not follow the heard position until music and chart are together again.</summary>
        private bool _isReferenceLost;

        /// <summary>Whether the music has to move although the clock could catch up, because the answers are elsewhere.</summary>
        private bool _isApartFromAnswers;

        /// <summary>The wall clock time since which music and answers are apart, or null while they are together.</summary>
        private double? _apartSinceSeconds;

        /// <summary>The output position the music was moved to last, or null when it was not moved in this interruption.</summary>
        private double? _requestedSeconds;

        /// <summary>The wall clock time of the last move.</summary>
        private double _requestedAtSeconds;

        /// <summary>The number of moves in this interruption.</summary>
        private int _seekCount;

        /// <summary>Decides whether the clock may follow a heard position, and whether the music has to move first.</summary>
        /// <param name="clock">The chart clock, which is advanced to the current time after an interruption.</param>
        /// <param name="wallSeconds">The current wall clock time in seconds.</param>
        /// <param name="reference">What the output knows about the music.</param>
        /// <param name="seekSeconds">
        /// Receives the output position to move the music and the answer track to, or null when they stay where they are.
        /// </param>
        /// <returns>True when the heard position is known and belongs to the chart's position.</returns>
        internal bool TryUseReference(AudioLockedGameClock clock, double wallSeconds, in MusicReference reference, out double? seekSeconds)
        {
            seekSeconds = null;
            if (!clock.IsInitialized)
            {
                return reference.HeardSeconds.HasValue;
            }
            if (reference.HeardSeconds is not double heard)
            {
                _isReferenceLost = true;
                _apartSinceSeconds = null;
                return false;
            }
            if (IsMovePending(wallSeconds, heard))
            {
                return false;
            }
            if (IsApartFromAnswers(wallSeconds, reference.AnswerLeadSeconds))
            {
                _isReferenceLost = true;
                _isApartFromAnswers = true;
            }
            if (!_isReferenceLost)
            {
                return true;
            }

            var gameSeconds = clock.Tick(wallSeconds, 0, false);
            var isOutOfReach = Math.Abs(heard - gameSeconds) > MaximumCatchUpSeconds;
            var needsMove = isOutOfReach || _isApartFromAnswers;
            if (needsMove && _seekCount < MaximumSeekCount)
            {
                // Without the latency the music would be late by all of it. The output reports it moments after the position.
                if (reference.LatencySeconds is double latency)
                {
                    _seekCount++;
                    _requestedSeconds = gameSeconds + latency;
                    _requestedAtSeconds = wallSeconds;
                    _isApartFromAnswers = false;
                    _apartSinceSeconds = null;
                    seekSeconds = _requestedSeconds;
                }
                return false;
            }

            _isReferenceLost = false;
            _isApartFromAnswers = false;
            _requestedSeconds = null;
            _seekCount = 0;
            clock.Reset(wallSeconds, gameSeconds, heard, CatchUpSeconds);
            return true;
        }

        /// <summary>Gets whether the music was moved but is still heard at its old position.</summary>
        /// <param name="wallSeconds">The current wall clock time in seconds.</param>
        /// <param name="heardSeconds">The position being heard in output seconds.</param>
        /// <returns>True until a position is heard that the moved music can have reached.</returns>
        private bool IsMovePending(double wallSeconds, double heardSeconds)
        {
            if (_requestedSeconds is not double requested)
            {
                return false;
            }
            var latestSeconds = requested + (wallSeconds - _requestedAtSeconds) + ToleranceSeconds;
            return heardSeconds <= requested + ProgressSeconds || heardSeconds > latestSeconds;
        }

        /// <summary>Gets whether music and answers have been apart for long enough to rule out a seek in progress.</summary>
        /// <param name="wallSeconds">The current wall clock time in seconds.</param>
        /// <param name="answerLeadSeconds">How far the answers are ahead, or null when it is unknown.</param>
        /// <returns>True when only a move brings them together again.</returns>
        private bool IsApartFromAnswers(double wallSeconds, double? answerLeadSeconds)
        {
            var isApart = answerLeadSeconds is double lead && Math.Abs(lead) > MaximumAnswerLeadSeconds;
            if (!isApart)
            {
                _apartSinceSeconds = null;
                return false;
            }
            _apartSinceSeconds ??= wallSeconds;
            return wallSeconds - _apartSinceSeconds >= MinimumApartSeconds;
        }
    }
}
