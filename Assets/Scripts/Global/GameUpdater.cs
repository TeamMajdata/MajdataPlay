#if GODOT
using SceneSwitcher = MajdataPlay.GodotPlayer.PlayerSession;
#else
using MajdataPlay.Scenes.Game;
using MajdataPlay.IO;
using MajdataPlay.UnsafeKit;
using MajdataPlay.Utils;
#endif
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
#if !GODOT
using UnityEngine;
using UnityEngine.Profiling;
#endif
using System.Threading;
using MajdataPlay.Net;
using MajdataPlay.Diagnostics;

#nullable enable
namespace MajdataPlay
{
#if GODOT
    /// <summary>Runs the shared heartbeat policy from Godot's session update.</summary>
    internal sealed class GameUpdater : IDisposable
    {
#else
    [DontDestroyOnLoad]
    internal class GameUpdater :  MajComponent
    {
        DummyTouchPanelRenderer _dummyTouchPanelRenderer;
        DummyLedRenderer _dummyLedRenderer;

        /// <summary>Owns a single dynamic mesh for all screen and mouse contacts.</summary>
        private TouchRadiusOverlay? _touchRadiusOverlay;

#endif
        MajScenes _lastScene = MajScenes.Init;
        MajScenes _currentScene = MajScenes.Init;
        Task _onlineHeartbeatTask = Task.CompletedTask;
        CancellationTokenSource _heartbeatCts = new();
        TimeSpan _lastExecuteHeartbeatTime = TimeSpan.Zero;
#if !GODOT
        protected override void Awake()
        {
            base.Awake();
            Majdata<GameUpdater>.SetAsSingleton(this);
        }
        void Start()
        {
            _dummyTouchPanelRenderer = Majdata<DummyTouchPanelRenderer>.Instance!;
            _dummyLedRenderer = Majdata<DummyLedRenderer>.Instance!;
        }

        //void FixedUpdate()
        //{
        //    var gpManager = MajInstanceHelper<GamePlayManager>.Instance;
        //    var noteManager = MajInstanceHelper<NoteManager>.Instance;

        //    gpManager?.OnFixedUpdate();
        //    noteManager?.OnFixedUpdate();
        //    _inputManager.OnFixedUpdate();
        //}
        void Update()
        {
            var gameplayInput = default(UiInputFrame);
            Profiler.BeginSample("GameUpdater.PreUpdate");
            try
            {
                gameplayInput = OnPreUpdate();
            }
            catch(Exception e)
            {
                MajDebug.LogException(e);
            }
            Profiler.EndSample();
            Profiler.BeginSample("GameUpdater.Update");
            try
            {
                OnUpdate(gameplayInput);
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
            Profiler.EndSample();
        }
        /// <summary>Samples devices and dispatches menus before updating the rest of the frame.</summary>
        /// <returns>The Game publication deferred until notes have updated, or an empty frame.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private UiInputFrame OnPreUpdate()
        {
            var timeProvider = MajTimeline.TimeProvider;
            var frameInputTicks = MajTimeline.OnPreUpdate();
            var sceneBeforeInput = SceneSwitcher.CurrentScene;
            InputManager.OnPreUpdate();
            var inputCutoffTicks = InputClock.Now;
            _dummyTouchPanelRenderer.OnPreUpdate();
            var currentScene = SceneSwitcher.CurrentScene;
            var uiFrame = sceneBeforeInput == currentScene ? InputManager.CurrentUiFrame : default;
            if (currentScene == MajScenes.Game)
            {
                Majdata<GamePlayManager>.Instance?.OnPreUpdate(timeProvider, frameInputTicks, inputCutoffTicks);
                return uiFrame;
            }
            if (uiFrame.IsValid)
            {
                UiInputRouter.Dispatch(uiFrame);
            }
            return default;
        }

        /// <summary>Runs gameplay and then delivers its input to the active root.</summary>
        /// <param name="gameplayInput">The frame captured before note judgment.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void OnUpdate(in UiInputFrame gameplayInput)
#else
        /// <summary>Retains Unity's scene change cancellation and periodic account refresh.</summary>
        internal void TickHeartbeat()
#endif
        {
            try
            {
                _lastScene = _currentScene;
                _currentScene = SceneSwitcher.CurrentScene;

                if(_currentScene == MajScenes.Game && _lastScene != MajScenes.Game)
                {
                    if(!_onlineHeartbeatTask.IsCompleted)
                    {
                        _heartbeatCts.Cancel();
                        _heartbeatCts = new();
                        MajDebug.LogDebug("Online heartbeat task cancellation has been requested");
                    }
                }
                else if(_currentScene != MajScenes.Game)
                {
                    var currentTime = MajTimeline.UnscaledTime;
                    if(_onlineHeartbeatTask.IsCompleted && (currentTime - _lastExecuteHeartbeatTime).TotalMinutes > 5)
                    {
                        _onlineHeartbeatTask = MajEnv.Online.HeartbeatAsync(_heartbeatCts.Token).AsTask();
                        _lastExecuteHeartbeatTime = currentTime;
                        MajDebug.LogDebug("Online heartbeat requested");
                    }
                }

#if !GODOT
                switch (SceneSwitcher.CurrentScene)
                {
                    case MajScenes.Game:
                        Majdata<GamePlayManager>.Instance?.OnUpdate();
                        if (gameplayInput.IsValid && SceneSwitcher.CurrentScene == MajScenes.Game)
                        {
                            UiInputRouter.Dispatch(gameplayInput);
                        }
                        break;
                }
#endif
            }
            catch(Exception e)
            {
                MajDebug.LogException(e);
            }
        }
        /// <summary>Creates the overlay only after a visible contact and reuses it across scenes.</summary>
#if GODOT
        /// <summary>Stops a refresh before disposing the session's network clients.</summary>
        public void Dispose()
        {
            _heartbeatCts.Cancel();
            _heartbeatCts.Dispose();
        }
#else
        private void UpdateTouchRadii()
        {
            var samples = TouchRadiusFrame.Samples;
            if (samples.IsEmpty)
            {
                _touchRadiusOverlay?.Hide();
                return;
            }
            if (_touchRadiusOverlay == null)
            {
                var overlay = new GameObject(nameof(TouchRadiusOverlay));
                overlay.transform.SetParent(Transform, false);
                _touchRadiusOverlay = overlay.AddComponent<TouchRadiusOverlay>();
            }
            _touchRadiusOverlay.Draw(samples);
        }

        private void OnDisable()
        {
            _touchRadiusOverlay?.Hide();
        }

        void LateUpdate()
        {
            Profiler.BeginSample("GameUpdater.LateUpdate");
            try
            {
                switch (SceneSwitcher.CurrentScene)
                {
                    case MajScenes.Game:
                        Majdata<GamePlayManager>.Instance?.OnLateUpdate();
                        break;
                }
                CabinetLed.OnLateUpdate();
                _dummyLedRenderer.OnLateUpdate();
                UpdateTouchRadii();
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
            finally
            {
                UiInputFrameClock.OnLateUpdate();
                Profiler.EndSample();
            }
        }
#endif
    }
}
