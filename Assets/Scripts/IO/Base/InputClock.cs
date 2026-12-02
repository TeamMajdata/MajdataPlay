using System.Diagnostics;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>High-resolution monotonic clock shared by the I/O threads and the main thread.</summary>
    /// <remarks>
    /// <see cref="UnityEngine.Time"/> is only valid on the main thread and is sampled once per frame, so it cannot date an
    /// input transition that happens between two frames. <see cref="Stopwatch"/> is thread safe on every supported
    /// platform and is the same clock <see cref="IODevice"/> already uses for its polling interval.
    /// </remarks>
    internal static class InputClock
    {
        /// <summary>The pairing between the input-system runtime clock and this clock.</summary>
        private static RuntimeClockCalibration _runtimeClock;

        /// <summary>Gets the current timestamp of the shared high-resolution clock.</summary>
        internal static long Now => Stopwatch.GetTimestamp();

        /// <summary>Gets how many timestamp units one second contains.</summary>
        internal static long Frequency => Stopwatch.Frequency;

        /// <summary>Pairs the input-system runtime clock with this clock for the current frame.</summary>
        /// <param name="runtimeSeconds">The input-system runtime time in seconds, taken at the same moment.</param>
        internal static void Calibrate(double runtimeSeconds)
        {
            _runtimeClock.Update(runtimeSeconds, Now);
        }

        /// <summary>Converts an input-system event time into a timestamp of this clock.</summary>
        /// <param name="runtimeSeconds">The event time in input-system runtime seconds.</param>
        /// <param name="minTicks">The oldest timestamp the result is clamped to.</param>
        /// <param name="maxTicks">The newest timestamp the result is clamped to.</param>
        /// <param name="ticks">Receives the timestamp, or zero when the event cannot be mapped.</param>
        /// <returns>True when the event time could be mapped.</returns>
        internal static bool TryFromRuntime(double runtimeSeconds, long minTicks, long maxTicks, out long ticks)
        {
            return _runtimeClock.TryMap(runtimeSeconds, minTicks, maxTicks, out ticks);
        }

        /// <summary>Drops the runtime clock pairing so that the next calibration starts over.</summary>
        internal static void ClearRuntimeCalibration()
        {
            _runtimeClock.Clear();
        }

        /// <summary>Converts a timestamp of this clock into seconds.</summary>
        /// <param name="ticks">The timestamp to convert.</param>
        /// <returns>The timestamp in seconds.</returns>
        internal static double ToSeconds(long ticks)
        {
            return (double)ticks / Stopwatch.Frequency;
        }

        /// <summary>Gets the elapsed time between two timestamps of this clock.</summary>
        /// <param name="from">The earlier timestamp.</param>
        /// <param name="to">The later timestamp.</param>
        /// <returns>The elapsed time in seconds.</returns>
        internal static double SecondsBetween(long from, long to)
        {
            return (double)(to - from) / Stopwatch.Frequency;
        }
    }
}
