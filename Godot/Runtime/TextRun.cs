#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>One stretch of a formatted text which shares the same TextMeshPro tags.</summary>
    /// <param name="Text">The visible characters without their markup.</param>
    /// <param name="Line">Zero-based line of the run.</param>
    /// <param name="Scale">Font size relative to the size of the label.</param>
    /// <param name="Raised">Whether the run is a superscript.</param>
    /// <param name="Tint">The color replacing the vertex color, if any.</param>
    /// <param name="Position">Horizontal start as a fraction of the text rectangle, or null to follow the previous run.</param>
    /// <param name="Cell">Fixed character advance in units of the font size, or zero for the advance of the font.</param>
    internal readonly record struct TextRun(
        string Text,
        int Line,
        float Scale,
        bool Raised,
        Color? Tint,
        float? Position,
        float Cell);
}
