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
    public readonly ref struct TouchHoldSkin
    {
        public ReadOnlySpan<Sprite?> Fans { get; init; }
        public ReadOnlySpan<Sprite?> Fans_Break { get; init; }
        public ReadOnlySpan<Sprite?> Fans_Mine { get; init; }
        public ReadOnlySpan<Sprite?> Fans_Break_Mine { get; init; }
        public Sprite? Boader { get; init; }
        public Sprite? Boader_Break { get; init; }
        public Sprite? Boader_Mine { get; init; }
        public Sprite? Boader_Break_Mine { get; init; }
        public Sprite? Point { get; init; }
        public Sprite? Point_Each { get; init; }
        public Sprite? Point_Break { get; init; }
        public Sprite? Point_Mine { get; init; }
        public Sprite? Point_Break_Mine { get; init; }
        public Sprite? Off { get; init; }

        /// <summary>Selects the same border for pool preparation and gameplay.</summary>
        /// <param name="isBreak">Whether this is a break note.</param>
        /// <param name="isMine">Whether this is a mine.</param>
        /// <returns>The active border sprite for the note variant.</returns>
        internal Sprite? GetBorder(bool isBreak, bool isMine)
        {
            if (isMine)
            {
                return isBreak ? Boader_Break_Mine : Boader_Mine;
            }
            return isBreak ? Boader_Break : Boader;
        }

    }
}
