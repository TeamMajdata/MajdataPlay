#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Collects the SpriteRenderer properties consumed in the next canvas draw pass.</summary>
    internal sealed class NoteSprite
    {
        /// <summary>Gets or sets the source skin region selected by the behaviour.</summary>
        internal Texture2D? sprite { get; set; }

        /// <summary>Gets or sets the active state of this individual renderer.</summary>
        internal bool enabled { get; set; }

        /// <summary>Gets or sets the original tint before material processing.</summary>
        internal Color color { get; set; } = Colors.White;

        /// <summary>Gets or sets the active source note material.</summary>
        internal NoteMaterial? sharedMaterial { get; set; }

        /// <summary>Gets the vertex data consumed by the converted Notes/Common shader.</summary>
        /// <remarks>Shining sprites use white modulation. The shader restores white and preserves the source alpha.</remarks>
        internal Color CanvasColor => sharedMaterial switch
        {
            NoteMaterial.Break => new Color(0, 1, 0, color.A),
            NoteMaterial.HoldShine => new Color(0, 0, 1, color.A),
            _ => color
        };

        /// <summary>Gets or sets the original depth inside the Notes object, smaller when nearer.</summary>
        internal float Depth { get; set; }

        /// <summary>Gets or sets the original transform rotation used to orient a native guide star.</summary>
        internal float RotationDegrees { get; set; }

        /// <summary>Gets or sets the clockwise sprite rotation in the canvas plane.</summary>
        internal float CanvasAngle { get; set; }

        /// <summary>Gets or sets the nine-slice size in Unity units.</summary>
        internal Vector2 size { get; set; }

        /// <summary>Gets or sets the source position in the playfield's Y-up coordinate system.</summary>
        internal Vector3 localPosition { get; set; }

        /// <summary>Gets or sets the sprite scale assigned by the original motion callback.</summary>
        internal Vector3 localScale { get; set; } = Vector3.One;
    }
}
