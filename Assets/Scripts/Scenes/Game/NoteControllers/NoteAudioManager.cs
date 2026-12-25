using MajdataPlay.Buffers;
using MajdataPlay.Collections;
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using MajSimai;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
#if !GODOT
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.Profiling;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Controllers
{
#if GODOT
    /// <summary>Runs the original one-shot requests using the samples owned by the Godot scene.</summary>
    internal sealed class NoteAudioManager : IDisposable
    {
        /// <summary>Playback flags for this scene's update pass.</summary>
        private readonly bool[] _noteSFXPlaybackRequests = new bool[SFX_NAMES.Length];

        /// <summary>Original sound effects backed by the scene's audio players.</summary>
        private readonly AudioSampleWrap[] _noteSFXs = new AudioSampleWrap[SFX_NAMES.Length];

        /// <summary>Tracks the sustained sound for a held touch.</summary>
        private bool _isTouchHoldRiserPlaying;

        /// <summary>Gets the source time of the first scheduled clock sound.</summary>
        public float FirstClockTiming { get; private set; }

        /// <summary>Gets or sets the playback clock read by the shared answer schedule.</summary>
        internal float ThisFrameSec { get; set; }

        /// <summary>Remaining entries in the source answer schedule.</summary>
        private Memory<AnswerSoundPoint> _answerTimingPoints;

        /// <summary>Rented storage for the answer points.</summary>
        private PooledArray<AnswerSoundPoint> _rentedArrayForAnswerSoundPoints;

        /// <summary>Binds the existing hit sounds to the active engine's sample provider.</summary>
        /// <param name="load">Resolves a source file name to a playable sample.</param>
        internal NoteAudioManager(Func<string, AudioSampleWrap> load)
        {
            for (var i = 0; i < SFX_NAMES.Length; i++)
            {
                _noteSFXs[i] = load(SFX_NAMES.Span[i]);
            }
            ReadAnswerOffset();
        }

        /// <summary>Stops and releases the samples before the scene is freed.</summary>
        public void Dispose()
        {
            Clear();
            _rentedArrayForAnswerSoundPoints.Dispose();
            _rentedArrayForAnswerSoundPoints = default;
            if (AudioManager.UsesGodotMixer)
            {
                foreach (var sample in _noteSFXs)
                {
                    sample.Dispose();
                }
            }
        }
#else
    internal class NoteAudioManager : MonoBehaviour
    {
        public float FirstClockTiming { get; private set; }

        XxlbAnimationController _xxlbController;
        INoteController _noteController;

        bool _isTouchHoldRiserPlaying = false;

        Memory<AnswerSoundPoint> _answerTimingPoints = Memory<AnswerSoundPoint>.Empty;
        PooledArray<AnswerSoundPoint> _rentedArrayForAnswerSoundPoints = default;
#endif
        AudioSampleWrap? _answerTrack;
        Task _scheduleTask = Task.CompletedTask;
        PendingAnswerTrack? _pendingAnswerTrack;

        /// <summary>Creates the sample that plays the answer track; tests replace it to avoid the audio backend.</summary>
        /// <param name="events">The answer onsets in output seconds.</param>
        /// <param name="format">The source format of the music sample.</param>
        /// <param name="durationSec">The length of the track in output seconds.</param>
        /// <param name="volume">The answer volume.</param>
        /// <param name="speedChange">Whether the music sample uses a tempo stream the track has to mirror.</param>
        /// <param name="preRollSeconds">The silent lead-in the music was built with, so the track can start with it.</param>
        /// <returns>The track sample, or null when no track can be created.</returns>
        internal delegate Task<AudioSampleWrap?> AnswerTrackFactoryDelegate(ReadOnlyMemory<AnswerSoundEvent> events,
                                                                           AudioTrackFormat format,
                                                                           double durationSec,
                                                                           float volume,
                                                                           bool speedChange,
                                                                           float preRollSeconds);

        /// <summary>Gets or sets the factory used to create the answer track.</summary>
        internal AnswerTrackFactoryDelegate? AnswerTrackFactory { get; set; }

        /// <summary>Gets the answer track sample, or null when the frame-driven path plays the answers.</summary>
        internal AudioSampleWrap? AnswerTrack => _answerTrack;

        /// <summary>Describes the track the schedule would render, so it can be built once its pre-roll is known.</summary>
        private sealed class PendingAnswerTrack
        {
            /// <summary>Gets the answer onsets.</summary>
            internal ReadOnlyMemory<AnswerSoundEvent> Events { get; }

            /// <summary>Gets the source format of the music sample.</summary>
            internal AudioTrackFormat Format { get; }

            /// <summary>Gets the length of the track in output seconds.</summary>
            internal double Duration { get; }

            /// <summary>Gets the answer volume.</summary>
            internal float Volume { get; }

            /// <summary>Gets whether the music sample uses a tempo stream.</summary>
            internal bool SpeedChange { get; }

            /// <summary>Gets the schedule used when the track cannot be created.</summary>
            internal AnswerSoundPoint[] Points { get; }

            internal PendingAnswerTrack(ReadOnlyMemory<AnswerSoundEvent> events,
                                        AudioTrackFormat format,
                                        double duration,
                                        float volume,
                                        bool speedChange,
                                        AnswerSoundPoint[] points)
            {
                Events = events;
                Format = format;
                Duration = duration;
                Volume = volume;
                SpeedChange = speedChange;
                Points = points;
            }
        }

#if !GODOT
        readonly static bool[] _noteSFXPlaybackRequests = new bool[16];
        readonly static AudioSampleWrap[] _noteSFXs = new AudioSampleWrap[16];
#endif
        readonly AudioManager _audioManager = MajInstances.AudioManager;
        static readonly ReadOnlyMemory<string> SFX_NAMES = new string[16]
        {
            "tap_perfect.wav",
            "tap_great.wav",
            "tap_good.wav",
            "tap_ex.wav",
            "break_tap.wav",
            "break.wav",
            "slide.wav",
            "slide_break_start.wav",
            "slide_break_slide.wav",
            "touch.wav",
            "touch_Hold_riser.wav",
            "touch_hanabi.wav",
            "answer.wav",
            "answer_clock.wav",
            "answer_mine.wav",
            "tap_miss.wav"
        };
        const float ANSWER_PLAYBACK_OFFSET_SEC = -(16.66666f * 1) / 1000;
        const int TAP_PERFECT = 0;
        const int TAP_GREAT = 1;
        const int TAP_GOOD = 2;
        const int TAP_EX = 3;
        const int BREAK_JUDGE = 4;
        const int BREAK_SFX = 5;
        const int SLIDE = 6;
        const int BREAK_SLIDE = 7;
        const int BREAK_SLIDE_JUDGE = 8;
        const int TOUCH = 9;
        const int TOUCHHOLD = 10;
        const int FIREWORK = 11;
        const int ANSWER = 12;
        const int ANSWER_CLOCK = 13;
        const int MINE = 14;
        const int MISS = 15;

        float _answerOffsetSec = 0;
#if !GODOT

        void Awake()
        {
            Majdata<NoteAudioManager>.Instance = this;
            for (var i = 0; i < SFX_NAMES.Length; i++)
            {
                var name = SFX_NAMES.Span[i];
                var sfx = _audioManager.GetSFX(name);
                if (sfx.Volume == 0)
                {
                    _noteSFXs[i] = AudioSampleWrap.Empty;
                }
                else
                {
                    _noteSFXs[i] = sfx;
                }
            }
            ReadAnswerOffset();
        }
#endif
        /// <summary>Reads the source timing corrections applied to the answer track.</summary>
        private void ReadAnswerOffset()
        {
            var userSettings = MajEnv.UserSettings;
            var systemSettings = MajEnv.SystemSettings;
            if (userSettings.Judge.OffsetUnit == OffsetUnitOption.Second)
            {
                _answerOffsetSec = userSettings.Judge.AnswerOffset + systemSettings.Debug.DisplayOffset;
            }
            else
            {
                _answerOffsetSec = (userSettings.Judge.AnswerOffset + systemSettings.Debug.DisplayOffset) * MajEnv.FRAME_LENGTH_SEC;
            }
        }
#if !GODOT
        private void Start()
        {
            _noteController = Majdata<INoteController>.Instance!;
            _xxlbController = Majdata<XxlbAnimationController>.Instance!;
        }
        void OnDestroy()
        {
            Majdata<NoteAudioManager>.Free();
            DisposeAnswerTrack();
            foreach (var sfx in _noteSFXs)
            {
                sfx.Stop();
            }
            Array.Clear(_noteSFXPlaybackRequests, 0, _noteSFXPlaybackRequests.Length);
            Array.Clear(_noteSFXs, 0, _noteSFXs.Length);
            _rentedArrayForAnswerSoundPoints.Dispose();
            _rentedArrayForAnswerSoundPoints = default;
            _answerTimingPoints = Memory<AnswerSoundPoint>.Empty;
        }
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnPreUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("NoteAudioManager.OnPreUpdate"))
#endif
            {
                for (var i = 0; i < _noteSFXPlaybackRequests.Length; i++)
                {
                    _noteSFXPlaybackRequests[i] = false;
                }
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnLateUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("NoteAudioManager.OnLateUpdate"))
#endif
            {
                AnswerSFXUpdate();
                for (var i = 0; i < _noteSFXPlaybackRequests.Length; i++)
                {
                    var isRequested = _noteSFXPlaybackRequests[i];
                    switch (i)
                    {
                        case TAP_PERFECT:
                            if (isRequested)
                            {
                                _noteSFXs[TAP_PERFECT].PlayOneShot();
                            }
                            break;
                        case TAP_GREAT:
                            if (isRequested)
                            {
                                _noteSFXs[TAP_GREAT].PlayOneShot();
                            }
                            break;
                        case TAP_GOOD:
                            if (isRequested)
                            {
                                _noteSFXs[TAP_GOOD].PlayOneShot();
                            }
                            break;
                        case TAP_EX:
                            if (isRequested)
                            {
                                _noteSFXs[TAP_EX].PlayOneShot();
                            }
                            break;
                        case BREAK_JUDGE:
                            if (isRequested)
                            {
                                _noteSFXs[BREAK_JUDGE].PlayOneShot();
                            }
                            break;
                        case BREAK_SFX:
                            if (isRequested)
                            {
                                _noteSFXs[BREAK_SFX].PlayOneShot();
                            }
                            break;
                        case SLIDE:
                            if (isRequested)
                            {
                                _noteSFXs[SLIDE].PlayOneShot();
                            }
                            break;
                        case BREAK_SLIDE:
                            if (isRequested)
                            {
                                _noteSFXs[BREAK_SLIDE].PlayOneShot();
                            }
                            break;
                        case BREAK_SLIDE_JUDGE:
                            if (isRequested)
                            {
                                _noteSFXs[BREAK_SLIDE_JUDGE].PlayOneShot();
                                _noteSFXs[BREAK_SFX].PlayOneShot();
                            }
                            break;
                        case TOUCH:
                            if (isRequested)
                            {
                                _noteSFXs[TOUCH].PlayOneShot();
                            }
                            break;
                        case TOUCHHOLD:
                            if (isRequested)
                            {
                                if (_isTouchHoldRiserPlaying)
                                    break;
                                _isTouchHoldRiserPlaying = true;
                                _noteSFXs[TOUCHHOLD].PlayOneShot();
                            }
                            else
                            {
                                if (!_isTouchHoldRiserPlaying)
                                    break;
                                _isTouchHoldRiserPlaying = false;
                                _noteSFXs[TOUCHHOLD].Stop();
                            }
                            break;
                        case FIREWORK:
                            if (isRequested)
                            {
                                _noteSFXs[FIREWORK].PlayOneShot();
                            }
                            break;
                        case ANSWER:
                            if (isRequested)
                            {
                                _noteSFXs[ANSWER].PlayOneShot();
                            }
                            break;
                        case ANSWER_CLOCK:
                            if (isRequested)
                            {
                                _noteSFXs[ANSWER_CLOCK].PlayOneShot();
                            }
                            break;
                        case MINE:
                            if (isRequested)
                            {
                                _noteSFXs[MINE].PlayOneShot();
                            }
                            break;
                        case MISS:
                            if (isRequested)
                            {
                                _noteSFXs[MISS].PlayOneShot();
                            }
                            break;
                    }
                }
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void AnswerSFXUpdate()
        {
            try
            {
                if (_answerTimingPoints.IsEmpty)
                {
                    return;
                }
                var timingPoints = _answerTimingPoints.Span;
#if GODOT
                var thisFrameSec = ThisFrameSec;
#else
                var thisFrameSec = _noteController.ThisFrameSec;
#endif
                var offset = ANSWER_PLAYBACK_OFFSET_SEC;
                var i = 0;
                for (; i < timingPoints.Length; )
                {
                    ref var sfxInfo = ref _answerTimingPoints.Span[i];
                    var playTiming = sfxInfo.Timing;
                    var delta = thisFrameSec - (playTiming + offset);

                    if (delta > 0)
                    {
                        if (sfxInfo.IsClock)
                        {
                            _noteSFXPlaybackRequests[ANSWER_CLOCK] = true;
#if !GODOT
                            _xxlbController.Stepping();
#endif
                        }
                        else
                        {
                            _noteSFXPlaybackRequests[ANSWER] = sfxInfo.IsNormal;
                            _noteSFXPlaybackRequests[MINE] = sfxInfo.IsMine;
                        }
                        _answerTimingPoints = _answerTimingPoints.Slice(i + 1);
                        return;
                    }
                    else
                    {
                        break;
                    }
                }
                
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayTapSound(in NoteJudgeResult judgeResult)
        {
            if (judgeResult.IsMine && judgeResult.IsMissOrTooFast)
            {
                _noteSFXPlaybackRequests[MISS] = true;
                return;
            }

            if (judgeResult.IsMissOrTooFast || judgeResult.IsMine)
            {
                return;
            }

            var isBreak = judgeResult.IsBreak;
            var isEx = judgeResult.IsEX;


            if (isBreak)
            {
                PlayBreakTapSound(judgeResult);
                return;
            }
            else if (isEx)
            {
                _noteSFXPlaybackRequests[TAP_EX] = true;
                //_audioManager.PlaySFX("tap_ex.wav");
                return;
            }

            switch (judgeResult.Grade)
            {
                case JudgeGrade.LateGood:
                case JudgeGrade.FastGood:
                    _noteSFXPlaybackRequests[TAP_GOOD] = true;
                    //_audioManager.PlaySFX("tap_good.wav");
                    break;
                case JudgeGrade.LateGreat:
                case JudgeGrade.LateGreat2nd:
                case JudgeGrade.LateGreat3rd:
                case JudgeGrade.FastGreat3rd:
                case JudgeGrade.FastGreat2nd:
                case JudgeGrade.FastGreat:
                    _noteSFXPlaybackRequests[TAP_GREAT] = true;
                    //_audioManager.PlaySFX("tap_great.wav");
                    break;
                case JudgeGrade.LatePerfect3rd:
                case JudgeGrade.FastPerfect3rd:
                case JudgeGrade.LatePerfect2nd:
                case JudgeGrade.FastPerfect2nd:
                case JudgeGrade.Perfect:
                    _noteSFXPlaybackRequests[TAP_PERFECT] = true;
                    //_audioManager.PlaySFX("tap_perfect.wav");
                    break;
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void PlayBreakTapSound(in NoteJudgeResult judgeResult)
        {
            switch (judgeResult.Grade)
            {
                case JudgeGrade.LateGood:
                case JudgeGrade.FastGood:
                case JudgeGrade.LateGreat:
                case JudgeGrade.LateGreat2nd:
                case JudgeGrade.LateGreat3rd:
                case JudgeGrade.FastGreat3rd:
                case JudgeGrade.FastGreat2nd:
                case JudgeGrade.FastGreat:
                case JudgeGrade.LatePerfect3rd:
                case JudgeGrade.FastPerfect3rd:
                case JudgeGrade.LatePerfect2nd:
                case JudgeGrade.FastPerfect2nd:
                    _noteSFXPlaybackRequests[BREAK_JUDGE] = true;
                    //_audioManager.PlaySFX("break_tap.wav");
                    break;
                case JudgeGrade.Perfect:
                    _noteSFXPlaybackRequests[BREAK_JUDGE] = true;
                    _noteSFXPlaybackRequests[BREAK_SFX] = true;
                    //_audioManager.PlaySFX("break.wav");
                    //_audioManager.PlaySFX("break_tap.wav");
                    break;
            }
        }
        /// <summary>Builds the frame-driven answer schedule of a chart.</summary>
        /// <param name="chart">The chart whose notes answer.</param>
        /// <param name="isPracticeMode">Whether the clock sounds are omitted.</param>
        /// <param name="clockCount">The number of clock sounds to schedule.</param>
        /// <returns>The completed build.</returns>
        internal async Task GenerateLegacyAnswerSchedule(SimaiChart chart, bool isPracticeMode, int clockCount = 4)
        {
            await Task.Run(() =>
            {
                if (chart.NoteTimings.Length == 0)
                {
                    _answerTimingPoints = Memory<AnswerSoundPoint>.Empty;
                    return;
                }
                //Generate ClockSounds
                var firstBpm = 0f;
                if (!chart.NoteTimings.IsEmpty)
                {
                    firstBpm = chart.NoteTimings[0].Bpm;
                }
                var interval = 60 / firstBpm;
                using PooledList<AnswerSoundPoint> answerTimingPoints = new();

                if (!isPracticeMode)
                {
                    if (chart.NoteTimings.Any(o => o.Timing < clockCount * interval))
                    {
                        //if there is something in first measure, we add clock before the bgm
                        for (var i = 0; i < clockCount; i++)
                        {
                            var timing = -(i + 1) * interval;
                            var isClock = true;
                            answerTimingPoints.Add(new AnswerSoundPoint(timing, isClock)
                            {
                                IsPlayed = false
                            });
                        }
                    }
                    else
                    {
                        //if nothing there, we can add it with bgm
                        for (var i = 0; i < clockCount; i++)
                        {
                            var timing = i * interval;
                            var isClock = true;
                            answerTimingPoints.Add(new AnswerSoundPoint(timing, isClock)
                            {
                                IsPlayed = false
                            });
                        }
                    }
                }

                //Generate AnwserSounds
                using var simaiTimingBuffer = new PooledList<SimaiTimingPoint>();
                simaiTimingBuffer.AddRange(chart.NoteTimings);
                var timings = simaiTimingBuffer.SelectMany(x =>
                                          {
                                              var timing = x.Timing + _answerOffsetSec;
                                              using var buffer = new PooledList<AnswerSoundPoint>();
                                              var isAnswer = false;
                                              var isMine = false;
                                              foreach (var note in x.Notes)
                                              {
                                                  // A slide path never answers by itself: the star head of a slide is
                                                  // its own Tap note since MajSimai 3.0 and answers with its own mine
                                                  // flag, and a slide without a head has nothing to answer.
                                                  if(note.Type == SimaiNoteType.Slide)
                                                  {
                                                      continue;
                                                  }
                                                  if(note.IsMine)
                                                  {
                                                      isMine = true;
                                                  }
                                                  else
                                                  {
                                                      isAnswer = true;
                                                  }
                                                  var isHold = note.Type is SimaiNoteType.Hold or SimaiNoteType.TouchHold;
                                                  if (isHold && note.HoldTime >= MajEnv.FRAME_LENGTH_SEC)
                                                  {
                                                      var holdEndTiming = (float)(timing + note.HoldTime);
                                                      buffer.Add(new AnswerSoundPoint(holdEndTiming, false, note.IsMine, !note.IsMine)
                                                      {
                                                          IsPlayed = false
                                                      });
                                                  }
                                              }
                                              if(isAnswer || isMine)
                                              {
                                                  buffer.Add(new AnswerSoundPoint((float)timing, false, isMine, isAnswer)
                                                  {
                                                      IsPlayed = false
                                                  });
                                              }                                              

                                              return buffer.ToArray();
                                          })
                                          .GroupBy(x => x.Timing)
                                          .Select(x =>
                                          {
                                              var isMine = false;
                                              var isNormal = false;
                                              foreach (var point in x)
                                              {
                                                  if (point.IsMine)
                                                  {
                                                      isMine = true;
                                                  }
                                                  if (point.IsNormal)
                                                  {
                                                      isNormal = true;
                                                  }
                                              }
                                              return new AnswerSoundPoint(x.Key, false, isMine, isNormal)
                                              {
                                                  IsPlayed = false
                                              };
                                          })
                                          .OrderBy(x => x.Timing);
                using (var timingBuffer = new PooledList<AnswerSoundPoint>())
                {
                    timingBuffer.AddRange(timings);
                    for (var i = 0; i < timingBuffer.Count; i++)
                    {
                        var isLast = i == timingBuffer.Count - 1;
                        var current = timingBuffer[i];
                        if (current.IsClock)
                        {
                            continue;
                        }
                        else if (isLast)
                        {
                            break;
                        }                        
                        var next = timingBuffer[i + 1];
                        var timingDiff = next.Timing - current.Timing;
                        if (timingDiff < MajEnv.FRAME_LENGTH_SEC)
                        {
                            timingBuffer.RemoveAt(i + 1);
                            current.IsMine |= next.IsMine;
                            current.IsNormal |= next.IsNormal;
                            timingBuffer[i] = current;
                            i--;
                        }                        
                    }
                    answerTimingPoints.AddRange(timingBuffer);
                }

                _rentedArrayForAnswerSoundPoints.Dispose();
                _rentedArrayForAnswerSoundPoints = Pool<AnswerSoundPoint>.Rent(answerTimingPoints.Count, true);
                foreach(var (i, tp) in answerTimingPoints.OrderBy(o => o.Timing).WithIndex())
                {
                    _rentedArrayForAnswerSoundPoints[i] = tp;
                }
                _answerTimingPoints = _rentedArrayForAnswerSoundPoints.AsMemory(0, answerTimingPoints.Count);
                FirstClockTiming = _answerTimingPoints.Length > 0 ? _answerTimingPoints.Span[0].Timing : 0f;
            });
        }
        /// <summary>Builds the answer schedule and, when the backend supports it, the sample that plays it.</summary>
        /// <param name="chart">The chart whose notes answer.</param>
        /// <param name="music">The music sample the answers follow; null keeps the frame-driven fallback.</param>
        /// <param name="playbackSpeed">The chart playback speed, which maps music source seconds to output seconds.</param>
        /// <param name="chartToOutputScale">The factor from chart time to output time.</param>
        /// <param name="isPracticeMode">Whether the clock sounds are omitted.</param>
        /// <param name="clockCount">The number of clock sounds to schedule.</param>
        internal async Task GenerateAnswerSFX(SimaiChart chart,
                                              AudioSampleWrap? music,
                                              float playbackSpeed,
                                              float chartToOutputScale,
                                              bool isPracticeMode,
                                              int clockCount = 4)
        {
            await GenerateAnswerSchedule(chart, music, playbackSpeed, chartToOutputScale, isPracticeMode, clockCount);
            await BuildAnswerTrack(0f);
        }

        /// <summary>Builds the answer schedule and stores the track it would render, without creating the track.</summary>
        /// <param name="chart">The chart whose notes answer.</param>
        /// <param name="music">The music sample the answers follow; null keeps the frame-driven fallback.</param>
        /// <param name="playbackSpeed">The chart playback speed, which maps music source seconds to output seconds.</param>
        /// <param name="chartToOutputScale">The factor from chart time to output time.</param>
        /// <param name="isPracticeMode">Whether the clock sounds are omitted.</param>
        /// <param name="clockCount">The number of clock sounds to schedule.</param>
        /// <returns>The completed schedule, or the pending track description.</returns>
        internal Task GenerateAnswerSchedule(SimaiChart chart,
                                             AudioSampleWrap? music,
                                             float playbackSpeed,
                                             float chartToOutputScale,
                                             bool isPracticeMode,
                                             int clockCount = 4)
        {
            var task = GenerateAnswerScheduleCore(chart, music, playbackSpeed, chartToOutputScale, isPracticeMode, clockCount);
            _scheduleTask = task;
            return task;
        }

        async Task GenerateAnswerScheduleCore(SimaiChart chart,
                                              AudioSampleWrap? music,
                                              float playbackSpeed,
                                              float chartToOutputScale,
                                              bool isPracticeMode,
                                              int clockCount)
        {
            await GenerateLegacyAnswerSchedule(chart, isPracticeMode, clockCount);
            DisposeAnswerTrack();
            _pendingAnswerTrack = null;

            if (ShouldUseLegacyAnswerPath(music))
            {
                return;
            }

            if (!IsOne(playbackSpeed))
            {
                // A tempo stream with a different tempo shifts its transients by a playback-speed dependent amount, so the
                // sample-aligned track is only used at the unmodified speed.
                MajDebug.LogDebug($"[AnswerTrack] Playback speed {playbackSpeed} keeps the frame-driven answers");
                return;
            }

            var points = ToOutputTime(_answerTimingPoints.Span.ToArray(), chartToOutputScale);
            var hasPreludeAnswer = false;
            for (var i = 0; i < points.Length; i++)
            {
                if (!points[i].IsClock && points[i].Timing < 0f)
                {
                    hasPreludeAnswer = true;
                    break;
                }
            }

            if (hasPreludeAnswer)
            {
                MajDebug.LogDebug("[AnswerTrack] The chart answers before the music starts, using the frame-driven answers");
                AssignAnswerPoints(points);
                return;
            }

            var events = BuildAnswerEvents(points);
            AssignClockPoints(points);

            if (events.Length == 0)
            {
                DisposeAnswerTrack();
                return;
            }

            var volume = MajEnv.UserSettings.Volume.Answer;
            if (volume <= 0f)
            {
                // The answer group is muted, so the frame-driven schedule only has to stay silent.
                DisposeAnswerTrack();
                return;
            }

            var format = music!.SourceFormat;
            var speed = playbackSpeed > 0f ? playbackSpeed : 1f;
            var duration = music.Length.TotalSeconds / speed;

            _pendingAnswerTrack = new PendingAnswerTrack(events, format, duration, volume, music.SupportsSpeedChange, points);
        }

        /// <summary>Creates the sample-aligned answer track from the pending schedule.</summary>
        /// <param name="preRollSeconds">The silent lead-in the music was built with, so the track can start with it.</param>
        /// <returns>The completed build.</returns>
        internal async Task BuildAnswerTrack(float preRollSeconds)
        {
            await _scheduleTask;

            var pending = _pendingAnswerTrack;
            _pendingAnswerTrack = null;
            if (pending is null)
            {
                return;
            }

            AudioSampleWrap? track = null;
            try
            {
                var factory = AnswerTrackFactory;
                if (factory is not null)
                {
                    track = await factory(pending.Events, pending.Format, pending.Duration,
                        pending.Volume, pending.SpeedChange, preRollSeconds);
                }
                else
                {
                    track = await _audioManager.CreateAnswerTrackAsync(pending.Events, pending.Format, pending.Duration,
                        pending.Volume, pending.SpeedChange, preRollSeconds);
                }
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }

            if (track is null)
            {
                MajDebug.LogWarning("[AnswerTrack] Falling back to the frame-driven answer path");
                AssignAnswerPoints(pending.Points);
                return;
            }

            DisposeAnswerTrack();
            _answerTrack = track;
        }

        /// <summary>Builds the answer schedule of the frame-driven fallback.</summary>
        /// <param name="chart">The chart whose notes answer.</param>
        /// <param name="isPracticeMode">Whether the clock sounds are omitted.</param>
        /// <param name="clockCount">The number of clock sounds to schedule.</param>
        /// <returns>The completed build.</returns>
        internal Task GenerateAnswerSFX(SimaiChart chart, bool isPracticeMode, int clockCount = 4)
        {
            return GenerateAnswerSFX(chart, null, 1f, 1f, isPracticeMode, clockCount);
        }

        /// <summary>Gets whether a playback speed leaves the output timeline at its natural rate.</summary>
        /// <param name="playbackSpeed">The playback speed.</param>
        /// <returns>True when the speed is 1 within a negligible tolerance.</returns>
        static bool IsOne(float playbackSpeed)
        {
            return Math.Abs(playbackSpeed - 1f) < 1e-4f;
        }

        /// <summary>Converts the frame-driven schedule to output time.</summary>
        /// <param name="points">The schedule built from chart time.</param>
        /// <param name="chartToOutputScale">The factor from chart time to output time.</param>
        /// <returns>The schedule in output time.</returns>
        AnswerSoundPoint[] ToOutputTime(AnswerSoundPoint[] points, float chartToOutputScale)
        {
            if (chartToOutputScale == 1f)
            {
                return points;
            }

            var result = new AnswerSoundPoint[points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                var point = points[i];
                float timing;
                if (point.IsClock)
                {
                    timing = point.Timing * chartToOutputScale;
                }
                else
                {
                    timing = (point.Timing - _answerOffsetSec) * chartToOutputScale + _answerOffsetSec;
                }
                result[i] = new AnswerSoundPoint(timing, point.IsClock, point.IsMine, point.IsNormal);
            }

            return result;
        }

        /// <summary>Builds the answer events the track plays.</summary>
        /// <param name="points">The answer points of the chart.</param>
        /// <returns>The note answer events in output time.</returns>
        static AnswerSoundEvent[] BuildAnswerEvents(AnswerSoundPoint[] points)
        {
            var events = new List<AnswerSoundEvent>(points.Length);
            foreach (var point in points)
            {
                if (point.IsClock || point.Timing < 0f)
                {
                    continue;
                }
                if (point.IsNormal)
                {
                    events.Add(new AnswerSoundEvent(point.Timing, AnswerSoundKind.Normal));
                }
                if (point.IsMine)
                {
                    events.Add(new AnswerSoundEvent(point.Timing, AnswerSoundKind.Mine));
                }
            }

            return events.ToArray();
        }

        /// <summary>Gets whether the frame-driven path has to play the answers.</summary>
        /// <param name="music">The music sample the answers follow.</param>
        /// <returns>True when no track can be used.</returns>
        bool ShouldUseLegacyAnswerPath(AudioSampleWrap? music)
        {
            if (music is null || music.IsEmpty)
            {
                return true;
            }
            if (MajEnv.SystemSettings.Debug.LegacyAnswerSound)
            {
                return true;
            }
            if (MajEnv.SystemSettings.Audio.Backend == SoundBackendOption.Unity)
            {
                return true;
            }

            return !music.SourceFormat.IsValid;
        }

        /// <summary>Makes the frame-driven loop play every point.</summary>
        /// <param name="points">The points to assign.</param>
        void AssignAnswerPoints(AnswerSoundPoint[] points)
        {
            _rentedArrayForAnswerSoundPoints.Dispose();
            _rentedArrayForAnswerSoundPoints = default;
            _answerTimingPoints = Memory<AnswerSoundPoint>.Empty;

            if (points.Length == 0)
            {
                return;
            }

            _rentedArrayForAnswerSoundPoints = Pool<AnswerSoundPoint>.Rent(points.Length, true);
            points.AsSpan().CopyTo(_rentedArrayForAnswerSoundPoints.AsSpan(0, points.Length));
            _answerTimingPoints = _rentedArrayForAnswerSoundPoints.AsMemory(0, points.Length);
        }

        /// <summary>Makes the frame-driven loop play only the clock points; the track plays the note answers.</summary>
        /// <param name="points">The points of the chart.</param>
        void AssignClockPoints(AnswerSoundPoint[] points)
        {
            var clocks = new List<AnswerSoundPoint>(points.Length);
            foreach (var point in points)
            {
                if (point.IsClock)
                {
                    clocks.Add(point);
                }
            }

            AssignAnswerPoints(clocks.ToArray());
        }

        /// <summary>Stops and releases the answer track.</summary>
        void DisposeAnswerTrack()
        {
            var track = _answerTrack;
            _answerTrack = null;
            if (track is null)
            {
                return;
            }

            try
            {
                track.Stop();
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }

            try
            {
                track.Dispose();
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
        }

        /// <summary>Plays the answer track together with the music.</summary>
        internal void PlayAnswerTrack()
        {
            _answerTrack?.Play();
        }

        /// <summary>Pauses the answer track together with the music.</summary>
        internal void PauseAnswerTrack()
        {
            _answerTrack?.Pause();
        }

        /// <summary>Stops the answer track together with the music.</summary>
        internal void StopAnswerTrack()
        {
            _answerTrack?.Stop();
        }

        /// <summary>Seeks the answer track to the music's source position.</summary>
        /// <param name="musicSec">The music position in source seconds.</param>
        /// <param name="playbackSpeed">The current playback speed.</param>
        internal void SeekAnswerTrack(double musicSec, float playbackSpeed)
        {
            var track = _answerTrack;
            if (track is null)
            {
                return;
            }

            track.CurrentSec = playbackSpeed > 0f ? musicSec / playbackSpeed : musicSec;
        }

        /// <summary>Stops note sounds and discards pending requests when a round ends early.</summary>
        internal void Clear()
        {
            DisposeAnswerTrack();
            _answerTimingPoints = Memory<AnswerSoundPoint>.Empty;
            foreach (var sfx in _noteSFXs)
            {
                sfx.Stop();
            }
            for (var i = 0; i < _noteSFXPlaybackRequests.Length; i++)
            {
                _noteSFXPlaybackRequests[i] = false;
            }
            _isTouchHoldRiserPlaying = false;
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayTouchSound()
        {
            _noteSFXPlaybackRequests[TOUCH] = true;
            //_audioManager.PlaySFX("touch.wav");
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayHanabiSound()
        {
            _noteSFXPlaybackRequests[FIREWORK] = true;
            //_audioManager.PlaySFX("touch_hanabi.wav");
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayTouchHoldSound()
        {
            _noteSFXPlaybackRequests[TOUCHHOLD] = true;
            //var riser = _audioManager.GetSFX("touch_Hold_riser.wav");
            //if(!riser.IsPlaying)
            //    _audioManager.PlaySFX("touch_Hold_riser.wav");
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void StopTouchHoldSound()
        {
            _noteSFXPlaybackRequests[TOUCHHOLD] = false;
            //_audioManager.StopSFX("touch_Hold_riser.wav");
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlaySlideSound(bool isBreak)
        {
            if (isBreak)
            {
                _noteSFXPlaybackRequests[BREAK_SLIDE] = true;
                //_audioManager.PlaySFX("slide_break_start.wav");
            }
            else
            {
                _noteSFXPlaybackRequests[SLIDE] = true;
                //_audioManager.PlaySFX("slide.wav");
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]

        public void PlayBreakSlideEndSound()
        {
            _noteSFXPlaybackRequests[BREAK_SLIDE_JUDGE] = true;
            _noteSFXPlaybackRequests[BREAK_SFX] = true;
            //_audioManager.PlaySFX("slide_break_slide.wav");
            //_audioManager.PlaySFX("break_slide.wav");
        }
        struct AnswerSoundPoint
        {
            public readonly float Timing;
            public readonly bool IsClock;
            public bool IsMine;
            public bool IsNormal;
            public bool IsPlayed;

            public AnswerSoundPoint(float timing, bool isClock, bool isMine = false, bool isNormal = true)
            {
                Timing = timing;
                IsClock = isClock;
                IsMine = isMine;
                IsNormal = isNormal;
            }
        }
    }
}
