#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Retains the SpriteRenderer choice until the converted judgment layer draws it.</summary>
    internal struct JudgmentSprite
    {
        /// <summary>The current source atlas texture or null when the renderer is off.</summary>
        internal Texture2D? sprite { get; set; }
    }
}
