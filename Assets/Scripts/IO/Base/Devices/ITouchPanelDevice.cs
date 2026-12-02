using System;

namespace MajdataPlay.IO
{
    internal interface ITouchPanelDevice : IGameDevice
    {
        /// <summary>Copies 35 physical sensor slots, including separate C1/C2, without consuming edges.</summary>
        void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff);
        /// <summary>
        /// Copies the <see cref="InputClock"/> timestamp of the first press and release of each sensor slot since the last
        /// frame snapshot.
        /// </summary>
        void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks);
        /// <summary>Reads live state independently of the last frame snapshot.</summary>
        bool IsSensorCurrentlyOn(int index);
    }
}
