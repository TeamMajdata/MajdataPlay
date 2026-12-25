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
    public readonly ref struct EachLineSkin
    {
        public ReadOnlySpan<Sprite?> EachGuideLines { get; init; }
    }
}
