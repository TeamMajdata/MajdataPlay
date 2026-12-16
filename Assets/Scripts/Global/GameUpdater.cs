using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Title;
using MajdataPlay.Scenes.List;
using MajdataPlay.Scenes.Login;
using MajdataPlay.Scenes.Setting;
using MajdataPlay.Scenes.SortFind;
using MajdataPlay.Scenes.Practice;
using MajdataPlay.Scenes.Result;
using MajdataPlay.Scenes.TotalResult;
using MajdataPlay.Scenes.Calibrator;
using MajdataPlay.IO;
using MajdataPlay.UnsafeKit;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using System.Threading;
using MajdataPlay.Net;
using MajdataPlay.Diagnostics;

#nullable enable
namespace MajdataPlay
{
    [DontDestroyOnLoad]
    internal class GameUpdater :  MajComponent
    {
        DummyTouchPanelRenderer _dummyTouchPanelRenderer;
        DummyLedRenderer _dummyLedRenderer;

        MajScenes _lastScene = MajScenes.Init;
        MajScenes _currentScene = MajScenes.Init;
        Task _onlineHeartbeatTask = Task.CompletedTask;
        CancellationTokenSource _heartbeatCts = new();
        TimeSpan _lastExecuteHeartbeatTime = TimeSpan.Zero;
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
            Profiler.BeginSample("GameUpdater.PreUpdate");
            try
            {
                OnPreUpdate();
            }
            catch(Exception e)
            {
                MajDebug.LogException(e);
            }
            Profiler.EndSample();
            Profiler.BeginSample("GameUpdater.Update");
            try
            {
                OnUpdate();
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
            Profiler.EndSample();
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void OnPreUpdate()
        {
            var timeProvider = MajTimeline.TimeProvider;
            var frameInputTicks = MajTimeline.OnPreUpdate();
            var sceneBeforeInput = SceneSwitcher.CurrentScene;
            InputManager.OnPreUpdate();
            var inputCutoffTicks = InputClock.Now;
            _dummyTouchPanelRenderer.OnPreUpdate();
            try
            {
                var currentScene = SceneSwitcher.CurrentScene;
                var uiFrame = InputManager.CurrentUiFrame;
                var canDispatchMenuInput = uiFrame.IsValid && sceneBeforeInput == currentScene;
                if (canDispatchMenuInput)
                {
                    DispatchSceneInput(uiFrame);
                }
                switch (currentScene)
                {
                    case MajScenes.Game:
                        Majdata<GamePlayManager>.Instance?.OnPreUpdate(timeProvider, frameInputTicks, inputCutoffTicks);
                        break;
                }
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
        }

        /// <summary>Dispatches one published frame to the enabled manager of the current menu scene.</summary>
        /// <param name="frame">The published input frame.</param>
        internal static void DispatchSceneInput(in UiInputFrame frame)
        {
            if (!frame.IsValid)
            {
                return;
            }
            var activeScene = SceneManager.GetActiveScene();
            switch (SceneSwitcher.CurrentScene)
            {
                case MajScenes.Title:
                    {
                        var manager = Majdata<TitleManager>.Instance;
                        if (IsCurrentSceneObject(manager, activeScene))
                        {
                            manager!.OnPreUpdate(frame);
                        }
                        break;
                    }
                case MajScenes.List:
                    {
                        var manager = Majdata<ListManager>.Instance;
                        if (IsCurrentSceneObject(manager, activeScene))
                        {
                            manager!.OnPreUpdate(frame);
                        }
                        break;
                    }
                case MajScenes.Login:
                    {
                        var manager = Majdata<LoginManager>.Instance;
                        if (IsCurrentSceneObject(manager, activeScene))
                        {
                            manager!.OnPreUpdate(frame);
                        }
                        break;
                    }
                case MajScenes.Setting:
                    {
                        var manager = Majdata<SettingManager>.Instance;
                        if (IsCurrentSceneObject(manager, activeScene))
                        {
                            manager!.OnPreUpdate(frame);
                        }
                        break;
                    }
                case MajScenes.SortFind:
                    {
                        var manager = Majdata<SortFindManager>.Instance;
                        if (IsCurrentSceneObject(manager, activeScene))
                        {
                            manager!.OnPreUpdate(frame);
                        }
                        break;
                    }
                case MajScenes.Practice:
                    {
                        var manager = Majdata<PracticeManager>.Instance;
                        if (IsCurrentSceneObject(manager, activeScene))
                        {
                            manager!.OnPreUpdate(frame);
                        }
                        break;
                    }
                case MajScenes.Result:
                    {
                        var manager = Majdata<ResultScreenManager>.Instance;
                        if (IsCurrentSceneObject(manager, activeScene))
                        {
                            manager!.OnPreUpdate(frame);
                        }
                        break;
                    }
                case MajScenes.TotalResult:
                    {
                        var manager = Majdata<TotalResultManager>.Instance;
                        if (IsCurrentSceneObject(manager, activeScene))
                        {
                            manager!.OnPreUpdate(frame);
                        }
                        break;
                    }
                case MajScenes.Calibrator:
                    {
                        var manager = Majdata<CalibratorManager>.Instance;
                        if (IsCurrentSceneObject(manager, activeScene))
                        {
                            manager!.OnPreUpdate(frame);
                        }
                        break;
                    }
            }
        }

        /// <summary>Checks that a manager is a live, enabled object in the active Unity scene.</summary>
        /// <param name="manager">The manager to validate.</param>
        /// <param name="activeScene">The active Unity scene.</param>
        /// <returns>True when the manager can receive this frame.</returns>
        private static bool IsCurrentSceneObject(MonoBehaviour? manager, Scene activeScene)
        {
            return manager != null && manager.isActiveAndEnabled && manager.gameObject.scene == activeScene;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void OnUpdate()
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
                        _onlineHeartbeatTask = Online.HeartbeatAsync(_heartbeatCts.Token).AsTask();
                        _lastExecuteHeartbeatTime = currentTime;
                        MajDebug.LogDebug("Online heartbeat requested");
                    }
                }

                switch (SceneSwitcher.CurrentScene)
                {
                    case MajScenes.Game:
                        Majdata<GamePlayManager>.Instance?.OnUpdate();
                        break;
                }
            }
            catch(Exception e)
            {
                MajDebug.LogException(e);
            }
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
    }
}
