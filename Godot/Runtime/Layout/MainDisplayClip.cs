#nullable enable
using Godot;
using MajdataPlay.Rendering;
using System;

namespace MajdataPlay.GodotPlayer.Layout
{
    /// <summary>Applies the MainDisplayUiClip boundary to a converted main display and all of its children.</summary>
    internal sealed class MainDisplayClip
    {
        /// <summary>Layout-owned main display.</summary>
        private readonly Control _main;

        /// <summary>Sibling display that main UI must not overdraw.</summary>
        private readonly Control _sub;

        /// <summary>Clips one main display for the lifetime of its scene.</summary>
        /// <param name="main">Converted Main_Display.</param>
        /// <param name="sub">Converted Sub_Display under the same canvas.</param>
        internal MainDisplayClip(Control main, Control sub)
        {
            _main = main;
            _sub = sub;
            // RectMask2D also rejects pointers outside the main rectangle.
            main.ClipContents = true;
            main.Draw += Refresh;
            sub.VisibilityChanged += main.QueueRedraw;
        }

        /// <summary>Gets whether the source installs a clip owner for one of the images below a display.</summary>
        /// <param name="main">Converted Main_Display.</param>
        /// <returns>True when the display contains a QualityUiImage.</returns>
        internal static bool IsRequired(Control main)
        {
            foreach (var node in main.FindChildren("*", nameof(Control), true, false))
            {
                if (node.HasMeta("ui_shader"))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Gets whether this boundary already belongs to a display.</summary>
        /// <param name="main">Main display of the canvas being placed.</param>
        /// <returns>True for the display passed to the constructor.</returns>
        internal bool IsFor(Control main)
        {
            return ReferenceEquals(_main, main);
        }

        /// <summary>Samples the final transforms after Control has published its own rectangle.</summary>
        /// <remarks>The canvas clip follows the node hierarchy, so it also covers panels with an absolute Z index.</remarks>
        private void Refresh()
        {
            var size = _main.Size;
            var padding = 0f;
            var scaled = !Mathf.IsZeroApprox(_sub.Scale.X) && !Mathf.IsZeroApprox(_sub.Scale.Y);
            if (scaled && _sub.IsVisibleInTree())
            {
                var toMain = _main.GetGlobalTransform().AffineInverse() * _sub.GetGlobalTransform();
                var extent = _sub.Size;
                // The shared calculation measures upwards while the canvas axis points down.
                ReadOnlySpan<float> heights =
                [
                    -(toMain * Vector2.Zero).Y,
                    -(toMain * new Vector2(extent.X, 0)).Y,
                    -(toMain * new Vector2(0, extent.Y)).Y,
                    -(toMain * extent).Y
                ];
                padding = MainDisplayUiClipEdge.GetTopPadding(heights, 0, size.Y);
            }
            var area = new Rect2(0, padding, size.X, size.Y - padding);
            RenderingServer.CanvasItemSetCustomRect(_main.GetCanvasItem(), true, area);
        }
    }
}
