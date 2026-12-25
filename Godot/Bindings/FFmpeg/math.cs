#nullable enable
using System;

namespace Unity.Mathematics
{
    /// <summary>Provides the scalar and transpose operations used by the original CPU conversion kernels.</summary>
    internal static class math
    {
        /// <summary>Returns the smaller of two integer coordinates.</summary>
        /// <param name="a">First coordinate.</param>
        /// <param name="b">Second coordinate.</param>
        /// <returns>The lower bound.</returns>
        public static int min(int a, int b)
        {
            return Math.Min(a, b);
        }

        /// <summary>Rounds to the nearest even sample.</summary>
        /// <param name="sample">Input amplitude.</param>
        /// <returns>The rounded value.</returns>
        public static float round(float sample)
        {
            return MathF.Round(sample);
        }

        /// <summary>Checks for an invalid amplitude.</summary>
        /// <param name="sample">Input amplitude.</param>
        /// <returns>True for NaN.</returns>
        public static bool isnan(float sample)
        {
            return float.IsNaN(sample);
        }

        /// <summary>Limits the sample to the target range.</summary>
        /// <param name="sample">Input amplitude.</param>
        /// <param name="min">Lower limit.</param>
        /// <param name="max">Upper limit.</param>
        /// <returns>The bounded value.</returns>
        public static float clamp(float sample, float min, float max)
        {
            return Math.Clamp(sample, min, max);
        }

        /// <summary>Transposes the four source pixel vectors.</summary>
        /// <param name="block">The original kernel's four columns.</param>
        /// <returns>The same values in row order.</returns>
        public static uint4x4 transpose(uint4x4 block)
        {
            return new uint4x4(block.Row(0), block.Row(1), block.Row(2), block.Row(3));
        }
    }
}
