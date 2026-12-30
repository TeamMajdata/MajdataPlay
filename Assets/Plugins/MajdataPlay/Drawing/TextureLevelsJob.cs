using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

#nullable enable
namespace MajdataPlay.Drawing
{
    /// <summary>
    /// Writes every level of an RGBA32 texture straight into the texture's own memory: the base level flipped from Skia's
    /// top-down to Unity's bottom-up row order, then each smaller level as the 2x2 box filter of the level above it.
    /// </summary>
    [BurstCompile]
    internal struct TextureLevelsJob : IJob
    {
        /// <summary>
        /// Selects the red and blue channels of a pixel, leaving eight free bits above each to sum four pixels in.
        /// </summary>
        private const uint ALTERNATE_CHANNELS_MASK = 0x00FF00FF;

        /// <summary>
        /// Holds the decoded base level in top-down row order.
        /// </summary>
        [ReadOnly]
        public NativeArray<uint> Source;

        /// <summary>
        /// Holds the texture memory: the base level followed by the smaller levels, each read back to build the next.
        /// </summary>
        public NativeArray<uint> Levels;

        /// <summary>
        /// The width of the base level in pixels.
        /// </summary>
        public int Width;

        /// <summary>
        /// The height of the base level in pixels.
        /// </summary>
        public int Height;

        /// <summary>
        /// The number of levels to write, including the base level.
        /// </summary>
        public int MipCount;

        /// <summary>
        /// Writes all levels.
        /// </summary>
        public unsafe void Execute()
        {
            var level = (uint*)Levels.GetUnsafePtr();
            FlipRows((uint*)Source.GetUnsafeReadOnlyPtr(), level, Width, Height);

            var width = Width;
            var height = Height;
            for (var mip = 1; mip < MipCount; mip++)
            {
                var nextLevel = level + ((long)width * height);
                Downsample(level, width, height, nextLevel);
                level = nextLevel;
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
        }

        /// <summary>
        /// Copies an image while reversing its row order.
        /// </summary>
        /// <param name="source">The source pixels.</param>
        /// <param name="destination">The destination pixels, which do not overlap the source.</param>
        /// <param name="width">The width in pixels.</param>
        /// <param name="height">The height in pixels.</param>
        private static unsafe void FlipRows([NoAlias] uint* source, [NoAlias] uint* destination, int width, int height)
        {
            for (var y = 0; y < height; y++)
            {
                var destinationRow = destination + ((long)(height - 1 - y) * width);
                UnsafeUtility.MemCpy(destinationRow, source + ((long)y * width), (long)width * sizeof(uint));
            }
        }

        /// <summary>
        /// Box-filters one level into the next smaller one. A level that is one pixel wide or high reuses that column or
        /// row; the last column or row of any other odd level is dropped, as halving rounds down.
        /// </summary>
        /// <param name="source">The source level.</param>
        /// <param name="sourceWidth">The source width.</param>
        /// <param name="sourceHeight">The source height.</param>
        /// <param name="destination">The destination level, which does not overlap the source.</param>
        private static unsafe void Downsample([NoAlias] uint* source, int sourceWidth, int sourceHeight, [NoAlias] uint* destination)
        {
            var width = Math.Max(1, sourceWidth / 2);
            var height = Math.Max(1, sourceHeight / 2);
            for (var y = 0; y < height; y++)
            {
                var upper = source + (y * 2L * sourceWidth);
                var lower = source + (Math.Min((y * 2L) + 1, sourceHeight - 1) * sourceWidth);
                var row = destination + ((long)y * width);
                if (sourceWidth == 1)
                {
                    row[0] = Average(upper[0], upper[0], lower[0], lower[0]);
                }
                else
                {
                    DownsampleRow(upper, lower, row, width);
                }
            }
        }

        /// <summary>
        /// Box-filters two source rows into one. Kept free of edge cases so that Burst vectorizes it.
        /// </summary>
        /// <param name="upper">The first source row, holding at least twice <paramref name="width"/> pixels.</param>
        /// <param name="lower">The second source row, which may be the first one again.</param>
        /// <param name="destination">The destination row, which does not overlap the source rows.</param>
        /// <param name="width">The destination width in pixels.</param>
        private static unsafe void DownsampleRow(uint* upper, uint* lower, [NoAlias] uint* destination, int width)
        {
            for (var x = 0; x < width; x++)
            {
                var left = x * 2;
                destination[x] = Average(upper[left], upper[left + 1], lower[left], lower[left + 1]);
            }
        }

        /// <summary>
        /// Averages four pixels per channel, rounding down, two channels at a time.
        /// </summary>
        /// <param name="pixel0">The first pixel.</param>
        /// <param name="pixel1">The second pixel.</param>
        /// <param name="pixel2">The third pixel.</param>
        /// <param name="pixel3">The fourth pixel.</param>
        /// <returns>The averaged pixel.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Average(uint pixel0, uint pixel1, uint pixel2, uint pixel3)
        {
            var redBlue = (pixel0 & ALTERNATE_CHANNELS_MASK)
                          + (pixel1 & ALTERNATE_CHANNELS_MASK)
                          + (pixel2 & ALTERNATE_CHANNELS_MASK)
                          + (pixel3 & ALTERNATE_CHANNELS_MASK);
            var greenAlpha = ((pixel0 >> 8) & ALTERNATE_CHANNELS_MASK)
                             + ((pixel1 >> 8) & ALTERNATE_CHANNELS_MASK)
                             + ((pixel2 >> 8) & ALTERNATE_CHANNELS_MASK)
                             + ((pixel3 >> 8) & ALTERNATE_CHANNELS_MASK);

            return ((redBlue >> 2) & ALTERNATE_CHANNELS_MASK) | ((greenAlpha << 6) & ~ALTERNATE_CHANNELS_MASK);
        }
    }
}
