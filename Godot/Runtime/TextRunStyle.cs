#nullable enable
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>The TextMeshPro font styles which a tag can add to a part of a text.</summary>
    [Flags]
    internal enum TextRunStyle
    {
        /// <summary>Glyphs in the style of the label.</summary>
        None = 0,

        /// <summary>Emboldened glyphs.</summary>
        Bold = 1,

        /// <summary>Slanted glyphs.</summary>
        Italic = 2,

        /// <summary>A line below the glyphs.</summary>
        Underline = 4,

        /// <summary>A line through the glyphs.</summary>
        Strikethrough = 8,

        /// <summary>Reduced glyphs above the baseline.</summary>
        Superscript = 16,

        /// <summary>Reduced glyphs below the baseline.</summary>
        Subscript = 32
    }
}
