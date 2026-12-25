#nullable enable
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Fits a TextMeshPro auto-sized label within its converted rectangle and original size limits.</summary>
    public sealed partial class FittedLabel : Label
    {
        /// <summary>Smallest whole-pixel size allowed by the source text.</summary>
        private int _minimum;

        /// <summary>Largest whole-pixel size allowed by the source text.</summary>
        private int _maximum;

        /// <summary>Last measured string, retained only while its layout is current.</summary>
        private string? _measured;

        /// <summary>Last measured local rectangle.</summary>
        private Vector2 _bounds;

        /// <summary>Last measured wrapping mode, which a marquee or controller can change.</summary>
        private TextServer.AutowrapMode _wrapping;

        /// <summary>Original line metrics, available once the label is ready.</summary>
        private TextMetrics? _metrics;

        /// <summary>Captures the source limits when the template joins its canvas.</summary>
        public override void _Ready()
        {
            var limits = GetMeta("size_range").AsVector2();
            _minimum = Math.Max(1, Mathf.CeilToInt(limits.X));
            _maximum = Math.Max(_minimum, Mathf.FloorToInt(limits.Y));
            _metrics = new TextMetrics(this);
            Fit(_metrics);
        }

        /// <summary>Rechecks text changed by controller bindings without polling idle labels.</summary>
        public override void _Draw()
        {
            if (_metrics != null)
            {
                Fit(_metrics);
            }
        }

        /// <summary>Resolves the text rectangle, which Size exceeds while a fallback font's line box is taller.</summary>
        /// <returns>The converted rectangle without the original text margins.</returns>
        private Vector2 GetTextArea()
        {
            var parent = GetParentAreaSize();
            var width = (AnchorRight - AnchorLeft) * parent.X + OffsetRight - OffsetLeft;
            var height = (AnchorBottom - AnchorTop) * parent.Y + OffsetBottom - OffsetTop;
            return new Vector2(width, height) - GetThemeStylebox("normal").GetMinimumSize();
        }

        /// <summary>Resolves the largest available size whose shaped glyphs fit the source rectangle.</summary>
        /// <param name="metrics">Metrics of this label.</param>
        private void Fit(TextMetrics metrics)
        {
            var bounds = GetTextArea();
            var value = Text;
            if (bounds == _bounds && value == _measured && AutowrapMode == _wrapping)
            {
                return;
            }
            _bounds = bounds;
            _measured = value;
            _wrapping = AutowrapMode;
            var width = _wrapping == TextServer.AutowrapMode.Off ? -1f : bounds.X;
            var low = _minimum;
            var high = _maximum;
            while (low < high)
            {
                var size = low + (high - low + 1) / 2;
                var extent = metrics.Measure(value, size, width);
                if (extent.X <= bounds.X && extent.Y <= bounds.Y)
                {
                    low = size;
                }
                else
                {
                    high = size - 1;
                }
            }
            metrics.Apply(low);
        }
    }
}
