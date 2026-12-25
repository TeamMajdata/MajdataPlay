#nullable enable
using Cysharp.Text;
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Binds an exported text rectangle to the text property used by the original controllers.</summary>
    internal sealed class SceneText
    {
        /// <summary>The label from the Unity scene or prefab.</summary>
        private readonly Label _label;

        /// <summary>Draws the TextMeshPro markup, created with the first formatted text.</summary>
        private FormattedText? _formatted;

        /// <summary>Adapts the original label without moving or replacing it.</summary>
        /// <param name="label">An exported label.</param>
        internal SceneText(Label label)
        {
            _label = label;
            AllowOverflow(label);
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

        /// <summary>Shows the part of an unwrapped text which exceeds its rectangle, as TextMeshPro does.</summary>
        /// <remarks>
        /// The converter clips every unwrapped label. Without the clip, Godot grows the control to its text, so it must
        /// grow away from the edge or center on which the text is aligned.
        /// </remarks>
        /// <param name="label">A converted label.</param>
        internal static void AllowOverflow(Label label)
        {
            var clips = label.ClipText && label.AutowrapMode == TextServer.AutowrapMode.Off;
            var isTrimmed = label.HasMeta("marquee") || label.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming;
            // Only the placeholders of the input fields use the Truncate mode. A RectMask2D clips its label itself.
            var isMasked = label.Name == "Placeholder" || label.GetParent() is Control { ClipContents: true };
            if (!clips || isTrimmed || isMasked || label is FittedLabel)
            {
                return;
            }
            label.GrowHorizontal = label.HorizontalAlignment switch
            {
                HorizontalAlignment.Center => Control.GrowDirection.Both,
                HorizontalAlignment.Right => Control.GrowDirection.Begin,
                _ => Control.GrowDirection.End
            };
            label.ClipText = false;
        }
    }
}
