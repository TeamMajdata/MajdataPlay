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
    public readonly ref struct SlideSkin
    {
        public StarSkin Star { get; init; }
        public Sprite? Normal { get; init; }
        public Sprite? Each { get; init; }
        public Sprite? Break { get; init; }
        public Sprite? Mine { get; init; }
        public Sprite? BreakMine { get; init; }
    }
}
