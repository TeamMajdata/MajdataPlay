using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
#if GODOT
using Sprite = Godot.Texture2D;
#else
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Skins
{
    public readonly ref struct WifiSkin
    {
        public StarSkin Star { get; init; }
        public ReadOnlySpan<Sprite?> Normal { get; init; }
        public ReadOnlySpan<Sprite?> Each { get; init; }
        public ReadOnlySpan<Sprite?> Break { get; init; }
        public ReadOnlySpan<Sprite?> Mine { get; init; }
        public ReadOnlySpan<Sprite?> BreakMine { get; init; }
    }
}
