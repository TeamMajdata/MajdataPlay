using System;
using System.Runtime.CompilerServices;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Selects whether a binding samples the published control states or the raw per-frame status edges.</summary>
    internal enum UiActionSampling : byte
    {
        /// <summary>Samples <see cref="InputControlState"/>, including delayed click and release completions.</summary>
        ControlState,
        /// <summary>Samples raw previous/current statuses, matching the legacy <c>Is...ClickedInThisFrame</c> queries.</summary>
        RawState
    }
}
