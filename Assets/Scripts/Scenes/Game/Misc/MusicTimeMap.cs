using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.Game
{
    /// <summary>
    /// Maps a press timestamp onto the chart time it happened at, using the anchors of two consecutive frames.
    /// </summary>
    /// <remarks>
    /// The frame only knows the chart time at its own boundary. Between two boundaries the chart time advances at the
    /// rate measured from the previous frame, so a press that happened before the current frame is placed backwards from
    /// the current anchor. The result is clamped to the interval the previous frame covered, which keeps a seek, a pause
    /// or a clock reset from producing a value outside the frame that observed the press.
    /// </remarks>
    internal struct MusicTimeMap
    {
        /// <summary>The largest chart time step between two anchors that still counts as normal playback, in seconds.</summary>
        private const double MaxMusicStep = 0.5;

        /// <summary>The smallest chart rate that still counts as normal playback, in chart seconds per real second.</summary>
        private const double MinRate = 0.1;

        /// <summary>The largest chart rate that still counts as normal playback, in chart seconds per real second.</summary>
        private const double MaxRate = 4;

        private long _qpcNow;
        private long _qpcPrev;
        private float _musicNow;
        private float _musicPrev;
        private double _rate;
        private ulong _frameId;
        private bool _valid;

        /// <summary>Records the anchor of a frame and measures the chart rate against the previous anchor.</summary>
        /// <param name="qpcNow">The <see cref="InputClock"/> timestamp of the frame.</param>
        /// <param name="musicNow">The chart time of the frame in seconds.</param>
        /// <param name="frameId">The frame counter of the frame.</param>
        internal void Update(long qpcNow, float musicNow, ulong frameId)
        {
            if (_valid && frameId == _frameId + 1 && qpcNow > _qpcNow)
            {
                var wallSeconds = InputClock.SecondsBetween(_qpcNow, qpcNow);
                var musicSeconds = musicNow - _musicNow;
                if (wallSeconds > 0 && musicSeconds > 0 && musicSeconds <= MaxMusicStep)
                {
                    var rate = musicSeconds / wallSeconds;
                    if (rate >= MinRate && rate <= MaxRate)
                    {
                        _qpcPrev = _qpcNow;
                        _musicPrev = _musicNow;
                        _rate = rate;
                        _qpcNow = qpcNow;
                        _musicNow = musicNow;
                        _frameId = frameId;
                        return;
                    }
                }
            }

            // A new chain, such as the first frame, a pause, a seek or a dropped run of frames: keep the anchor but make
            // the previous boundary equal to it so that the clamp yields the frame time itself.
            _qpcPrev = qpcNow;
            _musicPrev = musicNow;
            _rate = 1;
            _qpcNow = qpcNow;
            _musicNow = musicNow;
            _frameId = frameId;
            _valid = true;
        }

        /// <summary>Maps a press timestamp of the current frame onto the chart time it happened at.</summary>
        /// <param name="pressTicks">The <see cref="InputClock"/> timestamp of the press, or zero when unknown.</param>
        /// <param name="frameId">The frame counter of the frame that is judging the press.</param>
        /// <param name="musicSec">Receives the chart time of the press.</param>
        /// <returns>
        /// True when the timestamp could be mapped; false when it is unknown, was recorded after the anchor or belongs to
        /// an older frame, in which case <paramref name="musicSec"/> is the current frame time.
        /// </returns>
        internal bool TryMap(long pressTicks, ulong frameId, out float musicSec)
        {
            musicSec = _musicNow;
            if (!_valid || frameId != _frameId || pressTicks == 0 || pressTicks > _qpcNow)
            {
                return false;
            }

            var backSeconds = InputClock.SecondsBetween(pressTicks, _qpcNow);
            var mapped = _musicNow - (backSeconds * _rate);
            if (mapped < _musicPrev)
            {
                mapped = _musicPrev;
            }
            if (mapped > _musicNow)
            {
                mapped = _musicNow;
            }
            musicSec = (float)mapped;
            return true;
        }

        /// <summary>Drops the anchors so that the next update starts a new chain.</summary>
        internal void Clear()
        {
            _valid = false;
        }
    }
}
