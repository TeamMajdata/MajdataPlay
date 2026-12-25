#nullable enable
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Resizes a converted panel around its text like its ContentSizeFitter and layout group.</summary>
    internal sealed class ContentFitter
    {
        /// <summary>ContentSizeFitter.FitMode.PreferredSize.</summary>
        private const int PREFERRED_SIZE = 2;

        /// <summary>Panel whose rectangle follows the text.</summary>
        private readonly Control _panel;

        /// <summary>The panel's only text child.</summary>
        private readonly Control _text;

        /// <summary>Line metrics for a plain label, or null for tagged text.</summary>
        private readonly TextMetrics? _metrics;

        /// <summary>Exported fit mode of both axes.</summary>
        private readonly Vector2I _axes;

        /// <summary>Exported left, top, right and bottom layout padding.</summary>
        private readonly Vector4 _padding;

        /// <summary>Observes text changes through the child's redraws.</summary>
        /// <param name="panel">A converted panel with exported fitter values.</param>
        internal ContentFitter(Control panel)
        {
            _panel = panel;
            _text = panel.GetChild<Control>(0);
            _axes = panel.GetMeta("content_fit").AsVector2I();
            _padding = panel.GetMeta("content_padding").AsVector4();
            if (_text is Label label)
            {
                _metrics = new TextMetrics(label);
            }
            _text.Draw += Fit;
        }

        /// <summary>Applies the preferred text size while keeping the panel's pivot in place.</summary>
        private void Fit()
        {
            var preferred = GetPreferredSize();
            if (_axes.X == PREFERRED_SIZE)
            {
                var width = preferred.X + _padding.X + _padding.Z;
                var change = width - (_panel.OffsetRight - _panel.OffsetLeft);
                if (!Mathf.IsZeroApprox(change))
                {
                    _panel.OffsetLeft -= change * _panel.PivotOffsetRatio.X;
                    _panel.OffsetRight += change * (1f - _panel.PivotOffsetRatio.X);
                    _text.OffsetRight += change;
                    TextMetrics.RedrawAfterDraw(_text);
                }
            }
            if (_axes.Y == PREFERRED_SIZE)
            {
                var height = preferred.Y + _padding.Y + _padding.W;
                var change = height - (_panel.OffsetBottom - _panel.OffsetTop);
                if (!Mathf.IsZeroApprox(change))
                {
                    _panel.OffsetTop -= change * _panel.PivotOffsetRatio.Y;
                    _panel.OffsetBottom += change * (1f - _panel.PivotOffsetRatio.Y);
                    _text.OffsetBottom += change;
                    TextMetrics.RedrawAfterDraw(_text);
                }
            }
        }

        /// <summary>Measures the text without wrapping, as TextMeshPro does for its preferred width.</summary>
        /// <returns>Preferred size, rounded up so that a wrapping label keeps its single line.</returns>
        /// <exception cref="InvalidOperationException">The exported child is not a supported text control.</exception>
        private Vector2 GetPreferredSize()
        {
            if (_text is Label label && _metrics != null)
            {
                var size = _metrics.Measure(label.Text, label.GetThemeFontSize("font_size"));
                return new Vector2(Mathf.Ceil(size.X), size.Y);
            }
            if (_text is RichTextLabel tagged)
            {
                return new Vector2(tagged.GetContentWidth(), tagged.GetContentHeight());
            }
            throw new InvalidOperationException($"Unexpected fitted content {_text.GetClass()}.");
        }
    }
}
