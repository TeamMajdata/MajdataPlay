using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.Game
{
    /// <summary>Maps a delivered press against consecutive chart clock samples on the input clock.</summary>
    internal struct MusicTimeMap
    {
        /// <summary>The largest chart time step that can be interpolated, in seconds.</summary>
        private const double MaxMusicStep = 0.5;

        /// <summary>The smallest valid chart rate in chart seconds per input-clock second.</summary>
        private const double MinRate = 0.1;

        /// <summary>The largest valid chart rate in chart seconds per input-clock second.</summary>
        private const double MaxRate = 4;

        /// <summary>The earliest retained anchor, covering input delivered one frame after its original interval.</summary>
        private (long Ticks, float Seconds) _oldest;

        /// <summary>The previous frame's chart clock sample.</summary>
        private (long Ticks, float Seconds) _previous;

        /// <summary>The current frame's chart clock sample.</summary>
        private (long Ticks, float Seconds) _current;

        /// <summary>The input-clock time at which the current frame finished reading input.</summary>
        private long _inputCutoffTicks;

        /// <summary>The frame that can consume the current input snapshot.</summary>
        private ulong _frameId;

        /// <summary>Records a chart clock sample and the latest input time its frame could have read.</summary>
        /// <param name="anchorTicks">The input-clock tick paired with the chart sample, or zero if unavailable.</param>
        /// <param name="musicSeconds">The chart time of the sample.</param>
        /// <param name="frameId">The frame number receiving the input.</param>
        /// <param name="inputCutoffTicks">The latest input tick accepted for mapping this frame.</param>
        internal void Update(long anchorTicks, float musicSeconds, ulong frameId, long inputCutoffTicks)
        {
            var hasValidAnchor = anchorTicks > 0 && inputCutoffTicks >= anchorTicks && float.IsFinite(musicSeconds);
            var next = (hasValidAnchor ? anchorTicks : 0, musicSeconds);
            if (hasValidAnchor && _current.Ticks > 0 && frameId == _frameId + 1 &&
                anchorTicks > _current.Ticks && IsContinuous(_current, next))
            {
                _oldest = _previous;
                _previous = _current;
            }
            else
            {
                _oldest = default;
                _previous = default;
            }

            _current = next;
            _inputCutoffTicks = inputCutoffTicks;
            _frameId = frameId;
        }

        /// <summary>Maps input from the current snapshot using the chart clock samples around its timestamp.</summary>
        /// <param name="pressTicks">The input-clock tick of the press, or zero if unknown.</param>
        /// <param name="frameId">The frame consuming the input.</param>
        /// <param name="musicSec">Receives the mapped chart time or the current sample on failure.</param>
        /// <returns>True when the time is covered by reliable anchors and belongs to the input snapshot.</returns>
        internal bool TryMap(long pressTicks, ulong frameId, out float musicSec)
        {
            musicSec = _current.Seconds;
            if (_previous.Ticks == 0 || frameId != _frameId || pressTicks <= 0 || pressTicks > _inputCutoffTicks)
            {
                return false;
            }

            if (pressTicks >= _previous.Ticks)
            {
                // Input sampling happens after the chart clock sample and can include events later than the anchor.
                musicSec = MapInterval(_previous, _current, pressTicks);
                return true;
            }
            if (_oldest.Ticks == 0 || pressTicks < _oldest.Ticks)
            {
                return false;
            }

            musicSec = MapInterval(_oldest, _previous, pressTicks);
            return true;
        }

        /// <summary>Drops the anchors at a playback discontinuity or clock reset.</summary>
        internal void Clear()
        {
            _oldest = default;
            _previous = default;
            _current = default;
        }

        /// <summary>Checks whether the chart advanced at a plausible rate between adjacent samples.</summary>
        /// <param name="from">The earlier chart clock sample.</param>
        /// <param name="to">The later chart clock sample.</param>
        /// <returns>True when the interval can be used for mapping.</returns>
        private static bool IsContinuous((long Ticks, float Seconds) from, (long Ticks, float Seconds) to)
        {
            var musicStep = (double)to.Seconds - from.Seconds;
            var rate = musicStep / InputClock.SecondsBetween(from.Ticks, to.Ticks);
            return musicStep <= MaxMusicStep && rate >= MinRate && rate <= MaxRate;
        }

        /// <summary>Projects an input tick onto the line through two continuous chart clock samples.</summary>
        /// <param name="from">The earlier chart clock sample.</param>
        /// <param name="to">The later chart clock sample.</param>
        /// <param name="ticks">The input-clock tick of the click.</param>
        /// <returns>The estimated chart time of the click.</returns>
        private static float MapInterval((long Ticks, float Seconds) from, (long Ticks, float Seconds) to, long ticks)
        {
            var fraction = (double)(ticks - from.Ticks) / (to.Ticks - from.Ticks);
            return (float)(from.Seconds + ((double)to.Seconds - from.Seconds) * fraction);
        }
    }
}
