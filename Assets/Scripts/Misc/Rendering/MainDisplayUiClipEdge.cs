#nullable enable
using System;

namespace MajdataPlay.Rendering
{
    /// <summary>Calculates the upper clipping edge that keeps main-display UI below the sub display.</summary>
    internal static class MainDisplayUiClipEdge
    {
        /// <summary>Gets how far the clipping area must be lowered from the top of the main display.</summary>
        /// <param name="subCornerHeights">Upward heights of the sub-display corners in main-display local space.</param>
        /// <param name="mainTop">Upward height of the main display's upper edge in the same space.</param>
        /// <param name="mainHeight">Local height of the main display.</param>
        /// <returns>An inset between zero and the full height of the main display.</returns>
        internal static float GetTopPadding(ReadOnlySpan<float> subCornerHeights, float mainTop, float mainHeight)
        {
            var lowerEdge = float.PositiveInfinity;
            foreach (var height in subCornerHeights)
            {
                lowerEdge = Math.Min(lowerEdge, height);
            }
            return Math.Max(0f, Math.Min(mainTop - lowerEdge, mainHeight));
        }
    }
}
