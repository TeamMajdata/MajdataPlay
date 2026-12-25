#nullable enable
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Unity.Mathematics
{
    /// <summary>Maps a packed column of four pixels to a .NET vector.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal readonly struct uint4
    {
        /// <summary>Original pixel bits, least significant word first.</summary>
        internal readonly Vector128<uint> Bits;

        /// <summary>Initializes a column from its SIMD representation.</summary>
        /// <param name="bits">The source vector.</param>
        internal uint4(Vector128<uint> bits)
        {
            Bits = bits;
        }

        /// <summary>Concatenates two adjacent pixel pairs.</summary>
        /// <param name="a">First pair.</param>
        /// <param name="b">Second pair.</param>
        public uint4(uint2 a, uint2 b) : this(Vector128.Create(a.X, a.Y, b.X, b.Y))
        {
        }

        /// <summary>Gets the original column reversed for a rotated copy.</summary>
        public uint4 wzyx => new(Vector128.Shuffle(Bits, Vector128.Create(3u, 2u, 1u, 0u)));

        /// <summary>Shifts each pixel word.</summary>
        /// <param name="value">The input pixels.</param>
        /// <param name="shift">The channel bit offset.</param>
        /// <returns>The shifted words.</returns>
        public static uint4 operator >>(uint4 value, int shift)
        {
            return new uint4(value.Bits >> shift);
        }

        /// <summary>Masks every word.</summary>
        /// <param name="value">The input pixels.</param>
        /// <param name="mask">The channel mask.</param>
        /// <returns>The masked words.</returns>
        public static uint4 operator &(uint4 value, uint mask)
        {
            return new uint4(value.Bits & Vector128.Create(mask));
        }
    }
}
