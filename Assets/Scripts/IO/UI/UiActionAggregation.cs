using System;
using System.Runtime.CompilerServices;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Selects how simultaneous sources of one action are merged.</summary>
    internal enum UiActionAggregation : byte
    {
        /// <summary>Presses on the first source and releases only when every source is released; overlap and relay do not retrigger.</summary>
        LatchedAny,
        /// <summary>Every source contributes independent press and release pulses, merged within one frame.</summary>
        PerSource
    }
}
