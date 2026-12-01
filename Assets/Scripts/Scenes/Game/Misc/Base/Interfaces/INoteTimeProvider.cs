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

        /// <summary>Maps an <see cref="MajdataPlay.IO.InputClock"/> timestamp onto the chart time of the current frame.</summary>
        /// <param name="inputTicks">The timestamp of the press.</param>
        /// <param name="seconds">Receives the chart time the press happened at.</param>
        /// <returns>True when the timestamp belongs to the current frame and could be mapped.</returns>
        bool TryGetMusicTimeAt(long inputTicks, out float seconds);
    }
}
