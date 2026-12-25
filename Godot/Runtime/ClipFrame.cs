#nullable enable
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Position between two consecutive samples of a converted Unity clip.</summary>
    internal readonly struct ClipFrame
    {
        /// <summary>Gets the last sample at or before the position.</summary>
        internal int Index { get; }

        /// <summary>Gets the following sample, or the last one at the end of the clip.</summary>
        internal int Next { get; }

        /// <summary>Gets the progress from the current to the following sample.</summary>
        internal float Weight { get; }

        /// <summary>Locates a clip time between its samples, because Unity evaluates curves at any time.</summary>
        /// <param name="elapsed">Clip time in seconds.</param>
        /// <param name="rate">Samples per second.</param>
        /// <param name="count">Number of samples in the clip.</param>
        internal ClipFrame(float elapsed, float rate, int count)
        {
            var position = Math.Max(0f, elapsed * rate);
            Index = (int)position;
            Next = Math.Min(Index + 1, count - 1);
            Weight = position - Index;
        }
    }
}
