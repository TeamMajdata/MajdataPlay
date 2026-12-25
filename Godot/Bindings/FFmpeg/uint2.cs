#nullable enable
using System.Runtime.InteropServices;

namespace Unity.Mathematics
{
    /// <summary>Blittable pair of adjacent RGBA words, read with unaligned pointers by MajFFmpeg.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct uint2
    {
        /// <summary>First pixel word.</summary>
        internal readonly uint X;

        /// <summary>Second pixel word.</summary>
        internal readonly uint Y;
    }
}
