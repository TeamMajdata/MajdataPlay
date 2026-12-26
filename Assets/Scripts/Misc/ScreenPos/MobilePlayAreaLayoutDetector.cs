#if UNITY_ANDROID || UNITY_IOS
#nullable enable
using System.Reflection;
using MajdataPlay.Diagnostics;
using MajdataPlay.Settings;
using MajdataPlay.Settings.OptionEnumerators;
using UnityEngine;

namespace MajdataPlay
{
    /// <summary>
    /// Calculates the mobile play-area defaults for the two existing main screen settings.
    /// </summary>
    /// <remarks>
    /// The detector only exists in mobile builds and adds no setting of its own: the size and the placement of the play
    /// area are always <see cref="RenderingOptions.MainScreenScale"/> and <see cref="RenderingOptions.MainScreenOffset"/>.
    /// <see cref="Settings.SettingMigration"/> applies the defaults while the settings are read, and <see cref="Apply"/>
    /// applies them for the screen the game is shown on when the settings were read without one.
    /// </remarks>
    internal static class MobilePlayAreaLayoutDetector
    {
        /// <summary>
        /// The gap between the sub display and the main display, in canvas units of the unmodified reference resolution.
        /// </summary>
        internal const float DisplayGap = 45f;

        /// <summary>
        /// Calculates the main screen offset that leaves <see cref="DisplayGap"/> between the sub display and the main display.
        /// </summary>
        /// <param name="screenWidth">The screen width in pixels.</param>
        /// <param name="screenHeight">The screen height in pixels.</param>
        /// <param name="baseReferenceResolution">The unmodified reference resolution of the canvas scaler.</param>
        /// <param name="subDisplayOffset">The vertical offset of the sub display, in setting units.</param>
        /// <param name="subDisplayScale">The scale of the sub display.</param>
        /// <returns>
        /// The offset in setting units, snapped onto the step grid of <see cref="RenderingOptions.MainScreenOffset"/> and
        /// clamped into its range, so that the setting UI keeps the value as it is. The range stops the offset at -1 on
        /// screens of about 19.5:9 and taller, which leaves a gap of about 54 to 81 units there instead of
        /// <see cref="DisplayGap"/>.
        /// </returns>
        internal static float CalculateOffset(int screenWidth, int screenHeight, Vector2 baseReferenceResolution,
                                              float subDisplayOffset, float subDisplayScale)
        {
            var input = new ScreenPosCanvasLayoutInput(
                screenWidth,
                screenHeight,
                baseReferenceResolution,
                true,
                0f,
                SettingDefaults.Rendering.MainScreenScale,
                subDisplayOffset,
                subDisplayScale);
            var offset = ScreenPosCanvasLayout.CalculateMainScreenOffset(input, DisplayGap);
            return (float)SnapToOption(offset);
        }

        /// <summary>
        /// Sets the main screen scale to its mobile default and the main screen offset to the value that leaves
        /// <see cref="DisplayGap"/> between the sub display and the main display.
        /// </summary>
        /// <param name="options">The rendering settings to write.</param>
        /// <param name="screenWidth">The screen width in pixels.</param>
        /// <param name="screenHeight">The screen height in pixels.</param>
        /// <param name="baseReferenceResolution">The unmodified reference resolution of the canvas scaler.</param>
        /// <returns>True when the defaults were written; false when the settings already hold a main screen scale or offset.</returns>
        internal static bool Apply(RenderingOptions options, int screenWidth, int screenHeight, Vector2 baseReferenceResolution)
        {
            if (options.HasMainScreenLayout)
            {
                return false;
            }

            options.MainScreenScale = SettingDefaults.Rendering.MainScreenScale;
            options.MainScreenOffset = CalculateOffset(screenWidth, screenHeight, baseReferenceResolution,
                options.SubDisplayOffset, options.SubDisplayScale);
            options.MobilePlayAreaDefaultsMigrated = true;
            MajDebug.LogInfo(nameof(MobilePlayAreaLayoutDetector),
                $"Applied the mobile play area defaults for {screenWidth}x{screenHeight}: scale {options.MainScreenScale}, offset {options.MainScreenOffset}");
            return true;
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
#endif
