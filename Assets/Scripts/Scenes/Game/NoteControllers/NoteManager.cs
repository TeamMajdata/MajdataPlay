#if GODOT
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Settings;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
#else
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.Editor;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Settings;
using MajdataPlay.UnsafeKit;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Security.Policy;
using Unity.IL2CPP.CompilerServices;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.Profiling;

#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Controllers
{
#if GODOT
    /// <summary>Shares input, timing, queue and autoplay state with the Godot note lifecycle.</summary>
    internal sealed class NoteManager
    {
        /// <summary>Source Tap callbacks for the current chart.</summary>
        internal readonly TapUpdater _tapUpdater = new();

        /// <summary>Source Hold callbacks for the current chart.</summary>
        internal readonly HoldUpdater _holdUpdater = new();

        /// <summary>Source Slide callbacks for the current chart.</summary>
        internal readonly SlideUpdater _slideUpdater;

        /// <summary>Source animation callbacks for the result assigned to each slide.</summary>
        internal readonly SlideOKUpdater _slideOKUpdater = new();

        /// <summary>Source Touch callbacks for the current chart.</summary>
        internal readonly TouchUpdater _touchUpdater = new();

        /// <summary>Source TouchHold callbacks for the current chart.</summary>
        internal readonly TouchHoldUpdater _touchHoldUpdater = new();

        /// <summary>Source EachLine callbacks for the current chart.</summary>
        internal readonly EachLineUpdater _eachLineUpdater = new();

        /// <summary>Connects the note controller to its active chart clock and input options.</summary>
        /// <param name="clock">The clock that owns the current music-time sample.</param>
        /// <param name="mods">The modifiers after applying course settings.</param>
        internal NoteManager(INoteTimeProvider clock, in GameModInfo mods)
        {
            _noteTimeProvider = clock;
            _slideUpdater = new SlideUpdater(clock);
            USERSETTING_IS_AUTOPLAY = mods.AutoPlay != AutoplayModeOption.Disable;
#if GODOT_PC
            _isUseButtonRingForTouch = mods.ButtonRingForTouch;
#endif
        }
#else
    [Il2CppSetOption(Option.NullChecks, false)]
    [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
    internal class NoteManager : MonoBehaviour
    {

        TapUpdater _tapUpdater;
        HoldUpdater _holdUpdater;
        SlideUpdater _slideUpdater;
        TouchUpdater _touchUpdater;
        TouchHoldUpdater _touchHoldUpdater;
        EachLineUpdater _eachLineUpdater;
        SlideOKUpdater _slideOKUpdater;

#endif
        readonly int[] _noteCurrentIndex = new int[8];
        readonly int[] _touchCurrentIndex = new int[33];

#if !GODOT
        [ReadOnlyField]
        [SerializeField]
        double _preUpdateElapsedMs = 0;
        [ReadOnlyField]
        [SerializeField]
        double _updateElapsedMs = 0;
        [ReadOnlyField]
        [SerializeField]
        double _fixedUpdateElapsedMs = 0;
        [ReadOnlyField]
        [SerializeField]
        double _lateUpdateElapsedMs = 0;

#endif
        //DJAuto
        readonly SwitchStatus[] _btnStatusInNextFrame = new SwitchStatus[8];
        readonly SwitchStatus[] _btnStatusInThisFrame = new SwitchStatus[8];
        readonly SwitchStatus[] _btnStatusInPreviousFrame = new SwitchStatus[8];
        //DJAuto
        readonly SwitchStatus[] _sensorStatusInNextFrame = new SwitchStatus[33];
        readonly SwitchStatus[] _sensorStatusInThisFrame = new SwitchStatus[33];
        readonly SwitchStatus[] _sensorStatusInPreviousFrame = new SwitchStatus[33];

        INoteTimeProvider? _noteTimeProvider;

        /// <summary>Physical sources reserved by every active hold during the current judgment pass.</summary>
        private ulong _holdSources;

        /// <summary>Held contacts that still belong to a note until their original press ends.</summary>
        private ulong _heldUntilRelease;

        /// <summary>Input reset generation that owns the retained contacts.</summary>
        private uint _holdGeneration;

        /// <summary>The most recently received real input frame.</summary>
        private InputClickFrame.View _frameClicks;

        /// <summary>The input frame that was published globally when the chart was cleared.</summary>
        private InputClickFrame.View _discardedClicks;

        /// <summary>Prevents cleared input frames from being reused until a fresh one arrives.</summary>
        private bool _inputCleared;

        /// <summary>The next click to consume for each gameplay button.</summary>
        private readonly int[] _buttonClickCursors = new int[InputClickFrame.ButtonCount];

        /// <summary>The next click to consume for each logical sensor.</summary>
        private readonly int[] _sensorClickCursors = new int[InputClickFrame.SensorCount];

        /// <summary>A single simulated click with no device timestamp.</summary>
        private static readonly IReadOnlyList<long> s_simulatedClick = new long[1];

#if !(UNITY_ANDROID || UNITY_IOS || GODOT_MOBILE)
#if GODOT
        /// <summary>Whether physical ring inputs can also activate A-region sensors.</summary>
        private readonly bool _isUseButtonRingForTouch;
#else
        static bool _isUseButtonRingForTouch = false;
#endif
#endif

        const string SENSOR_IS_NULL = "Sensor index requested by Note is null";
        const string SENSOR_OUT_OF_RANGE = "Sensor index requested by Note is out of range";
        const string BUTTON_IS_NULL = "Button index requested by Note is null";
        const string BUTTON_OUT_OF_RANGE = "Button index requested by Note is out of range";
        readonly bool USERSETTING_IS_AUTOPLAY = (MajEnv.SystemSettings?.Mod.AutoPlay ?? AutoplayModeOption.Disable) != AutoplayModeOption.Disable;

#if !GODOT
        void Awake()
        {
            Majdata<NoteManager>.Instance = this;

            Array.Fill(_btnStatusInNextFrame, SwitchStatus.Off);
            Array.Fill(_btnStatusInThisFrame, SwitchStatus.Off);
            Array.Fill(_btnStatusInPreviousFrame, SwitchStatus.Off);
            Array.Fill(_sensorStatusInNextFrame, SwitchStatus.Off);
            Array.Fill(_sensorStatusInThisFrame, SwitchStatus.Off);
            Array.Fill(_sensorStatusInPreviousFrame, SwitchStatus.Off);
            Array.Fill(_noteCurrentIndex, 0);
            Array.Fill(_touchCurrentIndex, 0);
            //InputManager.BindAnyArea(OnAnyAreaTrigger);
        }
        void Start()
        {
            _tapUpdater = Majdata<TapUpdater>.Instance!;
            _holdUpdater = Majdata<HoldUpdater>.Instance!;
            _slideUpdater = Majdata<SlideUpdater>.Instance!;
            _touchUpdater = Majdata<TouchUpdater>.Instance!;
            _touchHoldUpdater = Majdata<TouchHoldUpdater>.Instance!;
            _eachLineUpdater = Majdata<EachLineUpdater>.Instance!;
            _slideOKUpdater = Majdata<SlideOKUpdater>.Instance!;
#if !(UNITY_ANDROID || UNITY_IOS || GODOT_MOBILE)
            _isUseButtonRingForTouch = Majdata<INoteController>.Instance?.ModInfo.ButtonRingForTouch ?? false;
#endif
        }
        void OnDestroy()
        {
            Majdata<NoteManager>.Free();
        }

        /// <summary>Reads the published input frame and prepares the note updaters.</summary>
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnPreUpdate()
        {
            OnPreUpdate(InputManager.ClicksInThisFrame);
        }

        /// <summary>Reads an input frame and prepares the note updaters.</summary>
        /// <param name="clicks">The read-only input frame for real gameplay.</param>
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        internal void OnPreUpdate(InputClickFrame.View clicks)
        {
#if !GODOT
            using (UnityProfiler.Create("NoteManager.OnPreUpdate"))
#endif
            {
                // Rebuild reservations from live notes so ending or recycling a note needs no unregister.
                _holdSources = 0;
                if (USERSETTING_IS_AUTOPLAY)
                {
                    Array.Clear(_buttonClickCursors, 0, _buttonClickCursors.Length);
                    Array.Clear(_sensorClickCursors, 0, _sensorClickCursors.Length);
                    AutoplayIOUpdate();
                }
                else
                {
                    if (!_frameClicks.IsSameFrame(in clicks) &&
                        (!_inputCleared || !_discardedClicks.IsSameFrame(in clicks)))
                    {
                        _frameClicks = clicks;
                        _inputCleared = false;
                        Array.Clear(_buttonClickCursors, 0, _buttonClickCursors.Length);
                        Array.Clear(_sensorClickCursors, 0, _sensorClickCursors.Length);
                    }
                    GameIOUpdate();
                }
                _tapUpdater.OnPreUpdate();
                _holdUpdater.OnPreUpdate();
                _slideUpdater.OnPreUpdate();
                _touchUpdater.OnPreUpdate();
                _touchHoldUpdater.OnPreUpdate();
                _eachLineUpdater.OnPreUpdate();
#if !GODOT && (UNITY_EDITOR || DEBUG)
                _preUpdateElapsedMs = 0;
                _preUpdateElapsedMs += _tapUpdater.PreUpdateElapsedMs;
                _preUpdateElapsedMs += _holdUpdater.PreUpdateElapsedMs;
                _preUpdateElapsedMs += _slideUpdater.PreUpdateElapsedMs;
                _preUpdateElapsedMs += _touchUpdater.PreUpdateElapsedMs;
                _preUpdateElapsedMs += _touchHoldUpdater.PreUpdateElapsedMs;
                _preUpdateElapsedMs += _eachLineUpdater.PreUpdateElapsedMs;
#endif
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("NoteManager.OnUpdate"))
#endif
            {
                _tapUpdater.OnUpdate();
                _holdUpdater.OnUpdate();
                _slideUpdater.OnUpdate();
                _touchUpdater.OnUpdate();
                _touchHoldUpdater.OnUpdate();
                _eachLineUpdater.OnUpdate();
                _slideOKUpdater.OnUpdate();
#if !GODOT && (UNITY_EDITOR || DEBUG)
                _updateElapsedMs = 0;
                _updateElapsedMs += _tapUpdater.UpdateElapsedMs;
                _updateElapsedMs += _holdUpdater.UpdateElapsedMs;
                _updateElapsedMs += _slideUpdater.UpdateElapsedMs;
                _updateElapsedMs += _touchUpdater.UpdateElapsedMs;
                _updateElapsedMs += _touchHoldUpdater.UpdateElapsedMs;
                _updateElapsedMs += _eachLineUpdater.UpdateElapsedMs;
                _updateElapsedMs += _slideOKUpdater.UpdateElapsedMs;
#endif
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
            using (UnityProfiler.Create("NoteManager.OnLateUpdate"))
#endif
            {
                _tapUpdater.OnLateUpdate();
                _holdUpdater.OnLateUpdate();
                _slideUpdater.OnLateUpdate();
                _touchUpdater.OnLateUpdate();
                _touchHoldUpdater.OnLateUpdate();
                _eachLineUpdater.OnLateUpdate();
                _slideOKUpdater.OnLateUpdate();
#if !GODOT && (UNITY_EDITOR || DEBUG)
                _lateUpdateElapsedMs = 0;
                _lateUpdateElapsedMs += _tapUpdater.LateUpdateElapsedMs;
                _lateUpdateElapsedMs += _holdUpdater.LateUpdateElapsedMs;
                _lateUpdateElapsedMs += _slideUpdater.LateUpdateElapsedMs;
                _lateUpdateElapsedMs += _touchUpdater.LateUpdateElapsedMs;
                _lateUpdateElapsedMs += _touchHoldUpdater.LateUpdateElapsedMs;
                _lateUpdateElapsedMs += _eachLineUpdater.LateUpdateElapsedMs;
                _lateUpdateElapsedMs += _slideOKUpdater.LateUpdateElapsedMs;
#endif
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnFixedUpdate()
        {
            using (UnityProfiler.Create("NoteManager.OnFixedUpdate"))
            {
                _tapUpdater.OnFixedUpdate();
                _holdUpdater.OnFixedUpdate();
                _slideUpdater.OnFixedUpdate();
                _touchUpdater.OnFixedUpdate();
                _touchHoldUpdater.OnFixedUpdate();
                _eachLineUpdater.OnFixedUpdate();
#if UNITY_EDITOR || DEBUG
                _fixedUpdateElapsedMs = 0;
                _fixedUpdateElapsedMs += _tapUpdater.FixedUpdateElapsedMs;
                _fixedUpdateElapsedMs += _holdUpdater.FixedUpdateElapsedMs;
                _fixedUpdateElapsedMs += _slideUpdater.FixedUpdateElapsedMs;
                _fixedUpdateElapsedMs += _touchUpdater.FixedUpdateElapsedMs;
                _fixedUpdateElapsedMs += _touchHoldUpdater.FixedUpdateElapsedMs;
                _fixedUpdateElapsedMs += _eachLineUpdater.FixedUpdateElapsedMs;
#endif
            }
        }
#endif
        /// <summary>Reserves the physical sources that can judge this hold without consuming gameplay clicks.</summary>
        /// <param name="sensor">The already rotated touch area of the note.</param>
        /// <param name="button">The corresponding ring button when it can also judge this note.</param>
        internal void ReportHoldInput(SensorArea sensor, ButtonZone? button)
        {
            _holdSources |= UiInputSource.From(sensor).Bit;
            if (button is { } zone)
            {
                _holdSources |= UiInputSource.From(zone).Bit;
            }
        }

        /// <summary>Blocks note input for UI commands, including a hold that outlasts its note tail.</summary>
        /// <param name="context">The scene dispatch following the current judgment pass.</param>
        internal void BlockUiInput(ref UiInputContext context)
        {
            if (!context.Frame.IsValid)
            {
                return;
            }
            if (_holdGeneration != context.Frame.Generation)
            {
                _holdGeneration = context.Frame.Generation;
                _heldUntilRelease = 0;
            }
            var blocked = _holdSources | (_heldUntilRelease & ~context.Frame.PressedSources);
            _heldUntilRelease = blocked & context.Frame.HeldSources;
            context.BlockSources(blocked);
        }

#if !GODOT
        public async UniTask InitAsync()
        {
            _holdSources = 0;
            _heldUntilRelease = 0;
            _tapUpdater.Init();
            _holdUpdater.Init();
            _slideUpdater.Init();
            _touchUpdater.Init();
            _touchHoldUpdater.Init();
            _eachLineUpdater.Init();
            _slideOKUpdater.Init();
        }
#endif
        internal void Clear()
        {
            _holdSources = 0;
            _heldUntilRelease = 0;
            //_tapUpdater.Clear();
            //_holdUpdater.Clear();
            //_slideUpdater.Clear();
            //_touchUpdater.Clear();
            //_touchHoldUpdater.Clear();
            //_eachLineUpdater.Clear();

            Array.Fill(_btnStatusInNextFrame, SwitchStatus.Off);
            Array.Fill(_btnStatusInThisFrame, SwitchStatus.Off);
            Array.Fill(_btnStatusInPreviousFrame, SwitchStatus.Off);
            Array.Fill(_sensorStatusInNextFrame, SwitchStatus.Off);
            Array.Fill(_sensorStatusInThisFrame, SwitchStatus.Off);
            Array.Fill(_sensorStatusInPreviousFrame, SwitchStatus.Off);
            _discardedClicks = InputManager.ClicksInThisFrame;
            _inputCleared = true;
            Array.Fill(_noteCurrentIndex, 0);
            Array.Fill(_touchCurrentIndex, 0);
        }
        public void ResetCounter()
        {
            for (var i = 0; i < 8; i++)
            {
                _noteCurrentIndex[i] = 0;
            }
            for (var i = 0; i < 33; i++)
            {
                _touchCurrentIndex[i] = 0;
            }
        }

        /// <summary>Gets the chart clock that maps press timestamps onto chart time.</summary>
        INoteTimeProvider? NoteTimeProvider
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
#if GODOT
            get => _noteTimeProvider;
#else
            get => _noteTimeProvider ??= Majdata<INoteController>.Instance;
#endif
        }

        /// <summary>Gets the judgment time of a click and checks its window when the press could be mapped.</summary>
        /// <param name="ticks">The timestamp of the consumed click, or zero when unknown.</param>
        /// <param name="fallbackSec">The current frame's chart time.</param>
        /// <param name="inputOffsetSec">The input delay to subtract from the chart time.</param>
        /// <param name="judgeWindow">The window to check for a mapped press, or null to accept any time.</param>
        /// <param name="seconds">The judgment time after applying the input delay.</param>
        /// <returns>Whether the click can be judged.</returns>
        bool TryGetClickJudgeTime(long ticks, float fallbackSec, float inputOffsetSec, in Range<float>? judgeWindow, out float seconds)
        {
            var provider = ticks != 0 && MajEnv.SystemSettings.Debug.InputTimestampJudge ? NoteTimeProvider : null;
            if (provider is null || !provider.TryGetMusicTimeAt(ticks, out seconds))
            {
                seconds = fallbackSec - inputOffsetSec;
                return true;
            }

            seconds -= inputOffsetSec;
            return judgeWindow is not { } range || range.InRange(seconds);
        }
        /// <summary>Updates the held states used by gameplay and slide checks.</summary>
        private void GameIOUpdate()
        {
            InputManager.ButtonStatusInPreviousFrame[..InputClickFrame.ButtonCount].CopyTo(_btnStatusInPreviousFrame);
            InputManager.ButtonStatusInThisFrame[..InputClickFrame.ButtonCount].CopyTo(_btnStatusInThisFrame);
            InputManager.SensorStatusInPreviousFrame.CopyTo(_sensorStatusInPreviousFrame);
            InputManager.SensorStatusInThisFrame.CopyTo(_sensorStatusInThisFrame);

#if !(UNITY_ANDROID || UNITY_IOS || GODOT_MOBILE)
            if (_isUseButtonRingForTouch)
            {
                for (var i = 0; i < InputClickFrame.ButtonCount; i++)
                {
                    _sensorStatusInThisFrame[i] |= _btnStatusInThisFrame[i];
                }
            }
#endif
        }

        /// <summary>Applies the simulated input prepared during the previous frame.</summary>
        private void AutoplayIOUpdate()
        {
            for (var i = 0; i < InputClickFrame.ButtonCount; i++)
            {
                _btnStatusInPreviousFrame[i] = _btnStatusInThisFrame[i];
                _btnStatusInThisFrame[i] = _btnStatusInNextFrame[i];
                _btnStatusInNextFrame[i] = SwitchStatus.Off;
            }
            for (var i = 0; i < InputClickFrame.SensorCount; i++)
            {
                var sensorState = _sensorStatusInNextFrame[i];
#if !(UNITY_ANDROID || UNITY_IOS || GODOT_MOBILE)
                if (_isUseButtonRingForTouch && i < InputClickFrame.ButtonCount)
                {
                    sensorState |= _btnStatusInThisFrame[i];
                }
#endif
                _sensorStatusInPreviousFrame[i] = _sensorStatusInThisFrame[i];
                _sensorStatusInThisFrame[i] = sensorState;
                _sensorStatusInNextFrame[i] = SwitchStatus.Off;
            }
        }

        /// <summary>Gets the real or simulated button clicks for the current note update.</summary>
        /// <param name="index">The validated gameplay button index.</param>
        /// <returns>The click timestamps in consumption order.</returns>
        private IReadOnlyList<long> GetButtonClicks(int index)
        {
            if (USERSETTING_IS_AUTOPLAY)
            {
                return GetSimulatedClicks(_btnStatusInPreviousFrame[index], _btnStatusInThisFrame[index]);
            }
            return _inputCleared ? Array.Empty<long>() : _frameClicks.GetButtonClicks(index);
        }

        /// <summary>Gets the real or simulated sensor clicks for the current note update.</summary>
        /// <param name="index">The validated logical sensor index.</param>
        /// <returns>The click timestamps in consumption order.</returns>
        private IReadOnlyList<long> GetSensorClicks(int index)
        {
            if (USERSETTING_IS_AUTOPLAY)
            {
                return GetSimulatedClicks(_sensorStatusInPreviousFrame[index], _sensorStatusInThisFrame[index]);
            }
            return _inputCleared ? Array.Empty<long>() : _frameClicks.GetSensorClicks(index);
        }

        /// <summary>Represents a simulated press edge as a single undated click.</summary>
        /// <param name="previous">The simulated state in the previous frame.</param>
        /// <param name="current">The simulated state in this frame.</param>
        /// <returns>The simulated click or an empty sequence.</returns>
        private static IReadOnlyList<long> GetSimulatedClicks(SwitchStatus previous, SwitchStatus current)
        {
            return previous == SwitchStatus.Off && current == SwitchStatus.On ? s_simulatedClick : Array.Empty<long>();
        }

        /// <summary>Checks whether real button clicks may also satisfy a click on the corresponding outer sensor.</summary>
        /// <param name="index">The logical sensor index.</param>
        /// <returns>Whether this sensor can fall back to that button's click cursor.</returns>
        private bool CanUseButtonClicksForSensor(int index)
        {
#if UNITY_ANDROID || UNITY_IOS || GODOT_MOBILE
            return false;
#else
            return !USERSETTING_IS_AUTOPLAY && _isUseButtonRingForTouch && index < InputClickFrame.ButtonCount &&
                   _sensorStatusInPreviousFrame[index] == SwitchStatus.Off;
#endif
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsCurrentNoteJudgeable(in TapQueueInfo queueInfo)
        {
            var keyIndex = queueInfo.KeyIndex - 1;
            if (!keyIndex.InRange(0, 7))
            {
                return false;
            }

            var currentIndex = _noteCurrentIndex[keyIndex];
            var index = queueInfo.Index;

            return index <= currentIndex;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsCurrentNoteJudgeable(in TouchQueueInfo queueInfo)
        {
            var sensorPos = queueInfo.SensorPos;
            if (sensorPos > SensorArea.E8 || sensorPos < SensorArea.A1)
            {
                return false;
            }
            var pos = (int)sensorPos;
            var index = queueInfo.Index;
            var currentIndex = _touchCurrentIndex[pos];

            return index <= currentIndex;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void NextNote(in TapQueueInfo queueInfo)
        {
            var keyIndex = queueInfo.KeyIndex - 1;
            if (!keyIndex.InRange(0, 7))
            {
                return;
            }
            ref var currentIndex = ref _noteCurrentIndex[keyIndex];

            currentIndex++;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void NextTouch(in TouchQueueInfo queueInfo)
        {
            var sensorPos = queueInfo.SensorPos;
            if (sensorPos > SensorArea.E8 || sensorPos < SensorArea.A1)
            {
                return;
            }
            var pos = (int)sensorPos;
            ref var currentIndex = ref _touchCurrentIndex[pos];

            currentIndex++;
        }
        /// <summary>Consumes one button click from the current frame.</summary>
        /// <param name="zone">The requested button.</param>
        /// <returns>Whether a click was consumed.</returns>
        public bool TryUseButtonClickEvent(ButtonZone? zone) => TryConsumeButtonClick(zone, out _);

        /// <summary>Consumes the next button click that can be judged in the given window.</summary>
        /// <param name="zone">The requested button.</param>
        /// <param name="fallbackSec">The current frame's chart time.</param>
        /// <param name="musicSec">The consumed click's chart time, or the frame time if unavailable.</param>
        /// <param name="judgeWindow">The allowed time range for a mapped click.</param>
        /// <returns>Whether a click in the window or a fallback click was consumed.</returns>
        public bool TryUseButtonClickEvent(ButtonZone? zone, float fallbackSec, out float musicSec, Range<float>? judgeWindow = null)
        {
            while (TryConsumeButtonClick(zone, out var ticks))
            {
                if (TryGetClickJudgeTime(ticks, fallbackSec, 0f, judgeWindow, out musicSec))
                {
                    return true;
                }
            }
            musicSec = fallbackSec;
            return false;
        }

        /// <summary>Consumes one button click and retrieves its input-clock timestamp.</summary>
        /// <param name="zone">The requested button.</param>
        /// <param name="ticks">The click timestamp, or zero when unavailable.</param>
        /// <returns>Whether a click was consumed.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool TryConsumeButtonClick(ButtonZone? zone, out long ticks)
        {
            ticks = 0;
            if (zone is null)
            {
                MajDebug.LogWarning(BUTTON_IS_NULL);
                return false;
            }
            if (zone < ButtonZone.A1 || zone > ButtonZone.A8)
            {
                MajDebug.LogWarning(BUTTON_OUT_OF_RANGE);
                return false;
            }

            var index = (int)zone;
            return TryConsumeClick(GetButtonClicks(index), ref _buttonClickCursors[index], out ticks);
        }

        /// <summary>Consumes one sensor click from the current frame.</summary>
        /// <param name="area">The requested sensor.</param>
        /// <returns>Whether a click was consumed.</returns>
        public bool TryUseSensorClickEvent(SensorArea? area) => TryConsumeSensorClick(area, out _);

        /// <summary>Consumes the next sensor click that can be judged in the given window.</summary>
        /// <param name="area">The requested sensor.</param>
        /// <param name="fallbackSec">The current frame's chart time.</param>
        /// <param name="musicSec">The mapped or fallback time after applying the input delay.</param>
        /// <param name="inputOffsetSec">The input delay to subtract from the chart time.</param>
        /// <param name="judgeWindow">The allowed time range for a mapped click.</param>
        /// <returns>Whether a click in the window or a fallback click was consumed.</returns>
        public bool TryUseSensorClickEvent(SensorArea? area, float fallbackSec, out float musicSec,
                                          float inputOffsetSec = 0f, Range<float>? judgeWindow = null)
        {
            while (TryConsumeSensorClick(area, out var ticks))
            {
                if (TryGetClickJudgeTime(ticks, fallbackSec, inputOffsetSec, judgeWindow, out musicSec))
                {
                    return true;
                }
            }
            musicSec = fallbackSec - inputOffsetSec;
            return false;
        }

        /// <summary>Consumes one sensor click and retrieves its input-clock timestamp.</summary>
        /// <param name="area">The requested sensor.</param>
        /// <param name="ticks">The click timestamp, or zero when unavailable.</param>
        /// <returns>Whether a click was consumed.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool TryConsumeSensorClick(SensorArea? area, out long ticks)
        {
            ticks = 0;
            if (area is null)
            {
                MajDebug.LogWarning(SENSOR_IS_NULL);
                return false;
            }
            if (area < SensorArea.A1 || area > SensorArea.E8)
            {
                MajDebug.LogWarning(SENSOR_OUT_OF_RANGE);
                return false;
            }

            var index = (int)area;
            if (TryConsumeClick(GetSensorClicks(index), ref _sensorClickCursors[index], out ticks))
            {
                return true;
            }
            return CanUseButtonClicksForSensor(index) &&
                   TryConsumeClick(GetButtonClicks(index), ref _buttonClickCursors[index], out ticks);
        }

        /// <summary>Consumes the next available click without changing the published input.</summary>
        /// <param name="clicks">The ordered timestamps for the zone.</param>
        /// <param name="cursor">The index of the next unconsumed timestamp.</param>
        /// <param name="ticks">The timestamp of the click, or zero when unavailable.</param>
        /// <returns>Whether a click was consumed.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryConsumeClick(IReadOnlyList<long> clicks, ref int cursor, out long ticks)
        {
            if (cursor >= clicks.Count)
            {
                ticks = 0;
                return false;
            }
            ticks = clicks[cursor];
            cursor++;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CheckSensorStatusInThisFrame(SensorArea? area, SwitchStatus targetState)
        {
            if (area is null)
            {
                MajDebug.LogWarning(SENSOR_IS_NULL);
                return default;
            }
            else if (area < SensorArea.A1 || area > SensorArea.E8)
            {
                MajDebug.LogWarning(SENSOR_OUT_OF_RANGE);
                return default;
            }

            return _sensorStatusInThisFrame[(int)area] == targetState;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CheckButtonStatusInThisFrame(ButtonZone? zone, SwitchStatus targetState)
        {
            if (zone is null)
            {
                MajDebug.LogWarning(BUTTON_IS_NULL);
                return default;
            }
            else if (zone < ButtonZone.A1 || zone > ButtonZone.A8)
            {
                MajDebug.LogWarning(BUTTON_OUT_OF_RANGE);
                return default;
            }

            return _btnStatusInThisFrame[(int)zone] == targetState;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CheckButtonStatusInPreviousFrame(ButtonZone? zone, SwitchStatus targetState)
        {
            if (zone is null)
            {
                MajDebug.LogWarning(BUTTON_IS_NULL);
                return default;
            }
            else if (zone < ButtonZone.A1 || zone > ButtonZone.A8)
            {
                MajDebug.LogWarning(BUTTON_OUT_OF_RANGE);
                return default;
            }

            return _btnStatusInPreviousFrame[(int)zone] == targetState;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CheckSensorStatusInPreviousFrame(SensorArea? area, SwitchStatus targetState)
        {
            if (area is null)
            {
                MajDebug.LogWarning(SENSOR_IS_NULL);
                return default;
            }
            else if (area < SensorArea.A1 || area > SensorArea.E8)
            {
                MajDebug.LogWarning(SENSOR_OUT_OF_RANGE);
                return default;
            }

            return _sensorStatusInPreviousFrame[(int)area] == targetState;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public SwitchStatus GetButtonStatusInThisFrame(ButtonZone? zone)
        {
            if (zone is null)
            {
                MajDebug.LogWarning(BUTTON_IS_NULL);
                return default;
            }
            else if (zone < ButtonZone.A1 || zone > ButtonZone.A8)
            {
                MajDebug.LogWarning(BUTTON_OUT_OF_RANGE);
                return default;
            }

            return _btnStatusInThisFrame[(int)zone];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public SwitchStatus GetButtonStatusInPreviousFrame(ButtonZone? zone)
        {
            if (zone is null)
            {
                MajDebug.LogWarning(BUTTON_IS_NULL);
                return default;
            }
            else if (zone < ButtonZone.A1 || zone > ButtonZone.A8)
            {
                MajDebug.LogWarning(BUTTON_OUT_OF_RANGE);
                return default;
            }

            return _btnStatusInPreviousFrame[(int)zone];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public SwitchStatus GetSensorStatusInThisFrame(SensorArea? area)
        {
            if (area is null)
            {
                MajDebug.LogWarning(SENSOR_IS_NULL);
                return default;
            }
            else if (area < SensorArea.A1 || area > SensorArea.E8)
            {
                MajDebug.LogWarning(SENSOR_OUT_OF_RANGE);
                return default;
            }

            return _sensorStatusInThisFrame[(int)area];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public SwitchStatus GetSensorStatusInPreviousFrame(SensorArea? area)
        {
            if (area is null)
            {
                MajDebug.LogWarning(SENSOR_IS_NULL);
                return default;
            }
            else if (area < SensorArea.A1 || area > SensorArea.E8)
            {
                MajDebug.LogWarning(SENSOR_OUT_OF_RANGE);
                return default;
            }

            return _sensorStatusInPreviousFrame[(int)area];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsButtonClickedInThisFrame(ButtonZone? zone)
        {
            if (zone is null)
            {
                MajDebug.LogWarning(BUTTON_IS_NULL);
                return default;
            }
            else if (zone < ButtonZone.A1 || zone > ButtonZone.A8)
            {
                MajDebug.LogWarning(BUTTON_OUT_OF_RANGE);
                return default;
            }
            return GetButtonClicks((int)zone).Count != 0;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsSensorClickedInThisFrame(SensorArea? area)
        {
            if(area is null)
            {
                MajDebug.LogWarning(SENSOR_IS_NULL);
                return default;
            }
            else if (area < SensorArea.A1 || area > SensorArea.E8)
            {
                MajDebug.LogWarning(SENSOR_OUT_OF_RANGE);
                return default;
            }
            var index = (int)area;
            return GetSensorClicks(index).Count != 0 ||
                   (CanUseButtonClicksForSensor(index) && GetButtonClicks(index).Count != 0);
        }

        /// <summary>Simulates one ring head with the selected DJAuto input priority and fallback.</summary>
        /// <param name="button">Button for the mapped lane.</param>
        /// <param name="sensor">Sensor for the same lane.</param>
        /// <param name="isBtnFirst">Whether to try the ring button before the touch panel.</param>
        /// <param name="policy">Whether a conflicting simulated press may use the alternate source.</param>
        internal void SimulateRingClick(ButtonZone? button, SensorArea sensor, bool isBtnFirst, DJAutoPolicyOption policy)
        {
            if (isBtnFirst)
            {
                _ = SimulateButtonClick(button) ||
                    (policy == DJAutoPolicyOption.Permissive && SimulateSensorClick(sensor));
            }
            else
            {
                _ = SimulateSensorClick(sensor) ||
                    (policy == DJAutoPolicyOption.Permissive && SimulateButtonClick(button));
            }
        }

        /// <summary>Samples a DJAuto slide contact against the actual touch-panel lookup table.</summary>
        /// <param name="cubeRay">Finger position in Unity playfield coordinates.</param>
        /// <param name="rad">Contact radius in the same world units.</param>
        /// <returns>The captured logical sensor mask for the slide inspector.</returns>
        internal ulong SimulateSlidePress(Vector4 cubeRay, float rad)
        {
            var positionSamples = ScreenTouchMapper.TouchPanelPositionSamples;
            if (positionSamples.IsEmpty)
            {
                // 触摸位置采样表尚未生成，没有可以读取的传感器
                return 0;
            }
            var p = 0UL;
            var pressedSensors = 0UL;
            unsafe
            {
                fixed (ulong* samplePtr = &positionSamples.GetPinnableReference())
                fixed (Vector4* circleSamplesPtr = &ScreenTouchMapper.UnitCircle.GetPinnableReference())
                {
                    MobileTouchPanelHelper.PositionHandle(cubeRay,
                        rad,
                        0,
                        0,
                        0,
                        0,
                        0,
                        ScreenTouchMapper.FINGER_RADIUS_SEGMENT_LENGTH,
                        ScreenTouchMapper.TOUCH_ANGLE_SMAPLE_COUNT,
                        samplePtr,
                        circleSamplesPtr,
                        ref p);
                }
                for (var i = 0; i < (int)SensorArea.C; i++)
                {
                    if ((p & (1UL << (i + 12))) != 0)
                    {
                        SimulateSensorPress((SensorArea)i);
                        pressedSensors |= 1UL << i;
                    }
                }
                if ((p & (0b11 << (16 + 12))) != 0)
                {
                    SimulateSensorPress(SensorArea.C);
                    pressedSensors |= 1UL << (int)SensorArea.C;
                }
                for (var i = 18; i < 34; i++)
                {
                    if ((p & (1UL << (i + 12))) != 0)
                    {
                        SimulateSensorPress((SensorArea)(i - 1));
                        pressedSensors |= 1UL << (i - 1);
                    }
                }
            }
            return pressedSensors;
        }

        public bool SimulateSensorPress(SensorArea? area)
        {
            if (area is null)
            {
                MajDebug.LogWarning(SENSOR_IS_NULL);
                return default;
            }
            else if (area < SensorArea.A1 || area > SensorArea.E8)
            {
                MajDebug.LogWarning(SENSOR_OUT_OF_RANGE);
                return default;
            }
            var i = (int)area;
            var raw = _sensorStatusInNextFrame[i];
            _sensorStatusInNextFrame[i] = SwitchStatus.On;

            return raw == SwitchStatus.Off;
        }
        public bool SimulateButtonPress(ButtonZone? zone)
        {
            if (zone is null)
            {
                MajDebug.LogWarning(BUTTON_IS_NULL);
                return default;
            }
            else if (zone < ButtonZone.A1 || zone > ButtonZone.A8)
            {
                MajDebug.LogWarning(BUTTON_OUT_OF_RANGE);
                return default;
            }

            var i = (int)zone;
            var raw = _btnStatusInNextFrame[i];
            _btnStatusInNextFrame[i] = SwitchStatus.On;

            return raw == SwitchStatus.Off;
        }
        public bool SimulateSensorClick(SensorArea? area)
        {
            if (area is null)
            {
                MajDebug.LogWarning(SENSOR_IS_NULL);
                return default;
            }
            else if (area < SensorArea.A1 || area > SensorArea.E8)
            {
                MajDebug.LogWarning(SENSOR_OUT_OF_RANGE);
                return default;
            }

            var i = (int)area;
            var raw = _sensorStatusInThisFrame[i] == SwitchStatus.Off &&
                      _sensorStatusInNextFrame[i] == SwitchStatus.Off;
            _sensorStatusInNextFrame[i] = SwitchStatus.On;

            return raw;
        }
        public bool SimulateButtonClick(ButtonZone? zone)
        {
            if (zone is null)
            {
                MajDebug.LogWarning(BUTTON_IS_NULL);
                return default;
            }
            else if (zone < ButtonZone.A1 || zone > ButtonZone.A8)
            {
                MajDebug.LogWarning(BUTTON_OUT_OF_RANGE);
                return default;
            }

            var i = (int)zone;
            var raw = _btnStatusInThisFrame[i] == SwitchStatus.Off &&
                      _btnStatusInNextFrame[i] == SwitchStatus.Off;
            _btnStatusInNextFrame[i] = SwitchStatus.On;

            return raw;
        }
        
    }
}
