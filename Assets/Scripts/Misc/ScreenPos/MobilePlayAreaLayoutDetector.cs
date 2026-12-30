#nullable enable
using System.Reflection;
using MajdataPlay.Settings;
using MajdataPlay.Settings.OptionEnumerators;
using UnityEngine;

namespace MajdataPlay
{
    /// <summary>
    /// Calculates the initial mobile play-area layout from the screen dimensions.
    /// </summary>
    internal static class MobilePlayAreaLayoutDetector
    {
        /// <summary>The default scale of the main display on mobile.</summary>
        internal const float MainScreenScale = 0.9f;

        /// <summary>
        /// The gap between the sub display and the main display, in canvas units of the unmodified reference resolution.
        /// </summary>
        internal const float DisplayGap = 45f;

        /// <summary>
        /// Calculates a mobile layout with a gap of <see cref="DisplayGap"/> between the two displays where possible.
        /// </summary>
        /// <param name="screenWidth">The screen width in pixels.</param>
        /// <param name="screenHeight">The screen height in pixels.</param>
        /// <param name="baseReferenceResolution">The unmodified reference resolution of the canvas scaler.</param>
        /// <param name="subDisplayOffset">The vertical offset of the sub display, in setting units.</param>
        /// <param name="subDisplayScale">The scale of the sub display.</param>
        /// <returns>
        /// The main display scale and the offset snapped to the option's range and step, or null when the screen size
        /// is unavailable.
        /// </returns>
        internal static (float MainScreenScale, float MainScreenOffset)? Detect(
            int screenWidth, int screenHeight, Vector2 baseReferenceResolution, float subDisplayOffset, float subDisplayScale)
        {
            if (screenWidth <= 0 || screenHeight <= 0)
            {
                return null;
            }

            var input = new ScreenPosCanvasLayoutInput(
                screenWidth,
                screenHeight,
                baseReferenceResolution,
                true,
                0f,
                MainScreenScale,
                subDisplayOffset,
                subDisplayScale);
            var offset = ScreenPosCanvasLayout.CalculateMainScreenOffset(input, DisplayGap);
            return (MainScreenScale, (float)SnapToOption(offset));
        }

        /// <summary>
        /// Snaps an offset onto the step grid of <see cref="RenderingOptions.MainScreenOffset"/> and clamps it into its range.
        /// </summary>
        /// <param name="offset">The offset to snap.</param>
        /// <returns>The value the setting UI keeps without rewriting it.</returns>
        private static decimal SnapToOption(float offset)
        {
            var property = typeof(RenderingOptions).GetProperty(nameof(RenderingOptions.MainScreenOffset))!;
            var range = property.GetCustomAttribute<MajdataPlay.Settings.RangeAttribute>();
            var step = property.GetCustomAttribute<StepAttribute>();
            return DefaultNumberEnumerator.Snap((decimal)offset,
                step?.Value ?? 0m,
                range is { HasMin: true } ? range.Min : null,
                range is { HasMax: true } ? range.Max : null);
        }
    }
}
