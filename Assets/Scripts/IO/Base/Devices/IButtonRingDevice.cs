using System;

namespace MajdataPlay.IO
{
    internal interface IButtonRingDevice : IGameDevice
    {
        /// <summary>Copies the 12-button frame snapshot without consuming its latched edges.</summary>
        void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff);
        /// <summary>
        /// Copies the <see cref="InputClock"/> timestamp of the first press and release of each button since the last frame
        /// snapshot.
        /// </summary>
        void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks);
        /// <summary>Reads live state independently of the last frame snapshot.</summary>
        bool IsButtonCurrentlyOn(int index);
    }
}
