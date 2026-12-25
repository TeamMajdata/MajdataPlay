#nullable enable
using System;

namespace MajdataPlay.Recording.Android
{
    /// <summary>Preserves the timing of selected camera frames without quantizing a slightly slower display to whole 60 Hz slots.</summary>
    /// <remarks>Keeps at most one sample per target tick and never invents a frame.</remarks>
    internal sealed class SurfaceClock
    {
        /// <summary>Sets the phase correction over sixteen recent render intervals.</summary>
        private const double Correction = 1.0 / 16.0;

        /// <summary>Limits phase smoothing to ordinary frame jitter.</summary>
        private const double JitterLimit = 0.75;

        /// <summary>Stores the requested capture frequency in frames per second.</summary>
        private readonly int _rate;

        /// <summary>Stores the previous assigned position in units of nominal frames.</summary>
        private double _previous = double.NaN;

        /// <summary>Last accepted position on the nominal capture grid.</summary>
        private long _lastTick = -1;
        /// <summary>Elapsed frame periods at the most recent render callback.</summary>
        private double _lastRender = double.NaN;
        /// <summary>Moving estimate of the render interval in nominal frame periods.</summary>
        private double _interval = double.NaN;

        /// <summary>Gets how many nominal frame positions have had no new camera sample.</summary>
        public long SourceGaps { get; private set; }

        /// <summary>Creates a clock driven by elapsed recording time.</summary>
        /// <param name="rate">Positive target frame rate of the encoder.</param>
        /// <exception cref="ArgumentOutOfRangeException">The frame rate is outside the supported range.</exception>
        public SurfaceClock(int rate)
        {
            if (rate < 1 || rate > 240)
            {
                throw new ArgumentOutOfRangeException(nameof(rate));
            }
            _rate = rate;
        }

        /// <summary>Selects real frames with the same jitter tolerance as the FFmpeg camera capturer.</summary>
        /// <param name="elapsed">Elapsed seconds on the shared audio/video clock.</param>
        /// <param name="microseconds">On success, the smoothed presentation timestamp in microseconds.</param>
        /// <returns>False for an early render when the game runs faster than the recording.</returns>
        public bool TrySample(double elapsed, out long microseconds)
        {
            var position = elapsed * _rate;
            var next = _lastTick + 1;
            var lead = position - next;
            if (!double.IsNaN(_lastRender))
            {
                var interval = Math.Max(0, position - _lastRender);
                _interval = double.IsNaN(_interval) ? interval : _interval + (interval - _interval) / 8;
                _lastRender = position;
                if (lead < -JitterLimit * Math.Min(1, _interval))
                {
                    microseconds = 0;
                    return false;
                }
            }
            _lastRender = position;
            var tick = _lastTick >= 0 && lead < JitterLimit ? next : Math.Max(next, (long)Math.Floor(position + 0.5));
            SourceGaps += tick - next;
            _lastTick = tick;
            microseconds = Timestamp(elapsed, tick);
            return true;
        }

        /// <summary>Maps one accepted camera sample onto the recording clock, preserving long gaps.</summary>
        /// <param name="elapsed">Monotonic elapsed seconds from the common audio and video start.</param>
        /// <param name="selectedTick">Slot assigned by the nominal capture timeline.</param>
        /// <returns>Presentation timestamp in microseconds, rounded by the Matroska muxer to its own time base.</returns>
        private long Timestamp(double elapsed, long selectedTick)
        {
            var position = elapsed * _rate;
            // Establish the nominal frame grid while the loading screen
            // settles. Keep the exact same slot decisions as the reference.
            if (elapsed < 1.0 || double.IsNaN(_previous))
            {
                position = selectedTick;
            }
            else
            {
                var interval = position - _previous;
                if (interval >= 1.0 + JitterLimit)
                {
                    // Preserve the length of a stall, including missed frames.
                    position = _previous + Math.Round(interval);
                }
                else
                {
                    // Track the audio clock without introducing very short
                    // catch-up timestamps immediately after a delayed frame.
                    var adjustment = Math.Min(0.04, Math.Max(-0.04, (interval - 1.0) * Correction));
                    position = _previous + 1.0 + adjustment;
                }
            }
            _previous = position;
            return (long)Math.Round(position * 1000000.0 / _rate);
        }
    }
}
