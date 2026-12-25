using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
#if GODOT
using Sprite = Godot.Texture2D;
using Color = Godot.Color;
#else
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Skins
{
    public readonly ref struct StarSkin
    {
        public Sprite? Normal { get; init; }
        public Sprite? Double { get; init; }
        public Sprite? Each { get; init; }
        public Sprite? EachDouble { get; init; }
        public Sprite? Break { get; init; }
        public Sprite? BreakDouble { get; init; }
        public Sprite? Ex { get; init; }
        public Sprite? ExDouble { get; init; }

        public Sprite? Mine { get; init; }
        public Sprite? DoubleMine {  get; init; }
        public Sprite? BreakMine {  get; init; }
        public Sprite? BreakDoubleMine {  get; init; }

        public ReadOnlySpan<Sprite?> GuideLines { get; init; }
        public ReadOnlySpan<Color> ExEffects { get; init; }
    }
}
