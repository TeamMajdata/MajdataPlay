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

        /// <summary>Captures the source limits when the template joins its canvas.</summary>
        public override void _Ready()
        {
            var limits = GetMeta("size_range").AsVector2();
            _minimum = Math.Max(1, Mathf.CeilToInt(limits.X));
            _maximum = Math.Max(_minimum, Mathf.FloorToInt(limits.Y));
            Fit();
        }

        /// <summary>Rechecks text changed by controller bindings without polling idle labels.</summary>
        public override void _Draw()
        {
            if (_minimum > 0)
            {
                Fit();
            }
        }

        /// <summary>Resolves the largest available size whose shaped glyphs fit the source rectangle.</summary>
        private void Fit()
        {
            var bounds = Size;
            var value = Text;
            if (bounds == _bounds && value == _measured)
            {
                return;
            }
            _bounds = bounds;
            _measured = value;
            var font = GetThemeFont("font");
            var low = _minimum;
            var high = _maximum;
            while (low < high)
            {
                var size = low + (high - low + 1) / 2;
                var extent = font.GetMultilineStringSize(value, fontSize: size);
                if (extent.X <= bounds.X && extent.Y <= bounds.Y)
                {
                    low = size;
                }
                else
                {
                    high = size - 1;
                }
            }
            if (GetThemeFontSize("font_size") != low)
            {
                AddThemeFontSizeOverride("font_size", low);
            }
        }
    }
}
