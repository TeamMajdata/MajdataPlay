#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Adapts Unity's linear LED color operations to the Godot color value.</summary>
    /// <param name="Value">Raw channel values before device brightness scaling.</param>
    public readonly record struct LedColor(Color Value)
    {
#if TOOLS
        /// <summary>Accepts the component-based colors used by the original protocol fixtures.</summary>
        /// <param name="red">Red component.</param>
        /// <param name="green">Green component.</param>
        /// <param name="blue">Blue component.</param>
        /// <param name="alpha">Alpha component.</param>
        public LedColor(float red, float green, float blue, float alpha = 1f)
            : this(new Color(red, green, blue, alpha))
        {
        }

        /// <summary>Gets the alpha component for source color comparisons.</summary>
        public float a => Value.A;

        /// <summary>Gets the source red test value.</summary>
        public static LedColor red => new(Colors.Red);

        /// <summary>Gets the full-intensity green channel used in the device fixtures.</summary>
        public static LedColor green => new(Colors.Lime);

        /// <summary>Gets the source blue test value.</summary>
        public static LedColor blue => new(Colors.Blue);

        /// <summary>Gets the source cyan test value.</summary>
        public static LedColor cyan => new(Colors.Cyan);

        /// <summary>Gets the source magenta test value.</summary>
        public static LedColor magenta => new(Colors.Magenta);

        /// <summary>Gets the source yellow LED test constant.</summary>
        public static LedColor yellow => new(1f, 0.92156863f, 0.015686275f);

        /// <summary>Gets the source mid-gray LED test constant.</summary>
        public static LedColor gray => new(0.5f, 0.5f, 0.5f);
#endif

        /// <summary>Gets the intensity used for red LEDs.</summary>
        public float r => Value.R;

        /// <summary>Gets the intensity used for green LEDs.</summary>
        public float g => Value.G;

        /// <summary>Gets the intensity used for blue LEDs.</summary>
        public float b => Value.B;

        /// <summary>Gets the cabinet brightness using the Unity grayscale coefficients.</summary>
        public float grayscale => r * 0.299f + g * 0.587f + b * 0.114f;

        /// <summary>Gets a fully lit LED.</summary>
        public static LedColor white => new(Colors.White);

        /// <summary>Gets a dark LED.</summary>
        public static LedColor black => new(Colors.Black);

        /// <summary>Converts a source scene color to the protocol representation.</summary>
        /// <param name="value">A Godot color.</param>
        /// <returns>The corresponding LED color.</returns>
        public static implicit operator LedColor(Color value)
        {
            return new LedColor(value);
        }

        /// <summary>Scales all channels by the source brightness.</summary>
        /// <param name="color">The original color.</param>
        /// <param name="brightness">A linear brightness factor.</param>
        /// <returns>The scaled color.</returns>
        public static LedColor operator *(LedColor color, float brightness)
        {
            return new LedColor(color.Value * brightness);
        }

        /// <summary>Interpolates between two colors with the same endpoint clamping as Unity.</summary>
        /// <param name="from">Start color.</param>
        /// <param name="to">End color.</param>
        /// <param name="amount">Progress through the transition.</param>
        /// <returns>The interpolated color.</returns>
        public static LedColor Lerp(LedColor from, LedColor to, float amount)
        {
            return new LedColor(from.Value.Lerp(to.Value, LedMath.Clamp01(amount)));
        }
    }
}
