using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
#if GODOT
using Texture = Godot.Texture2D;
#else
using UnityEngine;
#endif
#nullable enable
namespace MajdataPlay
{
    internal readonly struct MaidataAnalyzeResult
    {
        public TimeSpan Length { get; init; }
        public float MaxBPM { get; init; }
        public float MinBPM { get; init; }
        public Texture? LineGraph { get; init; }
    }
}
