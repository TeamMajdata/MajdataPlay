#nullable enable
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Supplies the Unity scalar operations used by the original LED encoders.</summary>
    internal static class LedMath
    {
        /// <summary>Half a rotation in radians.</summary>
        internal const float PI = MathF.PI;

        /// <summary>Clamps a color or brightness component to its supported range.</summary>
        /// <param name="value">Source value.</param>
        /// <returns>The value clamped to the unit interval.</returns>
        internal static float Clamp01(float value)
        {
            return Math.Clamp(value, 0, 1);
        }

        /// <summary>Rounds a cabinet intensity with ties to even.</summary>
        /// <param name="value">Source intensity.</param>
        /// <returns>The nearest integer.</returns>
        internal static int RoundToInt(float value)
        {
            return (int)MathF.Round(value);
        }

        /// <summary>Samples a sine animation.</summary>
        /// <param name="value">Phase in radians.</param>
        /// <returns>The sine of the phase.</returns>
        internal static float Sin(float value)
        {
            return MathF.Sin(value);
        }

        /// <summary>Gets the magnitude of a scalar.</summary>
        /// <param name="value">A signed channel multiplier.</param>
        /// <returns>The absolute value.</returns>
        internal static float Abs(float value)
        {
            return MathF.Abs(value);
        }
    }
}
