#nullable enable
using System.Runtime.Intrinsics;

namespace Unity.Mathematics
{
    /// <summary>Projects the column layout used by the original rotated pixel copy.</summary>
    /// <param name="c0">First column.</param>
    /// <param name="c1">Second column.</param>
    /// <param name="c2">Third column.</param>
    /// <param name="c3">Fourth column.</param>
    internal readonly record struct uint4x4(uint4 c0, uint4 c1, uint4 c2, uint4 c3)
    {
        /// <summary>Reads one row across four columns.</summary>
        /// <param name="i">Zero-based row.</param>
        /// <returns>A vector of packed pixels.</returns>
        internal uint4 Row(int i)
        {
            return new uint4(Vector128.Create(c0.Bits[i], c1.Bits[i], c2.Bits[i], c3.Bits[i]));
        }
    }
}
