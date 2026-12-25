#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Adapts the original RectTransform and RawImage operations used by the judgment timing gauge.</summary>
    internal sealed class SceneGauge
    {
        /// <summary>Gets the converted scale or cursor control.</summary>
        internal Control gameObject { get; }

        /// <summary>Sets the normalized horizontal anchor used by a Slider's fill rectangle.</summary>
        internal float value
        {
            set => gameObject.AnchorRight = Mathf.Clamp(value, 0f, 1f);
        }

        /// <summary>Updates the source graphic's visibility.</summary>
        internal bool enabled
        {
            set => gameObject.Visible = value;
        }

        /// <summary>Applies the source fade to the graphic without affecting sibling scales.</summary>
        internal Color color
        {
            set => gameObject.SelfModulate = value;
        }

        /// <summary>Positions the graphic relative to its original anchors with Unity's upward Y axis.</summary>
        internal Vector2 anchoredPosition
        {
            set
            {
                var anchors = new Vector2(gameObject.AnchorLeft, gameObject.AnchorTop);
                var origin = gameObject.GetParent<Control>().Size * anchors;
                var pivot = gameObject.PivotOffsetRatio * gameObject.Size;
                gameObject.Position = origin - pivot + new Vector2(value.X, -value.Y);
            }
        }

        /// <summary>Binds the control exported from the gauge hierarchy.</summary>
        /// <param name="graphic">The original cursor or scale.</param>
        internal SceneGauge(Control graphic)
        {
            gameObject = graphic;
        }

        /// <summary>Draws the latest visible sample in front of the preceding ones.</summary>
        internal void SetAsLastSibling()
        {
            gameObject.GetParent().MoveChild(gameObject, -1);
        }
    }
}
