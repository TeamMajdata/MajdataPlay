using System;
using System.Collections.Generic;
#if !GODOT
using MajdataPlay.Databases;
#endif
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Settings;
using MajdataPlay.Tests;

#nullable enable
namespace MajdataPlay.Tests.Game.Notes.PlayMode.Support
{
    /// <summary>
    /// Isolates a note test from the rest of the game: it installs fresh default settings, a fixed frame length and empty
    /// singleton holders, owns the Unity objects created by the test and restores every piece of static state it touched
    /// when disposed.
    /// </summary>
    internal sealed class NoteTestEnvironment : IDisposable
    {
        /// <summary>The frame length used for <see cref="MajTimeline.DeltaTime"/> during tests.</summary>
        public const float FrameLength = 1f / 60f;

        /// <summary>The user settings that were active before the test.</summary>
        private readonly UserSetting _savedUserSettings;

        /// <summary>The system settings that were active before the test.</summary>
        private readonly SystemSetting _savedSystemSettings;

        /// <summary>The running mode that was active before the test.</summary>
        private readonly RunningMode _savedMode;

        /// <summary>The unscaled frame delta that was active before the test.</summary>
        private readonly float _savedDeltaTime;

        /// <summary>The time scale that was active before the test.</summary>
        private readonly float _savedTimeScale;

        /// <summary>The singleton holders cleared for the test.</summary>
        private readonly List<SingletonSlot> _slots = new();

        /// <summary>The static arrays whose elements are restored after the test.</summary>
        private readonly List<StaticArraySnapshot> _arrays = new();

        /// <summary>The static scalar fields restored after the test, with their saved values.</summary>
        private readonly List<(Type Owner, string Name, object? Value)> _fields = new();

        /// <summary>Whether the environment has already been disposed.</summary>
        private bool _isDisposed;

        /// <summary>Captures the global state and installs the test defaults.</summary>
        public NoteTestEnvironment()
        {
            _savedUserSettings = MajEnv.UserSettings;
            _savedSystemSettings = MajEnv.SystemSettings;
            _savedMode = MajEnv.Mode;
            _savedDeltaTime = MajTimeline.UnscaledDeltaTime;
            _savedTimeScale = MajTimeline.TimeScale;

            CaptureSingletons();
            CaptureStaticArrays();
#if !GODOT
#if !(UNITY_ANDROID || UNITY_IOS)
            CaptureField(typeof(NoteManager), "_isUseButtonRingForTouch");
#endif
            CaptureField(typeof(EachLineDrop), "_curvSprites");
            CaptureField(typeof(EachLineDrop), "_isCurvSpritesInited");
            CaptureField(typeof(SlideOK), "s_GlobalSortingOrder");
#endif

            UserSettings = new UserSetting();
            SystemSettings = new SystemSetting();
            SystemSettings.Debug.TapPoolCapacity = 0;
            SystemSettings.Debug.HoldPoolCapacity = 0;
            SystemSettings.Debug.TouchPoolCapacity = 0;
            SystemSettings.Debug.TouchHoldPoolCapacity = 0;
            SystemSettings.Debug.EachLinePoolCapacity = 0;
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.UserSettings), UserSettings);
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SystemSettings), SystemSettings);
            MajEnv.Mode = RunningMode.View;
            MajTimeline.TimeScale = 1f;
            SetDeltaTime(FrameLength);
        }

        /// <summary>Gets the fresh user settings object installed for the test.</summary>
        public UserSetting UserSettings { get; }

        /// <summary>Gets the fresh system settings object installed for the test.</summary>
        public SystemSetting SystemSettings { get; }

#if !GODOT
        /// <summary>Gets the tracker that destroys every Unity object created by the test.</summary>
        public TestObjects Objects { get; } = new();
#endif

        /// <summary>Sets the unscaled frame delta reported by <see cref="MajTimeline"/>.</summary>
        /// <param name="seconds">The frame delta in seconds.</param>
        public static void SetDeltaTime(float seconds)
        {
            PrivateMember.SetStaticProperty(typeof(MajTimeline), nameof(MajTimeline.UnscaledDeltaTime), seconds);
        }

        /// <summary>Destroys the test objects and restores every captured static value.</summary>
        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
#if !GODOT
            Objects.Dispose();
