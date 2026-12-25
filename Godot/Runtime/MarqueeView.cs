#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Maps TMPMarqueeText's viewport and two runtime text instances to the exported Godot label.</summary>
    internal sealed class MarqueeView
    {
        /// <summary>The source label retains its text, visibility and position throughout scrolling.</summary>
        internal Label Source { get; }

        /// <summary>Sibling strings created only for overflowing text, as in the Unity component.</summary>
        private Label? _main, _copy;

        /// <summary>Holds the tags of the source and draws the text while it does not scroll.</summary>
        private readonly FormattedText _formatted;

        /// <summary>Source child clipping restored when the marquee is disabled.</summary>
        private bool _clip;

        /// <summary>Whether the viewport has replaced its built-in drawing with the two scrolling labels.</summary>
        private bool _prepared;

        /// <summary>The source wrap setting used when the text fits.</summary>
        private TextServer.AutowrapMode _wrap;

        /// <summary>Binds one converted TextMeshPro component.</summary>
        /// <param name="source">The original viewport and text control.</param>
        internal MarqueeView(Label source)
        {
            Source = source;
            _formatted = FormattedText.For(source);
        }

        /// <summary>Gets the source text including its tags.</summary>
        internal string Text => _formatted.Text;

        /// <summary>Measures the unwrapped source with the resolved font and original text size.</summary>
        /// <returns>Ceiling of the preferred width in canvas units, without the characters of the tags.</returns>
        internal float Measure()
        {
            if (_formatted.IsTagged)
            {
                return Mathf.Ceil(_formatted.MeasureWidth());
            }
            var font = Source.GetThemeFont("font");
            var size = Source.GetThemeFontSize("font_size");
            return Mathf.Ceil(font.GetStringSize(Source.Text, fontSize: size).X);
        }

        /// <summary>Sets up the clipping rectangle and the two source text runs.</summary>
        /// <param name="text">Full unmodified title.</param>
        /// <param name="width">Width used for each run by the source component.</param>
        internal void Prepare(string text, float width)
        {
            if (!_prepared)
            {
                _clip = Source.ClipContents;
                _wrap = Source.AutowrapMode;
                _prepared = true;
            }
            _formatted.Suspend(true);
            Source.ClipContents = true;
            Source.AutowrapMode = TextServer.AutowrapMode.Off;
            _main ??= CreateChildText("Marquee Text");
            _copy ??= CreateChildText("Marquee Copy");
            Sync(_main, text, width);
            Sync(_copy, text, width);
        }

        /// <summary>Restores the original short text or disabled source and hides both copies.</summary>
        internal void Restore()
        {
            if (!_prepared)
            {
                return;
            }
            _formatted.Suspend(false);
            Source.ClipContents = _clip;
            Source.AutowrapMode = _wrap;
            _main?.Hide();
            _copy?.Hide();
            _prepared = false;
        }

        /// <summary>Places the two runs at the offsets computed by the shared scroll clock.</summary>
        /// <param name="offset">Current distance traveled.</param>
        /// <param name="distance">Original text width plus its configured end gap.</param>
        internal void Move(float offset, float distance)
        {
            if (_main != null && _copy != null)
            {
                _main.Position = new Vector2(-offset, 0f);
                _copy.Position = new Vector2(distance - offset, 0f);
            }
        }

        /// <summary>Instantiates the child label used by the source's CreateChildText method.</summary>
        /// <param name="name">Name assigned by TMPMarqueeText.</param>
        /// <returns>A passive child clipped by the original label.</returns>
        private Label CreateChildText(string name)
        {
            var label = new Label
            {
                Name = name,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ClipText = true
            };
            foreach (var key in new[] { "text_em", "bold" })
            {
                if (Source.HasMeta(key))
                {
                    label.SetMeta(key, Source.GetMeta(key));
                }
            }
            Source.AddChild(label);
            return label;
        }

        /// <summary>Copies the authored text style whenever the source title or viewport changes.</summary>
        /// <param name="label">Child string to synchronize.</param>
        /// <param name="text">Full source title including its tags.</param>
        /// <param name="width">Preferred width of one run.</param>
        private void Sync(Label label, string text, float width)
        {
            label.AddThemeFontOverride("font", Source.GetThemeFont("font"));
            label.AddThemeFontSizeOverride("font_size", Source.GetThemeFontSize("font_size"));
            foreach (var name in new[] { "font_color", "font_outline_color", "font_shadow_color" })
            {
                label.AddThemeColorOverride(name, Source.GetThemeColor(name));
            }
            foreach (var name in new[] { "line_spacing", "outline_size", "shadow_offset_x", "shadow_offset_y", "shadow_outline_size" })
            {
                label.AddThemeConstantOverride(name, Source.GetThemeConstant(name));
            }
            label.HorizontalAlignment = Source.HorizontalAlignment;
            label.VerticalAlignment = Source.VerticalAlignment;
            label.SelfModulate = Source.SelfModulate;
            FormattedText.For(label).SetText(text);
            label.Size = new Vector2(width, Source.Size.Y);
            label.Show();
        }
    }
}
