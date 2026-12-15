#if UNITY_ANDROID || UNITY_IOS
#nullable enable
using MajdataPlay.Diagnostics;
using MajdataPlay.Settings;
using UnityEngine;

namespace MajdataPlay
{
    /// <summary>
    /// Writes the mobile play-area defaults into the existing main screen settings while the user has none saved.
    /// </summary>
    /// <remarks>
    /// The detector only exists in mobile builds and adds no setting of its own: the size and the placement of the play
    /// area are always <see cref="RenderingOptions.MainScreenScale"/> and <see cref="RenderingOptions.MainScreenOffset"/>.
    /// </remarks>
    internal static class MobilePlayAreaDefaults
    {
        /// <summary>
        /// The gap between the sub display and the main display, in canvas units of the unmodified reference resolution.
        /// </summary>
        internal const float DisplayGap = 45f;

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
            var input = new ScreenPosCanvasLayoutInput(
                screenWidth,
                screenHeight,
                baseReferenceResolution,
                true,
                0f,
                options.MainScreenScale,
                options.SubDisplayOffset,
                options.SubDisplayScale);
            options.MainScreenOffset = ScreenPosCanvasLayout.CalculateMainScreenOffset(input, DisplayGap);
            MajDebug.LogInfo(nameof(MobilePlayAreaDefaults),
                $"Applied the mobile play area defaults for {screenWidth}x{screenHeight}: scale {options.MainScreenScale}, offset {options.MainScreenOffset}");
            return true;
        }
    }
}
#endif
