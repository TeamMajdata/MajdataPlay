#nullable enable
using Godot;
using System;
using System.Collections.Generic;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Draws a formatted text in place of the plain glyphs of its converted label.</summary>
    /// <remarks>The label keeps its rectangle, font, alignment and tint, and holds the text without the markup.</remarks>
    internal sealed partial class FormattedText : Control
    {
        /// <summary>Size of superscript glyphs, equal in all TextMeshPro font assets of the game.</summary>
        private const float SuperscriptScale = 0.5f;

        /// <summary>The converted label.</summary>
        private Label _label = null!;

        /// <summary>Runs of the current text.</summary>
        private readonly List<TextRun> _runs = new();

        /// <summary>Ascent and descent of the source font in units of the font size.</summary>
        private float _ascent, _descent;

        /// <summary>Space between the descent of one line and the ascent of the next in units of the font size.</summary>
        private float _gap;

        /// <summary>Offset which the converter added to the label for the anchor Godot lacks, in units of the font size.</summary>
        private float _inset;

        /// <summary>Attaches the text to its label.</summary>
        /// <param name="label">The converted label, which remains the source of the font and the layout.</param>
        /// <returns>The attached text.</returns>
        internal static FormattedText Attach(Label label)
        {
            var text = new FormattedText
            {
                Name = nameof(FormattedText),
                _label = label,
                MouseFilter = MouseFilterEnum.Ignore,
                UseParentMaterial = true
            };
            label.AddChild(text, false, InternalMode.Back);
            text.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            text.ReadMetrics();
            // An auto-sized label changes its font size and offsets while drawing itself.
            label.ThemeChanged += text.QueueRedraw;
            return text;
        }

        /// <summary>Resolves the line metrics of the label.</summary>
        private void ReadMetrics()
        {
            const int SAMPLE = 100;
            var font = _label.GetThemeFont("font");
            _ascent = font.GetAscent(SAMPLE) / SAMPLE;
            _descent = font.GetDescent(SAMPLE) / SAMPLE;
            _gap = _label.GetThemeConstant("line_spacing") / (float)_label.GetThemeFontSize("font_size");
            if (!_label.HasMeta("text_em"))
            {
                return;
            }
            // The converter exports the face metrics, because a Godot font counts the tallest of its fallbacks.
            var values = _label.GetMeta("text_em").AsGodotDictionary();
            var height = values["height"].AsSingle();
            var face = (font as FontVariation)?.BaseFont ?? font;
            var balance = (face.GetAscent(SAMPLE) - face.GetDescent(SAMPLE)) / SAMPLE;
            _ascent = (height + balance) / 2f;
            _descent = (height - balance) / 2f;
            _gap = values["pitch"].AsSingle() - height;
            _inset = values["inset"].AsSingle();
        }

        /// <summary>Resolves the source text rectangle, which the size of the label exceeds while its content is larger.</summary>
        /// <returns>The rectangle in the coordinates of this control.</returns>
        private Rect2 GetTextArea()
        {
            var parent = _label.GetParentAreaSize();
            var begin = new Vector2(_label.AnchorLeft, _label.AnchorTop) * parent + new Vector2(_label.OffsetLeft, _label.OffsetTop);
            var end = new Vector2(_label.AnchorRight, _label.AnchorBottom) * parent + new Vector2(_label.OffsetRight, _label.OffsetBottom);
            var margins = _label.GetThemeStylebox("normal");
            var shift = Mathf.RoundToInt(_inset * _label.GetThemeFontSize("font_size"));
            var origin = begin - _label.Position - new Vector2(0f, shift) + margins.GetOffset();
            return new Rect2(origin, end - begin - margins.GetMinimumSize());
        }

        /// <summary>Shows a formatted text, or leaves an ordinary one to the label.</summary>
        /// <param name="value">The text assigned by an original controller.</param>
        internal void SetText(string value)
        {
            var plain = TextMarkup.Parse(value, _runs);
            Visible = plain != null;
            _label.VisibleCharacters = plain == null ? -1 : 0;
            _label.Text = plain ?? value;
            QueueRedraw();
        }

        /// <inheritdoc/>
        public override void _Draw()
        {
            if (_runs.Count == 0)
            {
                return;
            }
            var font = _label.GetThemeFont("font");
            var area = GetTextArea();
            var size = ResolveSize(font, area.Size);
            var space = area.Size.Y - Measure(font, size, area.Size.X).Y;
            var top = area.Position.Y + _label.VerticalAlignment switch
            {
                VerticalAlignment.Top => 0f,
                VerticalAlignment.Center => space / 2f + _inset * size,
                _ => space
            };
            var first = 0;
            while (first < _runs.Count)
            {
                var end = GetLineEnd(first);
                var extent = MeasureLine(font, size, area.Size.X, first, end);
                var left = area.Position.X + _label.HorizontalAlignment switch
                {
                    HorizontalAlignment.Center => (area.Size.X - extent.X) / 2f,
                    HorizontalAlignment.Right => area.Size.X - extent.X,
                    _ => 0f
                };
                var baseline = top + _ascent * GetLineSize(size, first, end);
                DrawLine(font, size, area.Size.X, first, end, new Vector2(left, baseline));
                top += GetLineStep(size, extent.Y, first, end);
                first = end;
            }
        }

        /// <summary>Draws the runs of one line.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <param name="size">Resolved size of the label.</param>
        /// <param name="width">Width of the text rectangle.</param>
        /// <param name="first">First run of the line.</param>
        /// <param name="end">First run after the line.</param>
        /// <param name="origin">Left end of the baseline.</param>
        private void DrawLine(Font font, int size, float width, int first, int end, Vector2 origin)
        {
            var advance = 0f;
            for (var i = first; i < end; i++)
            {
                var run = _runs[i];
                advance = run.Position is { } position ? position * width : advance;
                var glyphs = GetGlyphSize(run, size);
                var lift = run.Raised ? _ascent * GetRunSize(run, size) * SuperscriptScale : 0f;
                var color = _label.SelfModulate;
                if (run.Tint is { } tint)
                {
                    color = new Color(tint, Math.Min(tint.A, color.A));
                }
                var start = origin + new Vector2(advance, -lift);
                if (run.Cell <= 0f)
                {
                    DrawGlyphs(font, start, run.Text, glyphs, color);
                }
                else
                {
                    var cell = run.Cell * GetRunSize(run, size);
                    for (var index = 0; index < run.Text.Length; index++)
                    {
                        var character = run.Text[index].ToString();
                        var margin = (cell - font.GetStringSize(character, fontSize: glyphs).X) / 2f;
                        DrawGlyphs(font, start + new Vector2(cell * index + margin, 0f), character, glyphs, color);
                    }
                }
                advance += GetAdvance(font, size, run);
            }
        }

        /// <summary>Draws characters with the shadow and outline of the label, which follow the glyph size.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <param name="start">Left end of the baseline.</param>
        /// <param name="text">Characters without markup.</param>
        /// <param name="size">Glyph size in pixels.</param>
        /// <param name="color">Fill color, whose opacity also applies to the effects.</param>
        private void DrawGlyphs(Font font, Vector2 start, string text, int size, Color color)
        {
            var scale = size / (float)_label.GetThemeFontSize("font_size");
            var shadow = _label.GetThemeColor("font_shadow_color");
            if (shadow.A > 0f)
            {
                var offset = new Vector2(_label.GetThemeConstant("shadow_offset_x"), _label.GetThemeConstant("shadow_offset_y")) * scale;
                var growth = Mathf.RoundToInt(_label.GetThemeConstant("shadow_outline_size") * scale);
                shadow.A *= color.A;
                if (growth > 0)
                {
                    DrawStringOutline(font, start + offset, text, fontSize: size, size: growth, modulate: shadow);
                }
                DrawString(font, start + offset, text, fontSize: size, modulate: shadow);
            }
            var outline = Mathf.RoundToInt(_label.GetThemeConstant("outline_size") * scale);
            if (outline > 0)
            {
                var ring = _label.GetThemeColor("font_outline_color");
                ring.A *= color.A;
                DrawStringOutline(font, start, text, fontSize: size, size: outline, modulate: ring);
            }
            DrawString(font, start, text, fontSize: size, modulate: color);
        }

        /// <summary>Resolves the auto size of the source text with its markup applied.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <param name="area">Size of the text rectangle.</param>
        /// <returns>The size in whole pixels.</returns>
        private int ResolveSize(Font font, Vector2 area)
        {
            if (!_label.HasMeta("size_range"))
            {
                return _label.GetThemeFontSize("font_size");
            }
            var limits = _label.GetMeta("size_range").AsVector2();
            var low = Math.Max(1, Mathf.CeilToInt(limits.X));
            var high = Math.Max(low, Mathf.FloorToInt(limits.Y));
            while (low < high)
            {
                var size = low + (high - low + 1) / 2;
                var extent = Measure(font, size, area.X);
                if (extent.X <= area.X && extent.Y <= area.Y)
                {
                    low = size;
                }
                else
                {
                    high = size - 1;
                }
            }
            return low;
        }

        /// <summary>Measures all lines at one label size.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <param name="size">Label size in pixels.</param>
        /// <param name="width">Width of the text rectangle.</param>
        /// <returns>The widest line and the total height.</returns>
        private Vector2 Measure(Font font, int size, float width)
        {
            var bounds = Vector2.Zero;
            var first = 0;
            while (first < _runs.Count)
            {
                var end = GetLineEnd(first);
                var extent = MeasureLine(font, size, width, first, end);
                var height = end < _runs.Count ? GetLineStep(size, extent.Y, first, end) : extent.Y;
                bounds = new Vector2(Math.Max(bounds.X, extent.X), bounds.Y + height);
                first = end;
            }
            return bounds;
        }

        /// <summary>Measures the runs of one line.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <param name="size">Label size in pixels.</param>
        /// <param name="width">Width of the text rectangle.</param>
        /// <param name="first">First run of the line.</param>
        /// <param name="end">First run after the line.</param>
        /// <returns>The total advance and the height of the tallest run.</returns>
        private Vector2 MeasureLine(Font font, int size, float width, int first, int end)
        {
            var advance = 0f;
            for (var i = first; i < end; i++)
            {
                var run = _runs[i];
                advance = run.Position is { } position ? position * width : advance;
                advance += GetAdvance(font, size, run);
            }
            return new Vector2(advance, (_ascent + _descent) * GetLineSize(size, first, end));
        }

        /// <summary>Gets the font size of the tallest run of a line.</summary>
        /// <param name="size">Label size in pixels.</param>
        /// <param name="first">First run of the line.</param>
        /// <param name="end">First run after the line.</param>
        /// <returns>The size in whole pixels.</returns>
        private int GetLineSize(int size, int first, int end)
        {
            var tallest = 0;
            for (var i = first; i < end; i++)
            {
                tallest = Math.Max(tallest, GetRunSize(_runs[i], size));
            }
            return tallest;
        }

        /// <summary>Gets the distance from the top of a line to the top of the next one with text.</summary>
        /// <param name="size">Label size in pixels.</param>
        /// <param name="height">Height of the line.</param>
        /// <param name="first">First run of the line.</param>
        /// <param name="end">First run after the line.</param>
        /// <returns>The distance, or zero after the last line.</returns>
        private float GetLineStep(int size, float height, int first, int end)
        {
            if (end == _runs.Count)
            {
                return 0f;
            }
            var lines = _runs[end].Line - _runs[first].Line;
            return (height + _gap * size) * lines;
        }

        /// <summary>Finds the end of the line starting at a run.</summary>
        /// <param name="first">First run of the line.</param>
        /// <returns>Index after the last run of the line.</returns>
        private int GetLineEnd(int first)
        {
            var end = first + 1;
            while (end < _runs.Count && _runs[end].Line == _runs[first].Line)
            {
                end++;
            }
            return end;
        }

        /// <summary>Gets the horizontal space taken by a run.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <param name="size">Label size in pixels.</param>
        /// <param name="run">The measured run.</param>
        /// <returns>The advance in canvas units.</returns>
        private static float GetAdvance(Font font, int size, in TextRun run)
        {
            if (run.Cell > 0f)
            {
                return run.Cell * GetRunSize(run, size) * run.Text.Length;
            }
            return font.GetStringSize(run.Text, fontSize: GetGlyphSize(run, size)).X;
        }

        /// <summary>Gets the font size of a run, which also defines its line metrics.</summary>
        /// <param name="run">The run.</param>
        /// <param name="size">Label size in pixels.</param>
        /// <returns>The size in whole pixels.</returns>
        private static int GetRunSize(in TextRun run, int size)
        {
            return Math.Max(1, Mathf.RoundToInt(size * run.Scale));
        }

        /// <summary>Gets the size of the drawn glyphs, which is reduced for superscripts.</summary>
        /// <param name="run">The run.</param>
        /// <param name="size">Label size in pixels.</param>
        /// <returns>The size in whole pixels.</returns>
        private static int GetGlyphSize(in TextRun run, int size)
        {
            var scale = run.Raised ? SuperscriptScale : 1f;
            return Math.Max(1, Mathf.RoundToInt(size * run.Scale * scale));
        }
    }
}
