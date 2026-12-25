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
    public struct SpecialTextSkin
    {
        public Sprite? Fast { get; init; }
        public Sprite? Normal { get; init; }
        public Sprite? Late { get; init; }
    }
}
