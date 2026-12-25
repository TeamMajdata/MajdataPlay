#if UNITY_ANDROID || GODOT_ANDROID || UNITY_EDITOR || (GODOT && DEBUG)
using MajdataPlay.IO;
using System;

#nullable enable
namespace MajdataPlay.Timer
{
    /// <summary>Samples the start of one BassSimple playback without changing the clock or seeking either stream.</summary>
    internal sealed class AudioSyncTrace
    {
        /// <summary>Frame time of the first observation.</summary>
        private double _start = double.NaN;
        /// <summary>Next periodic report, with higher resolution around the end of the pre-roll.</summary>
        private double _nextReport;
        /// <summary>Earliest time to report another exceptional frame.</summary>
        private double _nextEvent;
        /// <summary>Previous frame time, in the gameplay timer domain.</summary>
        private double _lastWall = double.NaN;
        /// <summary>Previous corrected audio position, or NaN if it was unavailable.</summary>
        private double _lastHeard = double.NaN;
        /// <summary>Whether the previous frame already exceeded the phase threshold.</summary>
        private bool _wasBehind;

        /// <summary>Samples every frame but queries extra positions and formats text only for a report.</summary>
        /// <param name="clock">Clock after the current tick.</param>
        /// <param name="wall">Gameplay timer sample in seconds.</param>
        /// <param name="heard">Corrected audio reference in output seconds, or NaN if unavailable.</param>
        /// <param name="raw">Uncorrected music position in source seconds, or NaN if unavailable.</param>
        /// <param name="before">Input timestamp immediately before the BASS position query.</param>
        /// <param name="after">Input timestamp immediately after the BASS position query.</param>
        /// <param name="music">Active music stream.</param>
        /// <param name="answer">Optional sample-aligned answer stream.</param>
        /// <returns>A diagnostic line, or null between reports and after the observation window.</returns>
        internal string? Sample(AudioLockedGameClock clock, double wall, double heard, double raw,
            long before, long after, AudioSampleWrap music, AudioSampleWrap? answer)
        {
            if (double.IsNaN(_start))
            {
                _start = wall;
                _nextReport = wall;
                _nextEvent = wall;
            }
            if (wall - _start > 75)
            {
                return null;
            }

            var dt = wall - _lastWall;
            var advance = heard - _lastHeard;
            var lostOrRestored = !double.IsNaN(dt) && double.IsNaN(heard) != double.IsNaN(_lastHeard);
            var phase = heard - clock.GameTime;
            var behind = clock.IsInitialized && phase < -0.015;
            var gap = Math.Abs(advance - dt) > 0.012 || dt > 0.050 || lostOrRestored || (behind && !_wasBehind);
            _lastWall = wall;
            _lastHeard = heard;
            _wasBehind = behind;
            if (wall < _nextReport && (!gap || wall < _nextEvent))
            {
                return null;
            }

            // Keep an independent periodic cadence even when a device reports positions in coarse blocks.
            if (wall >= _nextReport)
            {
                _nextReport = wall + (wall - _start < 12 ? 0.25 : 1);
            }
            if (gap)
            {
                _nextEvent = wall + 0.2;
            }

            var rendered = music switch
            {
                PreRollAudioSample preRoll => preRoll.RenderedSeconds,
                BassSimpleAudioSample bass => bass.RenderedSeconds,
                _ => double.NaN,
            };
            var answerSec = answer is not null && answer.TryGetHeardPosition(out var position)
                ? position
                : double.NaN;
            var sampled = InputClock.Now;
            var timings = (music as PreRollAudioSample)?.MusicReader?.TakeReadTimings() ?? default;
            var firstRead = timings.Start == 0 ? double.NaN : InputClock.ToSeconds(timings.Start);
            return $"[SyncTrace] t={wall - _start:F4} mono={InputClock.ToSeconds(before):F6} game={clock.GameTime:F5} " +
                   $"raw={raw:F5} heard={heard:F5} rendered={rendered:F5} answer={answerSec:F5} " +
                   $"dtMs={dt * 1000:F2} advanceMs={advance * 1000:F2} phaseMs={phase * 1000:F2} " +
                   $"filteredMs={clock.FilteredError * 1000:F2} slopePpm={(clock.EstimatedSlope - 1) * 1e6:F0} " +
                   $"ratePpm={(clock.Rate - 1) * 1e6:F0} queryMs={InputClock.SecondsBetween(before, after) * 1000:F2} " +
                   $"extraMs={InputClock.SecondsBetween(after, sampled) * 1000:F2} firstReadMono={firstRead:F6} " +
                   $"seekUs={timings.Seek} decodeUs={timings.Decode} peakReadUs={timings.Peak}";
        }
    }
}
#endif
