#nullable enable
using System;

namespace MajdataPlay.IO
{
    /// <summary>Restores the Unity touch mapper's column-major raycast samples in the original packed grid.</summary>
    internal static class SensorMap
    {
        /// <summary>Expands each occupied run without reinterpreting the exported collider edges.</summary>
        /// <param name="runs">Triples of grid offset, length and physical sensor index from Init.</param>
        /// <param name="grid">Cleared sample buffer owned by the original touch mapper.</param>
        /// <exception cref="InvalidOperationException">The exported spans overlap or refer to an invalid channel or location.</exception>
        internal static void Build(ReadOnlySpan<int> runs, Span<ulong> grid)
        {
            if (runs.IsEmpty || runs.Length % 3 != 0)
            {
                throw new InvalidOperationException("Missing or incomplete sensor samples in Init.");
            }
            var end = 0;
            for (var i = 0; i < runs.Length; i += 3)
            {
                var start = runs[i];
                var count = runs[i + 1];
                var channel = runs[i + 2];
                var invalidOffset = start < end || start >= grid.Length;
                var invalidLength = count <= 0 || count > grid.Length - start;
                if (invalidOffset || invalidLength || (uint)channel >= 34)
                {
                    throw new InvalidOperationException($"Invalid sensor run at offset {i} in Init.");
                }
                grid.Slice(start, count).Fill(1UL << (channel + 12));
                end = start + count;
            }
        }
    }
}
