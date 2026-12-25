using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>
    /// Pairs the input-system runtime clock, which dates <c>Touch.startTime</c>, with <see cref="InputClock"/> so that an
    /// event time can be converted into the timestamp the judgment uses.
    /// </summary>
    /// <remarks>
    /// The two clocks are both monotonic real-time, so one pairing per frame is enough: the offset drifts far less than a
    /// millisecond over a frame. Events older than <see cref="MaxAgeSeconds"/> are rejected instead of mapped, because a
    /// resumed app can still report a touch that started before it was suspended.
    /// </remarks>
    internal struct RuntimeClockCalibration
    {
        /// <summary>The oldest event that is still mapped, in seconds.</summary>
        private const double MaxAgeSeconds = 1.0;

        private double _runtimeAtCalibration;
        private long _ticksAtCalibration;
        private bool _valid;

        /// <summary>Gets a value indicating whether a calibration has been recorded.</summary>
        internal bool IsValid => _valid;

        /// <summary>Records the pairing of the two clocks taken at the current frame.</summary>
        /// <param name="runtimeSeconds">The input-system runtime time in seconds.</param>
        /// <param name="ticksAtCalibration">The <see cref="InputClock"/> timestamp of the same moment.</param>
        internal void Update(double runtimeSeconds, long ticksAtCalibration)
        {
            _runtimeAtCalibration = runtimeSeconds;
            _ticksAtCalibration = ticksAtCalibration;
            _valid = true;
        }

        /// <summary>Converts an input-system event time into an <see cref="InputClock"/> timestamp.</summary>
        /// <param name="runtimeSeconds">The event time in input-system runtime seconds.</param>
        /// <param name="minTicks">The oldest timestamp the result is clamped to.</param>
        /// <param name="maxTicks">The newest timestamp the result is clamped to.</param>
        /// <param name="ticks">Receives the timestamp, or zero when the event cannot be mapped.</param>
        /// <returns>
        /// True when the event is not in the future and not older than <see cref="MaxAgeSeconds"/>; otherwise false.
        /// </returns>
        internal bool TryMap(double runtimeSeconds, long minTicks, long maxTicks, out long ticks)
        {
            ticks = 0;
            if (!_valid)
            {
                return false;
            }
            var backSeconds = _runtimeAtCalibration - runtimeSeconds;
            if (backSeconds < 0 || backSeconds > MaxAgeSeconds)
            {
                return false;
            }

            var mapped = _ticksAtCalibration - (long)Math.Round(backSeconds * InputClock.Frequency);
            if (mapped < minTicks)
            {
                mapped = minTicks;
            }
            if (mapped > maxTicks)
            {
                mapped = maxTicks;
            }
            ticks = mapped;
            return true;
        }

        /// <summary>Drops the pairing so that the next update starts a new calibration.</summary>
        internal void Clear()
        {
            _valid = false;
        }
    }
}
