using MajdataNet.Client.Models;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Settings;
using System;
using System.Collections.Generic;

#nullable enable
namespace MajdataPlay.Scenes.Game
{
    /// <summary>Captures the input and clocks that gameplay consumes during a single play.</summary>
    /// <remarks>
    /// A frame is a judgment update, including updates without input. Each zone's clicks retain their consumption
    /// order and optional physical music times. The last state on each zone is the held state for the whole frame.
    /// A play that cannot be recorded completely yields no recording.
    /// </remarks>
    internal sealed class IORecorder
    {
        /// <summary>The first button ID. The 33 physical sensor IDs start at zero, with one merged center.</summary>
        private const byte FirstButtonId = 128;

        /// <summary>A release, including the end of a short click during a single update.</summary>
        private const byte Released = 0;

        /// <summary>A click in the zone's queue, whether or not another contact is already held.</summary>
        private const byte Clicked = 1;

        /// <summary>A held state without a click, for example a contact held before the first frame.</summary>
        private const byte Held = 2;

        /// <summary>The effective settings captured after loading the chart and applying automatic offsets.</summary>
        private readonly PlaybackSettings _settings;

        /// <summary>The last published held state for each gameplay zone.</summary>
        private readonly bool[] _isOn = new bool[FirstButtonId + InputClickFrame.ButtonCount];

        /// <summary>The music clock and elapsed update time of each frame, until capture stops.</summary>
        private List<PlaybackFrame>? _frames = new(16384);

        /// <summary>The state changes and ordered clicks, until capture stops.</summary>
        private List<PlaybackInput>? _records = new(8192);

        /// <summary>The actual random mapping changes, allocated only for randomized charts.</summary>
        private List<PlaybackRandomMap>? _randomMaps;

        /// <summary>Effective admission leads shared by all notes at the same chart multiplier.</summary>
        private Dictionary<float, PlaybackSpawnLead>? _spawnLeads;

        /// <summary>The completed recording shared by all score reads and submission attempts.</summary>
        private PlaybackRecord? _result;

        /// <summary>Begins capturing a play with all zones released.</summary>
        /// <param name="settings">The newly captured settings owned by this recorder.</param>
        internal IORecorder(PlaybackSettings settings)
        {
            _settings = settings;
            var validChart = IsTime(settings.AudioOffsetSec) && IsTime(settings.DisplayOffsetSec);
            var validInput = IsTime(settings.JudgeOffsetSec) && IsTime(settings.TouchPanelOffsetSec);
            if (!validChart || !validInput)
            {
                Abandon("a timing offset is outside the supported range");
            }
        }

        /// <summary>Checks the effective game modifiers, including any overrides made when the song was loaded.</summary>
        /// <param name="song">The song being played.</param>
        /// <param name="isPracticeMode">Whether the player can practice a section of the chart.</param>
        /// <param name="mods">The modifiers applied to the play.</param>
        /// <returns>True for a regular online play without score-blocking modifiers.</returns>
        internal static bool CanRecord(ISongDetail song, bool isPracticeMode, in GameModInfo mods)
        {
            var isRegularOnlinePlay = song is OnlineSongDetail && !isPracticeMode;
            var changesChart = mods.PlaybackSpeed != 1f || mods.AllBreak || mods.AllEx || mods.AllTouch;
            var manualPlay = mods.AutoPlay == AutoplayModeOption.Disable && mods.JudgeStyle == JudgeStyleOption.DEFAULT;
            return isRegularOnlinePlay && !changesChart && manualPlay;
        }

        /// <summary>Captures the loading order and capacities used before any note receives input.</summary>
        /// <param name="foldSlides">Whether the loader groups matching slides after other notes.</param>
        /// <param name="options">The configuration used by the pool manager.</param>
        internal void RecordPools(bool foldSlides, DebugOptions options)
        {
            if (_frames is null)
            {
                return;
            }
            _settings.UnfoldSlides = !foldSlides;
            var limits = new[] { options.TapPoolCapacity, options.HoldPoolCapacity, options.TouchPoolCapacity, options.TouchHoldPoolCapacity };
            for (var i = 0; i < limits.Length; i++)
            {
                limits[i] = Math.Max(0, limits[i]);
                if (limits[i] > PlaybackRecord.MaxPoolCapacity)
                {
                    Abandon("a note pool exceeds the supported capacity");
                    return;
                }
            }
            if (limits[0] != 96 || limits[1] != 96 || limits[2] != 64 || limits[3] != 64)
            {
                _settings.PoolCapacities = limits;
            }
        }

