using System;
#if GODOT
using Color = MajdataPlay.GodotPlayer.LedColor;
#else
using UnityEngine;
#endif

namespace MajdataPlay.IO
{
    internal interface ILedDevice : IGameDevice
    {
        /// <summary>Buffers eight ring colors and cabinet brightness for the device's I/O worker.</summary>
        void WriteLeds(ReadOnlySpan<Color> colors, byte cabinetBrightness);
    }
}
