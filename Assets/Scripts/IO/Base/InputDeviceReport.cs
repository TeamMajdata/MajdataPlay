using System;

namespace MajdataPlay.IO
{
    /// <summary>A single channel transition reported by an input source.</summary>
    internal readonly struct InputDeviceReport
    {
        /// <summary>Gets the channel index of the report.</summary>
        public int Index { get; init; }
        /// <summary>Gets the state the channel reported.</summary>
        public SwitchStatus State { get; init; }
        /// <summary>
        /// Gets the <see cref="InputClock"/> timestamp of the first observation of <see cref="State"/>, or zero when the
        /// source cannot date the transition.
        /// </summary>
        public long Timestamp { get; init; }
    }
}