        /// <summary>Records one category's precomputed lead at a chart multiplier, without any player speed settings.</summary>
        /// <param name="hs">The signed chart HS. Zero means immediate admission for all notes.</param>
        /// <param name="ring">The ring appearance lead before applying the pooled minimum, in seconds.</param>
        /// <param name="touch">The duration of the touch approach in seconds.</param>
        /// <param name="slide">The signed fade-in lead for the star and slide, in seconds.</param>
        internal void RecordSpawnLead(float hs, float? ring = null, float? touch = null, float? slide = null)
        {
            if (_frames is null || hs == 0)
            {
                return;
            }
            if (touch == float.PositiveInfinity)
            {
                touch = 0;
            }
            if (!float.IsFinite(hs) || (ring is null && (touch is null || slide is not null))
                || !IsTime(ring ?? 0) || !IsTime(touch ?? 0) || touch < 0 || !IsTime(slide ?? 0))
            {
                Abandon("a note admission time is invalid");
                return;
            }
            _spawnLeads ??= new Dictionary<float, PlaybackSpawnLead>();
            if (!_spawnLeads.TryGetValue(hs, out var lead))
            {
                if (_spawnLeads.Count >= PlaybackRecord.MaxSpawnLeads)
                {
                    Abandon("the chart has too many distinct HS values");
                    return;
                }
                lead = new PlaybackSpawnLead { Hs = hs };
                _spawnLeads.Add(hs, lead);
            }
            lead.RingSec ??= ring;
            lead.TouchSec ??= touch;
            lead.SlideSec ??= slide;
        }

        /// <summary>Copies a random placement table when the loader starts using it.</summary>
        /// <param name="pointIndex">The first zero-based note timing index using this mapping.</param>
        /// <param name="mapping">The loader's sensor mapping after rotation. Its A area also maps buttons.</param>
        internal void RecordRandomMap(int pointIndex, IReadOnlyDictionary<SensorArea, SensorArea> mapping)
        {
            if (_frames is null)
            {
                return;
            }
            _randomMaps ??= new List<PlaybackRandomMap>();
            if (_randomMaps.Count >= PlaybackRecord.MaxRandomMaps)
            {
                Abandon("the chart has too many random placements");
                return;
            }
            var areas = new int[InputClickFrame.SensorCount];
            for (var i = 0; i < areas.Length; i++)
            {
                areas[i] = (int)mapping[(SensorArea)i];
            }
            _randomMaps.Add(new PlaybackRandomMap { PointIndex = pointIndex, Areas = areas });
        }

        /// <summary>Records one judgment update or does nothing once capture has stopped.</summary>
        /// <param name="buttons">The physical button states. Function keys are ignored.</param>
        /// <param name="sensors">The physical sensor states, before applying the button ring option.</param>
        /// <param name="clicks">The published presses available to the notes.</param>
        /// <param name="timeProvider">The current music clock and input timestamp mapping.</param>
        /// <param name="deltaTime">The timeline delta in seconds used by the hold logic.</param>
        internal void Record(ReadOnlySpan<SwitchStatus> buttons, ReadOnlySpan<SwitchStatus> sensors,
            InputClickFrame.View clicks, INoteTimeProvider timeProvider, float deltaTime)
        {
            if (_frames is not { } frames)
            {
                return;
            }
            if (frames.Count >= PlaybackRecord.MaxFrames)
            {
                Abandon("the play has too many frames");
                return;
            }
            var time = timeProvider.ThisFrameSec;
            var validTime = IsTime(time) && (frames.Count == 0 || time >= frames[^1].Time);
            var validDelta = IsTime(deltaTime) && deltaTime >= 0;
            if (!validTime || !validDelta)
            {
                Abandon("the frame clock is invalid or moved backwards");
                return;
            }
            if (buttons.Length < InputClickFrame.ButtonCount || sensors.Length != InputClickFrame.SensorCount)
            {
                Abandon("the input frame is incomplete");
                return;
            }

            var index = frames.Count;
            frames.Add(new PlaybackFrame { Time = time, Delta = deltaTime });
            for (var i = 0; i < InputClickFrame.ButtonCount && _records is not null; i++)
            {
                RecordInput(index, (byte)(FirstButtonId + i), buttons[i], clicks.GetButtonClicks(i), timeProvider);
            }
            for (var i = 0; i < InputClickFrame.SensorCount && _records is not null; i++)
            {
                RecordInput(index, (byte)i, sensors[i], clicks.GetSensorClicks(i), timeProvider);
            }
        }

