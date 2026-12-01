using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MajdataPlay.Scenes.Game
{
    public interface INoteTimeProvider
    {
        /// <summary>Gets the chart time of the current frame in seconds.</summary>
        float ThisFrameSec { get; }

        /// <summary>Maps a press received this frame onto the chart time it happened at.</summary>
        /// <param name="inputTicks">The <see cref="MajdataPlay.IO.InputClock"/> timestamp of the press.</param>
        /// <param name="seconds">Receives the chart time the press happened at.</param>
        /// <returns>True when the clock can map the timestamp from the current input snapshot.</returns>
        bool TryGetMusicTimeAt(long inputTicks, out float seconds);
    }
}