#endif
            foreach (var slot in _slots)
            {
                slot.Restore();
            }
            foreach (var array in _arrays)
            {
                array.Restore();
            }
            foreach (var (owner, name, value) in _fields)
            {
                PrivateMember.SetStaticField(owner, name, value);
            }
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.UserSettings), _savedUserSettings);
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SystemSettings), _savedSystemSettings);
            MajEnv.Mode = _savedMode;
            MajTimeline.TimeScale = _savedTimeScale;
            SetDeltaTime(_savedDeltaTime);
        }

        /// <summary>Captures and clears every singleton holder used by the gameplay note components.</summary>
        private void CaptureSingletons()
        {
            _slots.Add(SingletonSlot.Capture<INoteController>());
            _slots.Add(SingletonSlot.Capture<NoteManager>());
            _slots.Add(SingletonSlot.Capture<NoteEffectManager>());
            _slots.Add(SingletonSlot.Capture<NoteEffectPool>());
            _slots.Add(SingletonSlot.Capture<NoteAudioManager>());
            _slots.Add(SingletonSlot.Capture<NotePoolManager>());
#if !GODOT
            _slots.Add(SingletonSlot.Capture<MultTouchHandler>());
#endif
            _slots.Add(SingletonSlot.Capture<ObjectCounter>());
            _slots.Add(SingletonSlot.Capture<NoteLoader>());
#if !GODOT
            _slots.Add(SingletonSlot.Capture<FireworkDisplayer>());
#endif
            _slots.Add(SingletonSlot.Capture<GameInfo>());
            _slots.Add(SingletonSlot.Capture<GamePlayManager>());
#if !GODOT
            _slots.Add(SingletonSlot.Capture<XxlbAnimationController>());
#endif
            _slots.Add(SingletonSlot.Capture<SkinManager>());
            _slots.Add(SingletonSlot.Capture<AudioManager>());
#if !GODOT
            _slots.Add(SingletonSlot.Capture<GameRuntime>());
            _slots.Add(SingletonSlot.Capture<TapUpdater>());
            _slots.Add(SingletonSlot.Capture<HoldUpdater>());
            _slots.Add(SingletonSlot.Capture<SlideUpdater>());
            _slots.Add(SingletonSlot.Capture<TouchUpdater>());
            _slots.Add(SingletonSlot.Capture<TouchHoldUpdater>());
            _slots.Add(SingletonSlot.Capture<EachLineUpdater>());
            _slots.Add(SingletonSlot.Capture<SlideOKUpdater>());
#endif
        }

        /// <summary>Captures the static arrays that the note components and their collaborators write into.</summary>
        private void CaptureStaticArrays()
        {
            foreach (var name in new[] { "_tapLines", "_starLines", "_holdEnds", "_touchHoldFans", "_touchHoldBreakFans", "_touchHoldMineFans", "_touchHoldBreakMineFans" })
            {
                _arrays.Add(StaticArraySnapshot.Capture(typeof(SkinManager), name));
            }
            foreach (var name in new[] { "_isHasTap", "_isHasHold", "_isHasTouch", "_isHasTouchHold" })
            {
                _arrays.Add(StaticArraySnapshot.Capture(typeof(NoteLoader), name));
            }
#if !GODOT
            foreach (var name in new[] { "_noteSFXPlaybackRequests", "_noteSFXs" })
            {
                _arrays.Add(StaticArraySnapshot.Capture(typeof(NoteAudioManager), name));
            }
#endif
            foreach (var name in new[] { "_judgedTapCount", "_judgedHoldCount", "_judgedTouchCount", "_judgedTouchHoldCount", "_judgedSlideCount", "_judgedBreakCount", "_totalJudgedCount" })
            {
                _arrays.Add(StaticArraySnapshot.Capture(typeof(ObjectCounter), name));
            }
            foreach (var name in new[] { "_btnStatusInThisFrame", "_btnStatusInPreviousFrame", "_sensorStatusInThisFrame", "_sensorStatusInPreviousFrame" })
            {
                _arrays.Add(StaticArraySnapshot.Capture(typeof(InputManager), name));
            }
        }

        /// <summary>Saves the value of a static field so it can be restored.</summary>
        /// <param name="owner">The declaring type.</param>
        /// <param name="name">The field name.</param>
        private void CaptureField(Type owner, string name)
        {
            _fields.Add((owner, name, PrivateMember.GetStaticField<object?>(owner, name)));
        }
    }
}
