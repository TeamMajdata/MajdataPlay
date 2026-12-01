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
        /// <summary>Gets the current timestamp of the shared high-resolution clock.</summary>
        internal static long Now => Stopwatch.GetTimestamp();

        /// <summary>Gets how many timestamp units one second contains.</summary>
        internal static long Frequency => Stopwatch.Frequency;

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
