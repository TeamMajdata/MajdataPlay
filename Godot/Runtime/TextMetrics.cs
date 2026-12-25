#nullable enable
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Measures a converted label with the TextMeshPro line metrics exported by Tools/Godot/convert_text.py.</summary>
    /// <remarks>
    /// Godot sizes every line of a Label by the tallest fallback font. The original components only count the fonts which
    /// draw the text, so fitting against Label's own minimum size would choose smaller text than Unity.
    /// </remarks>
    internal sealed class TextMetrics
    {
        /// <summary>Quarter pixels per pixel in Godot's outline sizes.</summary>
        private const float OUTLINE_UNITS = 4f;

        /// <summary>Label carrying the exported metrics and theme overrides.</summary>
        private readonly Label _label;

        /// <summary>Reusable shaped lines.</summary>
        private readonly TextParagraph _layout = new();

        /// <summary>Exported line box, text height, line pitch and downward inset per unit of font size.</summary>
        private readonly float _box, _height, _pitch, _inset;

        /// <summary>Exported outline ring and shadow growth per unit of font size.</summary>
        private readonly float _outline, _shadowOutline;

        /// <summary>Exported shadow displacement per unit of font size, or null without one.</summary>
        private readonly Vector2? _shadow;

        /// <summary>Inset currently included in the label's vertical offsets.</summary>
        private int _shift;

        /// <summary>Reads the values which accompany the label's authored font size.</summary>
        /// <param name="label">A converted label.</param>
        internal TextMetrics(Label label)
        {
            _label = label;
            if (!label.HasMeta("text_em"))
            {
                // Scenes outside the game flow may use a built-in Unity font which has no source file.
                const int SAMPLE = 100;
                _box = label.GetThemeFont("font").GetHeight(SAMPLE) / SAMPLE;
                _height = _box;
                _pitch = _box;
                return;
            }
            var values = label.GetMeta("text_em").AsGodotDictionary();
            _box = values["box"].AsSingle();
            _height = values["height"].AsSingle();
            _pitch = values["pitch"].AsSingle();
            _inset = values["inset"].AsSingle();
            _shift = Mathf.RoundToInt(_inset * label.GetThemeFontSize("font_size"));
            if (values.TryGetValue("outline", out var outline))
            {
                _outline = outline.AsSingle();
            }
            if (values.TryGetValue("shadow", out var shadow))
            {
                _shadow = shadow.AsVector2();
                _shadowOutline = values["shadow_outline"].AsSingle();
            }
        }

        /// <summary>Draws an item again after its layout changed inside its own draw callback.</summary>
        /// <remarks>Godot discards redraw requests made during a draw. The deferred request runs in the same frame.</remarks>
        /// <param name="item">Item whose current draw commands are outdated.</param>
        internal static void RedrawAfterDraw(CanvasItem item)
        {
            item.CallDeferred(CanvasItem.MethodName.QueueRedraw);
        }

        /// <summary>Shapes text and returns the extent TextMeshPro would report for it.</summary>
        /// <param name="text">Text to measure.</param>
        /// <param name="size">Whole-pixel font size.</param>
        /// <param name="width">Wrapping width, or a negative value to break at line feeds only.</param>
        /// <returns>The widest line and the height from the first ascender to the last descender.</returns>
        internal Vector2 Measure(string text, int size, float width = -1f)
        {
            _layout.Clear();
            _layout.Width = width;
            // Words are kept whole so that a word wider than the rectangle is reported as an overflow.
            _layout.BreakFlags = width < 0f
                ? TextServer.LineBreakFlag.Mandatory
                : TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.TrimEndEdgeSpaces;
            _layout.AddString(text, _label.GetThemeFont("font"), size);
            var lines = Math.Max(1, _layout.GetLineCount());
            var widest = 0f;
            for (var i = 0; i < _layout.GetLineCount(); i++)
            {
                widest = Math.Max(widest, _layout.GetLineWidth(i));
            }
            return new Vector2(widest, (_height + (lines - 1) * _pitch) * size);
        }

        /// <summary>Changes the font size together with the spacing, material effects and inset which depend on it.</summary>
        /// <param name="size">Whole-pixel font size.</param>
        internal void Apply(int size)
        {
            if (_label.GetThemeFontSize("font_size") == size)
            {
                return;
            }
            _label.AddThemeFontSizeOverride("font_size", size);
            RedrawAfterDraw(_label);
            if (!_label.HasMeta("text_em"))
            {
                return;
            }
            _label.AddThemeConstantOverride("line_spacing", Mathf.RoundToInt((_pitch - _box) * size));
            if (_outline > 0f)
            {
                _label.AddThemeConstantOverride("outline_size", Math.Max(1, Mathf.RoundToInt(_outline * size * OUTLINE_UNITS)));
            }
            if (_shadow is Vector2 shadow)
            {
                _label.AddThemeConstantOverride("shadow_offset_x", Mathf.RoundToInt(shadow.X * size));
                _label.AddThemeConstantOverride("shadow_offset_y", Mathf.RoundToInt(shadow.Y * size));
                _label.AddThemeConstantOverride("shadow_outline_size", Mathf.RoundToInt(_shadowOutline * size * OUTLINE_UNITS));
            }
            var shift = Mathf.RoundToInt(_inset * size);
            if (shift != _shift)
            {
                _label.OffsetTop += shift - _shift;
                _label.OffsetBottom += shift - _shift;
                _shift = shift;
            }
        }
    }
}
