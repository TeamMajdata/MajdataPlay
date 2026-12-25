#nullable enable
using Godot;
using MajdataPlay.Settings;

namespace MajdataPlay.GodotPlayer.Layout
{
    /// <summary>Applies the original ScreenPos layout to converted controls in Godot canvas coordinates.</summary>
    internal sealed class DisplayLayout
    {
        /// <summary>The original layout inputs for the last applied frame.</summary>
        private ScreenPosCanvasLayoutInput _input;

        /// <summary>Logical viewport size before adjusting display transforms.</summary>
        private Vector2 _visible;

        /// <summary>The geometry calculated by the linked Unity source.</summary>
        private ScreenPosCanvasLayout _layout;

        /// <summary>Boundary between the displays of the active scene canvas.</summary>
        private MainDisplayClip? _clip;

        /// <summary>Maps the source canvas to Godot's resolution-independent viewport.</summary>
        internal Vector2 Scale => _visible / _layout.CanvasSize;

        /// <summary>Recalculates the layout only when display options or window dimensions change.</summary>
        /// <param name="window">The output window containing the converted canvases.</param>
        /// <param name="reference">Unity's original unscaled reference resolution.</param>
        /// <param name="options">Current shared display settings.</param>
        /// <returns>True when the display positions or sizes may have changed.</returns>
        internal bool Refresh(Window window, Vector2I reference, RenderingOptions options)
        {
#if GODOT_ANDROID
            var size = Platform.Android.AndroidDisplay.ViewSize;
#else
            var size = window.Size;
#endif
            var visible = window.GetVisibleRect().Size;
            if (size.X <= 0 || size.Y <= 0 || visible.X <= 0 || visible.Y <= 0)
            {
                return false;
            }
            var input = new ScreenPosCanvasLayoutInput(size.X, size.Y, reference,
                options.MainScreenTransform, options.MainScreenOffset, options.MainScreenScale,
                options.SubDisplayOffset, options.SubDisplayScale);
            if (input.Equals(_input) && visible == _visible)
            {
                return false;
            }
            _input = input;
            _visible = visible;
            _layout = ScreenPosCanvasLayout.Calculate(input);
            options.MainScreenCachedScreenCenterY = _layout.ScreenCenterY;
            return true;
        }

        /// <summary>Applies the same layout to a foreground, transition or background canvas.</summary>
        /// <param name="canvas">A converted canvas with ScreenPosCanvasLayoutApplier.</param>
        internal void Apply(Control canvas)
        {
            // The Unity scaler owns the entire root rectangle. Remove Godot's
            // automatic stretch before publishing its calculated reference size.
            canvas.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
            canvas.PivotOffsetRatio = Vector2.Zero;
            canvas.PivotOffset = Vector2.Zero;
            canvas.Size = _layout.CanvasSize;
            canvas.Position = Vector2.Zero;
            canvas.Scale = Scale;
            var main = canvas.GetNodeOrNull<Control>("Main_Display");
            if (main != null)
            {
                main.Scale = Vector2.One;
                Place(main, _layout.MainDisplayPosition);
            }
            if (canvas.GetNodeOrNull<Control>("Sub_Display") is { } sub)
            {
                sub.Scale = Vector2.One * _layout.SubDisplayScale;
                Place(sub, _layout.SubDisplayPosition);
                if (main != null)
                {
                    RefreshClip(main, sub);
                }
            }
            ApplyCover(canvas.GetNodeOrNull<Control>("Sub_Cover"), _layout.SubCover);
            ApplyCover(canvas.GetNodeOrNull<Control>("Sub_Cover_Bottom"), _layout.SubCoverBottom);
            ApplyCover(canvas.GetNodeOrNull<Control>("Sub_Cover_Top"), _layout.SubCoverTop);
        }

        /// <summary>Installs the original main-display boundary once per scene and follows later layout changes.</summary>
        /// <param name="main">Placed main display.</param>
        /// <param name="sub">Placed sibling sub display.</param>
        private void RefreshClip(Control main, Control sub)
        {
            if (_clip?.IsFor(main) != true && MainDisplayClip.IsRequired(main))
            {
                _clip = new MainDisplayClip(main, sub);
            }
            main.QueueRedraw();
        }

        /// <summary>Resizes a cover and accounts for the original sprite's flip and pivot.</summary>
        /// <param name="cover">A cover if the source scene contained it.</param>
        /// <param name="area">Bottom-center rectangle returned by the shared calculator.</param>
        private void ApplyCover(Control? cover, Rect2 area)
        {
            if (cover == null)
            {
                return;
            }
            var scale = cover.Scale;
            if (Mathf.IsZeroApprox(scale.X) || Mathf.IsZeroApprox(scale.Y))
            {
                return;
            }
            cover.Size = area.Size / scale.Abs();
            var pivot = cover.PivotOffsetRatio;
            pivot.Y = 1 - pivot.Y;
            Place(cover, ScreenPosCanvasLayout.GetCoverPivotPosition(area, pivot, scale));
        }

        /// <summary>Converts a bottom-center pivot position to the top-left control origin.</summary>
        /// <param name="control">The original display or cover.</param>
        /// <param name="point">Position in the original root canvas.</param>
        private void Place(Control control, Vector2 point)
        {
            var size = _layout.CanvasSize;
            var pivot = new Vector2(size.X / 2 + point.X, size.Y - point.Y);
            control.Position = pivot - control.Size * control.PivotOffsetRatio - control.PivotOffset;
        }
    }
}
