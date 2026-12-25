using Cysharp.Threading.Tasks;
using MajdataPlay.Utils;
using System;
using System.Threading;
using System.Threading.Tasks;
#if !GODOT
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Timer
{
    public sealed class UnityTimeProvider : ITimeProvider
    {
        public BuiltInTimeProvider Type { get; } = BuiltInTimeProvider.Unity;
        public long Ticks { get; private set; } = 0;

        public void OnPreUpdate()
        {
#if GODOT
            Ticks = (long)Godot.Time.GetTicksUsec() * TimeSpan.TicksPerMicrosecond;
#else
            Ticks = TimeSpan.FromSeconds(Time.unscaledTimeAsDouble).Ticks;
#endif
        }
    }
}