        /// <summary>Ends capture and keeps one immutable-by-convention snapshot for repeated submissions.</summary>
        /// <returns>The complete play, including a play with no clicks, or null without a usable frame sequence.</returns>
        internal PlaybackRecord? Finish()
        {
            if (_frames is { Count: > 0 } frames && _records is { } records)
            {
                if (_spawnLeads is not null)
                {
                    _settings.SpawnLeads = new PlaybackSpawnLead[_spawnLeads.Count];
                    _spawnLeads.Values.CopyTo(_settings.SpawnLeads, 0);
                }
                _settings.RandomMaps = _randomMaps?.ToArray();
                _result = new PlaybackRecord
                {
                    Version = PlaybackRecord.CurrentVersion,
                    Settings = _settings,
                    Frames = frames.ToArray(),
                    Records = records.ToArray()
                };
            }
            _frames = null;
            _records = null;
            _randomMaps = null;
            _spawnLeads = null;
            return _result;
        }

        /// <summary>Writes every click in queue order, then reconciles the zone's final held state.</summary>
        /// <param name="index">The processing frame index.</param>
        /// <param name="inputId">The physical zone.</param>
        /// <param name="status">The published held state.</param>
        /// <param name="clicks">The zone's input-clock timestamps. Zero means no timestamp.</param>
        /// <param name="timeProvider">The mapper used by the game's note manager.</param>
        private void RecordInput(int index, byte inputId, SwitchStatus status, IReadOnlyList<long> clicks,
            INoteTimeProvider timeProvider)
        {
            for (var i = 0; i < clicks.Count; i++)
            {
                // Keep the physical time even when timestamp judgment is off. The play's setting decides whether
                // to use it. An unmapped click must take the frame fallback, which has no mapped-time window check.
                float? pressTime = null;
                var ticks = clicks[i];
                if (ticks != 0 && timeProvider.TryGetMusicTimeAt(ticks, out var seconds))
                {
                    if (!IsTime(seconds))
                    {
                        Abandon("a mapped click falls outside the supported range");
                        return;
                    }
                    pressTime = seconds;
                }
                if (!TryAdd(index, inputId, Clicked, pressTime))
                {
                    return;
                }
            }
            var isOn = status == SwitchStatus.On;
            if (_isOn[inputId] != isOn)
            {
                TryAdd(index, inputId, isOn ? Held : Released, null);
            }
        }

        /// <summary>Adds a state change, abandoning the recording if it no longer fits.</summary>
        /// <param name="index">The processing frame index.</param>
        /// <param name="inputId">The physical zone.</param>
        /// <param name="state">The click, hold or release code.</param>
        /// <param name="pressTime">The mapped music time in seconds, or null when no timestamp applies.</param>
        /// <returns>True when the event was recorded.</returns>
        private bool TryAdd(int index, byte inputId, byte state, float? pressTime)
        {
            if (_records!.Count >= PlaybackRecord.MaxRecords)
            {
                Abandon("the play has too many input events");
                return false;
            }
            _records.Add(new PlaybackInput { FrameIndex = index, InputId = inputId, State = state, PressTime = pressTime });
            _isOn[inputId] = state != Released;
            return true;
        }

        /// <summary>Checks that a time can be sent as a finite single-precision second value.</summary>
        /// <param name="seconds">A clock or offset in seconds.</param>
        /// <returns>True for a finite time within the protocol limit.</returns>
        private static bool IsTime(float seconds)
        {
            return seconds >= -PlaybackRecord.MaxSeconds && seconds <= PlaybackRecord.MaxSeconds;
        }

        /// <summary>Stops capture, releasing incomplete data without affecting the score.</summary>
        /// <param name="reason">Why the recording is incomplete.</param>
        private void Abandon(string reason)
        {
            _frames = null;
            _records = null;
            _randomMaps = null;
            _spawnLeads = null;
            MajDebug.LogWarning(nameof(IORecorder), $"The input recording of this play was discarded: {reason}");
        }
    }
}
