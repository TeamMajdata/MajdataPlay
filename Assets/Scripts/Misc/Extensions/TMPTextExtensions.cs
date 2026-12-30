using TMPro;

#nullable enable
namespace MajdataPlay
{
    /// <summary>Bridges the differences between TextMesh Pro 3.0 and the version merged into uGUI 2.0.</summary>
    internal static class TMPTextExtensions
    {
        /// <summary>Turns word wrapping on or off.</summary>
        /// <param name="text">The text component to change.</param>
        /// <param name="enabled">Whether lines wrap at the width of the text rectangle.</param>
        public static void SetWordWrapping(this TMP_Text text, bool enabled)
        {
#if UNITY_6000_0_OR_NEWER
            text.textWrappingMode = enabled ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
#else
            text.enableWordWrapping = enabled;
#endif
        }
    }
}
