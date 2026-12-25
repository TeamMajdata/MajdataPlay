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
            return text;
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
            var size = ResolveSize(font);
            var spacing = _label.GetThemeConstant("line_spacing");
            var top = Size.Y - Measure(font, size).Y;
            top = _label.VerticalAlignment switch
            {
                VerticalAlignment.Top => 0f,
                VerticalAlignment.Center => top / 2f,
                _ => top
            };
            var first = 0;
            while (first < _runs.Count)
            {
                var end = GetLineEnd(first);
                var extent = MeasureLine(font, size, first, end);
                var left = _label.HorizontalAlignment switch
                {
                    HorizontalAlignment.Center => (Size.X - extent.X) / 2f,
                    HorizontalAlignment.Right => Size.X - extent.X,
                    _ => 0f
                };
                DrawLine(font, size, first, end, new Vector2(left, top + GetAscent(font, size, first, end)));
                var next = end < _runs.Count ? _runs[end].Line - _runs[first].Line : 0;
                top += (extent.Y + spacing) * next;
                first = end;
            }
        }

        /// <summary>Draws the runs of one line.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <param name="size">Resolved size of the label.</param>
        /// <param name="first">First run of the line.</param>
        /// <param name="end">First run after the line.</param>
        /// <param name="origin">Left end of the baseline.</param>
        private void DrawLine(Font font, int size, int first, int end, Vector2 origin)
        {
            var advance = 0f;
            for (var i = first; i < end; i++)
            {
                var run = _runs[i];
                advance = run.Position is { } position ? position * Size.X : advance;
                var glyphs = GetGlyphSize(run, size);
                var lift = run.Raised ? font.GetAscent(GetRunSize(run, size)) * SuperscriptScale : 0f;
                var color = _label.SelfModulate;
                if (run.Tint is { } tint)
                {
                    color = new Color(tint, Math.Min(tint.A, color.A));
                }
                var start = origin + new Vector2(advance, -lift);
                if (run.Cell <= 0f)
                {
                    DrawString(font, start, run.Text, fontSize: glyphs, modulate: color);
                }
                else
                {
                    var cell = run.Cell * GetRunSize(run, size);
                    for (var index = 0; index < run.Text.Length; index++)
                    {
                        var character = run.Text[index].ToString();
                        var margin = (cell - font.GetStringSize(character, fontSize: glyphs).X) / 2f;
                        DrawString(font, start + new Vector2(cell * index + margin, 0f), character, fontSize: glyphs, modulate: color);
                    }
                }
                advance += GetAdvance(font, size, run);
            }
        }

        /// <summary>Resolves the auto size of the source text with its markup applied.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <returns>The size in whole pixels.</returns>
        private int ResolveSize(Font font)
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
                var extent = Measure(font, size);
                if (extent.X <= Size.X && extent.Y <= Size.Y)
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
        /// <returns>The widest line and the total height.</returns>
        private Vector2 Measure(Font font, int size)
        {
            var spacing = _label.GetThemeConstant("line_spacing");
            var bounds = Vector2.Zero;
            var first = 0;
            while (first < _runs.Count)
            {
                var end = GetLineEnd(first);
                var extent = MeasureLine(font, size, first, end);
                var next = end < _runs.Count ? _runs[end].Line - _runs[first].Line : 0;
                var height = next > 0 ? (extent.Y + spacing) * next : extent.Y;
                bounds = new Vector2(Math.Max(bounds.X, extent.X), bounds.Y + height);
                first = end;
            }
            return bounds;
        }

        /// <summary>Measures the runs of one line.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <param name="size">Label size in pixels.</param>
        /// <param name="first">First run of the line.</param>
        /// <param name="end">First run after the line.</param>
        /// <returns>The total advance and the height of the tallest run.</returns>
        private Vector2 MeasureLine(Font font, int size, int first, int end)
        {
            var advance = 0f;
            var descent = 0f;
            for (var i = first; i < end; i++)
            {
                var run = _runs[i];
                advance = run.Position is { } position ? position * Size.X : advance;
                advance += GetAdvance(font, size, run);
                descent = Math.Max(descent, font.GetDescent(GetRunSize(run, size)));
            }
            return new Vector2(advance, GetAscent(font, size, first, end) + descent);
        }

        /// <summary>Gets the distance from the top of a line to its baseline.</summary>
        /// <param name="font">Font with the source fallbacks.</param>
        /// <param name="size">Label size in pixels.</param>
        /// <param name="first">First run of the line.</param>
        /// <param name="end">First run after the line.</param>
        /// <returns>The ascent of the tallest run.</returns>
        private float GetAscent(Font font, int size, int first, int end)
        {
            var ascent = 0f;
            for (var i = first; i < end; i++)
            {
                ascent = Math.Max(ascent, font.GetAscent(GetRunSize(_runs[i], size)));
            }
            return ascent;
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
