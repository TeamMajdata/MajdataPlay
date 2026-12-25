using System;
#if GODOT
using Sprite = Godot.Texture2D;
using Color = Godot.Color;
#else
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Skins
{
    public readonly ref struct TapSkin
    {
        public Sprite? Normal { get; init; }
        public Sprite? Each { get; init; }
        public Sprite? Break { get; init; }
        public Sprite? Ex { get; init; }
        public Sprite? Mine { get; init; }
        public Sprite? BreakMine { get; init; }

        public ReadOnlySpan<Sprite?> GuideLines { get; init; }
        public ReadOnlySpan<Color> ExEffects { get; init; }
    }
}
