#nullable enable
using Cysharp.Text;
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Binds an exported text rectangle to the text property used by the original controllers.</summary>
    internal sealed class SceneText
    {
        /// <summary>The label from the Unity scene or prefab.</summary>
        private readonly Label _label;

        /// <summary>Draws the TextMeshPro markup, created with the first formatted text.</summary>
        private FormattedText? _formatted;

        /// <summary>The original maximum font size for this rectangle.</summary>
        private readonly int _fontSize;

        /// <summary>Adapts the original label without moving or replacing it.</summary>
        /// <param name="label">An exported label.</param>
        internal SceneText(Label label)
        {
            _label = label;
            _fontSize = label.GetThemeFontSize("font_size");
        }

        /// <summary>Gets the associated control for activation from source components.</summary>
        internal Control gameObject => _label;

        /// <summary>Applies enabled state to the individual source text component.</summary>
        internal bool enabled
        {
            set => _label.Visible = value;
        }

        /// <summary>Gets the visible text of the converted label, or sets a text with optional TextMeshPro tags.</summary>
        internal string text
        {
            get => _label.Text;
            set => SetMarkup(value);
        }

        /// <summary>Gets or sets the original message tint.</summary>
        internal Color color
        {
            get => _label.SelfModulate;
            set
            {
                _label.SelfModulate = value;
                _formatted?.QueueRedraw();
            }
        }

        /// <summary>Copies an original ZString counter buffer into a native Godot label.</summary>
        /// <param name="builder">The reusable formatter owned by the counter.</param>
        internal void SetText(in Utf16ValueStringBuilder builder)
        {
            var segment = builder.AsArraySegment();
            SetCharArray(segment.Array, segment.Offset, segment.Count);
        }

        /// <summary>Displays the supplied segment without retaining the shared formatter's buffer.</summary>
        /// <param name="characters">The original UTF-16 buffer.</param>
        /// <param name="offset">Zero-based first character index.</param>
        /// <param name="count">Number of characters to present.</param>
        internal void SetCharArray(char[]? characters, int offset, int count)
        {
            SetMarkup(characters == null ? string.Empty : new string(characters, offset, count));
        }

        /// <summary>Shows plain text through the label and tagged text through the formatted renderer.</summary>
        /// <param name="value">The text assigned by an original controller.</param>
        private void SetMarkup(string value)
        {
            if (_formatted == null)
            {
                if (!value.Contains('<') || _label.HasMeta("marquee"))
                {
                    _label.Text = value;
                    return;
                }
                _formatted = FormattedText.Attach(_label);
            }
            _formatted.SetText(value);
        }

        /// <summary>Fits a translated single line in the same width as its source text rectangle.</summary>
        /// <param name="value">The localized text to display.</param>
        internal void Fit(string value)
        {
            if (_label is FittedLabel || _label.HasMeta("marquee"))
            {
                _label.Text = value;
                return;
            }
            var width = _label.Size.X;
            var font = _label.GetThemeFont("font");
            var length = font.GetStringSize(value, fontSize: _fontSize).X;
            var size = length > width ? Math.Max(1, (int)(_fontSize * width / length)) : _fontSize;
            _label.AddThemeFontSizeOverride("font_size", size);
            _label.Text = value;
        }
    }
}
