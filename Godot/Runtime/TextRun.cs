#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>One stretch of a formatted text which shares the same TextMeshPro tags.</summary>
    internal readonly record struct TextRun()
    {
        /// <summary>Gets the visible characters without their markup.</summary>
        internal string Text { get; init; } = string.Empty;

        /// <summary>Gets the zero-based line of the run.</summary>
        internal int Line { get; init; }

        /// <summary>Gets the font size relative to the size of the label.</summary>
        internal float Scale { get; init; } = 1f;

        /// <summary>Gets the pixels added to the relative font size.</summary>
        internal float Growth { get; init; }

        /// <summary>Gets the font styles added by the tags.</summary>
        internal TextRunStyle Style { get; init; }

        /// <summary>Gets the color replacing the vertex color, if any.</summary>
        internal Color? Tint { get; init; }

        /// <summary>Gets the highest opacity of the run, which cannot exceed the opacity of the label.</summary>
        internal float Alpha { get; init; } = 1f;

        /// <summary>Gets the horizontal start as a fraction of the text rectangle, or null to follow the previous run.</summary>
        internal float? Position { get; init; }

        /// <summary>Gets the fixed character advance in units of the font size, or zero for the advance of the font.</summary>
        internal float Cell { get; init; }
    }
}
