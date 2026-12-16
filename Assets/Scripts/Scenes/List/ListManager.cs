using Cysharp.Threading.Tasks;
using LitMotion;
using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings.Runtime;
using MajdataPlay.Settings.Sync;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Serialization;
#nullable enable
namespace MajdataPlay.Scenes.List
{
    public class ListManager : MonoBehaviour, ISceneManager
    {
        private const int MAX_ALLOWED_INACTIVE_TIME_MIN = 5;
        public CancellationToken CancellationToken
        {
            get
            {
                return _cts.Token;
            }
        }
        public static List<Task> AllBackgroundTasks { get; } = new(8192);

        // Update control
        private bool _isInited = false;
        private bool _isExited = false;

        private bool _isOnlineEnabled = false;

        private bool _isPlayedExplosion = false;

        private float _recommendRefreshTimer = 0f;
        private float _inactiveTimeSec = 0f;

        [SerializeField]
        [FormerlySerializedAs("coverListManager")]
        private CoverListManager _coverListManager;

        [SerializeField]
        [FormerlySerializedAs("collectionListManager")]
        private CollectionListManager _collectionListManager;

        [SerializeField]
        [FormerlySerializedAs("userProfileDisplayer")]
        private UserInfoDisplayer _userProfileDisplayer;

        [SerializeField]
        [FormerlySerializedAs("favoriteAdder")]
        private FavoriteAdder _favoriteAdder;

        private const float AUTO_SLIDE_INTERVAL_SEC = 0.15f;
        private const float AUTO_SLIDE_TRIGGER_TIME_SEC = 0.4f;
        private const float LOGOUT_TRIGGER_TIME_SEC = 1f;
        // How often the List checks for recommendation feeds to fetch again (SongStorage refetches those older
        // than 10 minutes), so the server's 30-minute impression window does not lapse while the player browses
        private const float RECOMMEND_REFRESH_CHECK_SEC = 60f;
        private const int QUICK_SLIDE_POSITION_INCREASE = 9;
        private const float QUICK_SLIDE_DURATION_SEC = 0.5f;

        private int _quickSlideRemaining = 0;
        private int _quickSlideDirection = 0;
        private MotionHandle _quickSlideAnim;

        private readonly ListConfig _listConfig = MajEnv.RuntimeConfig.List;
        private readonly CancellationTokenSource _cts = new();
        private readonly QuickSlideJudge _quickSlideJudge = new();
        private InputRepeatState _listSlideInput;

        /// <summary>Tracks how long the center sensor has been held for random selection.</summary>
        private UiHoldState _centerHold;

        /// <summary>Tracks how long the A4 button has been held for practice entry.</summary>
        private UiHoldState _practiceHold;

        /// <summary>Tracks how long the A5 button has been held for logout.</summary>
        private UiHoldState _logoutHold;

        /// <summary>Tracks how long the P1 button has been held for refresh.</summary>
        private UiHoldState _refreshHold;

        /// <summary>All buttons sampled from the published control state, indexed by <see cref="ButtonZone"/>.</summary>
        private readonly UiActionBinding _buttons = UiActionBinding.AllButtons(UiActionSampling.ControlState, UiActionAggregation.PerSource);

        /// <summary>All sensors sampled from the published control state, indexed by <see cref="SensorArea"/>.</summary>
        private readonly UiActionBinding _sensors = UiActionBinding.AllSensors(UiActionSampling.ControlState, UiActionAggregation.PerSource);

        /// <summary>All sensors sampled from the raw previous/current statuses, indexed by <see cref="SensorArea"/>.</summary>
        private readonly UiActionBinding _rawSensors = UiActionBinding.AllSensors(UiActionSampling.RawState, UiActionAggregation.PerSource);

        /// <summary>Whether an any-area callback was recorded for the current input frame.</summary>
        private bool _hasAnyInputSignal;

        /// <summary>The frame of the recorded any-area callback.</summary>
        private ulong _anyInputFrame;

        /// <summary>The input generation of the recorded any-area callback.</summary>
        private uint _anyInputGeneration;

        /// <summary>The frame number of the last dispatched input frame.</summary>
        private ulong _lastInputFrame;

        /// <summary>The input generation of the last dispatched input frame.</summary>
        private uint _lastInputGeneration;

        /// <summary>Whether an input frame has been dispatched to this manager.</summary>
        private bool _hasInputFrame;

        /// <summary>The interpolated quick-slide progress, written only by the motion binding.</summary>
        private float _quickSlideProgress;

        /// <summary>The signed integer target of the active quick-slide motion.</summary>
        private float _quickSlideMotionTarget;

        /// <summary>The integer direction applied by the active quick-slide motion.</summary>
        private int _quickSlideMotionDirection;

        /// <summary>The number of steps already applied by the active quick-slide motion.</summary>
        private int _quickSlideAppliedSteps;

        /// <summary>Whether a quick-slide motion is currently being consumed.</summary>
        private bool _quickSlideMotionActive;

        private void Awake()
        {
            Majdata<ListManager>.Instance = this;
            InputManager.TouchButtonRingEdge = 4.8f;
            try
            {
                // One linear pass. Removing by indices collected out of order shifted every later index and
                // removed the wrong tasks once the list exceeded the old parallel threshold.
                AllBackgroundTasks.RemoveAll(task => task is null || task.IsCompleted);
            }
            catch (Exception ex)
            {
                MajDebug.LogError("[ListManager] [Awake] " + ex.Message);
            }
            _isOnlineEnabled = MajEnv.SystemSettings.Network.Online.Enable;


            _favoriteAdder.PressToAddTime = 0.5f;
            _favoriteAdder.PressToRemoveTime = 0.5f;

            SongStorage.RestoreSelection();

            InputManager.BindAnyArea(OnAnyInput);
        }
        private void Start()
        {
            _coverListManager = Majdata<CoverListManager>.Instance!;
            _collectionListManager = Majdata<CollectionListManager>.Instance!;
            InitializeCoverListAsync().Forget();
            var selectsfx = MajInstances.AudioManager.GetSFX("bgm_select.mp3");
            if (!selectsfx.IsPlaying)
            {
                MajInstances.AudioManager.PlaySFX("bgm_select.mp3", true);
                var list = new string[] { "select_song.wav", "select_song_2.wav", "select_song_3.wav", "select_song_4.wav" };
                MajInstances.AudioManager.PlaySFX(list[UnityEngine.Random.Range(0, list.Length)]);
            }
            DisplayUserInfo();
        }

        private void DisplayUserInfo()
        {
            //TODO: display multiple endpoints
            var apiEndpoint = MajEnv.ApiEndpoints.FirstOrDefault(x => x.RuntimeConfig.IsLoggedIn)
                           ?? MajEnv.ApiEndpoints.FirstOrDefault();

            _userProfileDisplayer.DisplayUserInfo(apiEndpoint);
        }

        private async UniTaskVoid InitializeCoverListAsync()
        {
            try
            {
                await UniTask.Yield();
                _collectionListManager.Init();
                //_coverListDisplayer.SwitchToDirList();
                //_coverListDisplayer.SwitchToSongList();
                await UniTask.Yield();
            }
            finally
            {
                MajInstances.SceneSwitcher.FadeOut();
                _listSlideInput.SuppressUntilRelease();
                _isInited = true;
                CabinetLed.SetButtonLight(Color.green, 3);
                CabinetLed.SetButtonLight(Color.red, 4);
                CabinetLed.SetButtonLight(Color.blue, 2);
                CabinetLed.SetButtonLight(Color.blue, 5);
                CabinetLed.SetButtonLight(Color.yellow, 6);
                CabinetLed.SetButtonLight(Color.yellow, 1);
            }
        }
        /// <summary>Unregisters this manager's input actions when the scene component is disabled.</summary>
        private void OnDisable()
        {
            CancelInput();
            _hasInputFrame = false;
            _hasAnyInputSignal = false;
        }

        /// <summary>Cancels every input binding and timer owned by this manager.</summary>
        private void CancelInput()
        {
            _buttons.Cancel();
            _sensors.Cancel();
            _rawSensors.Cancel();
            _listSlideInput.Reset();
            _centerHold.Cancel();
            _practiceHold.Cancel();
            _logoutHold.Cancel();
            _refreshHold.Cancel();
            _quickSlideAnim.TryCancel();
            _quickSlideMotionActive = false;
            _quickSlideRemaining = 0;
            _quickSlideDirection = 0;
            _quickSlideProgress = 0f;
        }

        private void OnDestroy()
        {
            _isExited = true;
            _cts.Cancel();

            InputManager.TouchButtonRingEdge = 5.4f;
            InputManager.UnbindAnyArea(OnAnyInput);
            if (ReferenceEquals(Majdata<ListManager>.Instance, this))
            {
                Majdata<ListManager>.Free();
            }
            MajEnv.SharedHttpClient.CancelPendingRequests();
        }
        private void Update()
        {
            if (_isExited || !_isInited)
            {
                return;
            }
            var deltaTime = MajTimeline.UnscaledDeltaTime;
            if (float.IsFinite(deltaTime) && deltaTime > 0f)
            {
                _recommendRefreshTimer += deltaTime;
            }
            if (_recommendRefreshTimer >= RECOMMEND_REFRESH_CHECK_SEC)
            {
                _recommendRefreshTimer = 0f;
                _ = SongStorage.RefreshStaleRecommendAsync();
            }
            ApplyQuickSlideMotion();
            if (_quickSlideRemaining == 0)
            {
                if (float.IsFinite(deltaTime) && deltaTime > 0f)
                {
                    _inactiveTimeSec += deltaTime;
                }
                if (_isOnlineEnabled && TimeSpan.FromSeconds(_inactiveTimeSec) > TimeSpan.FromMinutes(MAX_ALLOWED_INACTIVE_TIME_MIN))
                {
                    EnterLogin();
                    return;
                }
            }
        }

        /// <summary>Applies the steps crossed by the motion's interpolated value without performing business in the motion callback.</summary>
        private void ApplyQuickSlideMotion()
        {
            if (!_quickSlideMotionActive)
            {
                return;
            }
            var progress = _quickSlideProgress;
            var completedSteps = Mathf.FloorToInt(Mathf.Abs(progress) + 0.0001f);
            var targetSteps = Mathf.RoundToInt(Mathf.Abs(_quickSlideMotionTarget));
            while (_quickSlideAppliedSteps < completedSteps && _quickSlideRemaining > 0)
            {
                _quickSlideAppliedSteps++;
                _quickSlideRemaining--;
                _coverListManager.SlideList(_quickSlideMotionDirection, loadDelayMS: 1000);
            }
            if (completedSteps >= targetSteps)
            {
                _quickSlideMotionActive = false;
                _quickSlideRemaining = 0;
                _quickSlideDirection = 0;
            }
        }

        /// <summary>Starts a motion that only interpolates the slide progress value.</summary>
        private void StartQuickSlideMotion()
        {
            _quickSlideAnim.TryCancel();
            _quickSlideProgress = 0f;
            _quickSlideAppliedSteps = 0;
            _quickSlideMotionTarget = _quickSlideRemaining * _quickSlideDirection;
            _quickSlideMotionDirection = _quickSlideDirection;
            _quickSlideMotionActive = true;
            _quickSlideAnim = LMotion.Create(0f, _quickSlideMotionTarget, QUICK_SLIDE_DURATION_SEC)
                                     .WithEase(Ease.Linear)
                                     .Bind(x => _quickSlideProgress = x);
        }

        /// <summary>Processes the published input frame for quick slides, sensors and buttons.</summary>
        /// <param name="frame">The published input frame.</param>
        internal void OnPreUpdate(in UiInputFrame frame)
        {
            if (!frame.IsValid)
            {
                return;
            }
            if (_hasAnyInputSignal && _anyInputFrame == frame.Frame && _anyInputGeneration == frame.Generation)
            {
                _inactiveTimeSec = 0f;
            }
            _hasAnyInputSignal = false;
            if (_isExited || !_isInited)
            {
                return;
            }
            if (_hasInputFrame && _lastInputFrame == frame.Frame && _lastInputGeneration == frame.Generation)
            {
                return;
            }
            _hasInputFrame = true;
            _lastInputFrame = frame.Frame;
            _lastInputGeneration = frame.Generation;

            var buttons = _buttons.Sample(frame);
            var sensors = _sensors.Sample(frame);
            var rawSensors = _rawSensors.Sample(frame);

            _quickSlideJudge.OnUpdate(rawSensors, _rawSensors);
            var isMathed = false;
            if (_quickSlideJudge.IsLeftMatch)
            {
                isMathed = true;
                if (_quickSlideDirection == -1)
                {
                    _quickSlideRemaining -= QUICK_SLIDE_POSITION_INCREASE;
                    if (_quickSlideRemaining < 0)
                    {
                        _quickSlideDirection = 1;
                        _quickSlideRemaining *= -1;
                    }
                }
                else
                {
                    _quickSlideDirection = 1;
                    _quickSlideRemaining += QUICK_SLIDE_POSITION_INCREASE;
                }
                MajDebug.LogDebug($"[List] Quick slide remaining: {_quickSlideRemaining}");
            }
            else if (_quickSlideJudge.IsRightMatch)
            {
                isMathed = true;
                if (_quickSlideDirection == 1)
                {
                    _quickSlideRemaining -= QUICK_SLIDE_POSITION_INCREASE;
                    if (_quickSlideRemaining < 0)
                    {
                        _quickSlideDirection = -1;
                        _quickSlideRemaining *= -1;
                    }
                }
                else
                {
                    _quickSlideDirection = -1;
                    _quickSlideRemaining += QUICK_SLIDE_POSITION_INCREASE;
                }
                MajDebug.LogDebug($"[List] Quick slide remaining: {_quickSlideRemaining}");
            }
            if (isMathed)
            {
                StartQuickSlideMotion();
            }
            if (_quickSlideRemaining == 0)
            {
                var areaIgnoreList = (stackalloc bool[33]);
                _quickSlideJudge.GenerateIgnoreAreaList(areaIgnoreList);
                SensorCheck(areaIgnoreList, sensors, rawSensors);
                ButtonCheck(buttons);
            }
        }
        private void OnAnyInput(object? sender, InputEventArgs args)
        {
            _hasAnyInputSignal = true;
            _anyInputFrame = MajTimeline.FrameCount;
            _anyInputGeneration = InputManager.UiInputGeneration;
        }
        private void SensorCheck(ReadOnlySpan<bool> areaIgnoreList, in UiActionSnapshot sensors, in UiActionSnapshot rawSensors)
        {
            if (_isExited || !_isInited)
            {
                return;
            }

            if (_sensors.WasPressed(sensors, SensorArea.B8))
            {
                _collectionListManager.PreviousCollection();
                return;
            }
            else if (_sensors.WasPressed(sensors, SensorArea.B1))
            {
                _collectionListManager.NextCollection();
                return;
            }

            if (_sensors.WasPressed(sensors, SensorArea.D5) || _sensors.WasPressed(sensors, SensorArea.E5))
            {
                var list = new string[]
                {
                    "no_touch.wav",
                    "no_touch_2.wav",
                    "no_touch_3.wav",
                    "no_touch_4.wav",
                    "no_touch_5.wav",
                    "no_touch_6.wav",
                    "no_touch_7.wav"
                };
                MajInstances.AudioManager.PlaySFX(list[UnityEngine.Random.Range(0, list.Length)]);
                XxlbAnimation.instance.PlayTouchAnimation();
            }
            if (areaIgnoreList[(int)SensorArea.B2])
            {
                _favoriteAdder.SetState(false);
            }
            else if (!_favoriteAdder.State && _rawSensors.WasPressed(rawSensors, SensorArea.B2))
            {
                _favoriteAdder.SetState(true);
            }
            else if (_favoriteAdder.State && !_rawSensors.IsHeld(rawSensors, SensorArea.B2))
            {
                _favoriteAdder.SetState(false);
            }
            if (!areaIgnoreList[(int)SensorArea.C])
            {
                if (!_centerHold.IsHeld)
                {
                    if (_rawSensors.WasPressed(rawSensors, SensorArea.C))
                    {
                        _centerHold.Begin();
                    }
                }
                else if (_rawSensors.IsHeld(rawSensors, SensorArea.C))
                {
                    if (_centerHold.IsAtLeast(1f))
                    {
                        _centerHold.Cancel();
                        _coverListManager.RandomSelect();
                    }
                    else
                    {
                        _centerHold.Advance(true, MajTimeline.DeltaTime);
                    }
                }
                else
                {
                    _centerHold.Cancel();
                }
            }
        }
        private void ButtonCheck(in UiActionSnapshot buttons)
        {
            if (_isExited || !_isInited)
            {
                return;
            }

            var deltaTime = MajTimeline.DeltaTime;
            var a1Pressed = _buttons.WasPressed(buttons, ButtonZone.A1);
            var a3Held = _buttons.IsHeld(buttons, ButtonZone.A3);
            var a4Held = _buttons.IsHeld(buttons, ButtonZone.A4);
            var a5Held = _buttons.IsHeld(buttons, ButtonZone.A5);
            var a6Held = _buttons.IsHeld(buttons, ButtonZone.A6);
            var a8Pressed = _buttons.WasPressed(buttons, ButtonZone.A8);
            var p1Held = _buttons.IsHeld(buttons, ButtonZone.P1);

            _logoutHold.Advance(a5Held, deltaTime);
            _refreshHold.Advance(p1Held, deltaTime);

            if (_buttons.WasReleaseCompleted(buttons, ButtonZone.A4))
            {
                var releasedHeldDuration = _buttons.GetSourceReleaseHeldDuration(ButtonZone.A4);
                if (releasedHeldDuration > 1f && _coverListManager.SelectedSong is not null)
                {
                    EnterPractice();
                }
                else if (_collectionListManager.SelectedCollection.Type == ChartStorageType.Dan)
                {
                    EnterDan();
                }
                else if (_coverListManager.SelectedSong is not null)
                {
                    EnterGame();
                }
                return;
            }
            if (_buttons.WasReleaseCompleted(buttons, ButtonZone.P1))
            {
                EnterSortAndFind();
                return;
            }

            if (a3Held || a6Held)
            {
                if (_listSlideInput.Update(
                    a3Held,
                    a6Held,
                    deltaTime,
                    AUTO_SLIDE_TRIGGER_TIME_SEC,
                    AUTO_SLIDE_INTERVAL_SEC,
                    out var direction))
                {
                    _coverListManager.SlideList(direction);
                }
                return;
            }
            else
            {
                _listSlideInput.Reset();
            }

            if (a4Held && _coverListManager.SelectedSong is not null)
            {
                if (!_isPlayedExplosion)
                {
                    if (_practiceHold.IsGreaterThan(1f))
                    {
                        MajInstances.AudioManager.PlaySFX("bgm_explosion.mp3");
                        _isPlayedExplosion = true;
                    }
                }
                if (_practiceHold.IsGreaterThan(1.6f))
                {
                    EnterPractice();
                    return;
                }
                _practiceHold.Advance(true, deltaTime);
                return;
            }
            else if (a5Held)
            {
                if (_isOnlineEnabled && _logoutHold.IsAtLeast(LOGOUT_TRIGGER_TIME_SEC))
                {
                    EnterLogin();
                }
                return;
            }
            else
            {
                _practiceHold.Cancel();
            }

            if (p1Held)
            {
                if (_refreshHold.IsAtLeast(3f))
                {
                    RefreshList();
                }
                return;
            }
            if (_buttons.WasClickCompleted(buttons, ButtonZone.A2))
            {
                EnterSortAndFind();
                return;
            }
            else if (_buttons.WasClickCompleted(buttons, ButtonZone.A7))
            {
                MajInstances.SceneSwitcher.SwitchScene("Setting", false);
                _isExited = true;
                return;
            }

            if (a8Pressed)
            {
                _collectionListManager.SlideDifficulty(-1);
                var list = new string[] { "easy.wav", "basic.wav", "advanced.wav", "expert.wav", "master.wav", "remaster.wav", "original.wav" };
                MajInstances.AudioManager.PlaySFX(list[(int)_listConfig.SelectedDiff]);
            }
            else if (a1Pressed)
            {
                _collectionListManager.SlideDifficulty(1);
                var list = new string[] { "easy.wav", "basic.wav", "advanced.wav", "expert.wav", "master.wav", "remaster.wav", "original.wav" };
                MajInstances.AudioManager.PlaySFX(list[(int)_listConfig.SelectedDiff]);
            }
        }
        private void EnterGame()
        {
            _cts.Cancel();
            MajInstances.AudioManager.StopSFX("bgm_select.mp3");
            var list = new string[] { "track_start.wav", "track_start_2.wav", "track_start_3.wav" };
            MajInstances.AudioManager.PlaySFX(list[UnityEngine.Random.Range(0, list.Length)]);
            var levels = new ChartLevel[]
            {
                _listConfig.SelectedDiff
            };
            var charts = new ISongDetail[]
            {
                _coverListManager.SelectedSong
            };
            // A stale feed is served again first; posted before that, the impression would find no record to mark
            var recommendRefresh = SongStorage.RefreshStaleRecommendAsync();
            RecommendImpressions.Commit(_collectionListManager.SelectedCollection, _coverListManager.SelectedSong, recommendRefresh);
            var info = new GameInfo(GameMode.Normal, charts, levels);
            Majdata<GameInfo>.Instance = info;
            _isExited = true;
            MajInstances.SceneSwitcher.SwitchScene("Game", false);
        }
        private void EnterPractice()
        {
            _cts.Cancel();
            var levels = new ChartLevel[]
            {
                _listConfig.SelectedDiff
            };
            var charts = new ISongDetail[]
            {
                _coverListManager.SelectedSong
            };
            // A stale feed is served again first; posted before that, the impression would find no record to mark
            var recommendRefresh = SongStorage.RefreshStaleRecommendAsync();
            RecommendImpressions.Commit(_collectionListManager.SelectedCollection, _coverListManager.SelectedSong, recommendRefresh);
            var oldinfo = Majdata<GameInfo>.Instance;
            var info = new GameInfo(GameMode.Practice, charts, levels, 114514);
            if (oldinfo is not null && ReferenceEquals(oldinfo.Current, info.Current))
            {
                info.TimeRange = oldinfo.TimeRange;
            }

            Majdata<GameInfo>.Instance = info;
            _isExited = true;
            MajInstances.SceneSwitcher.SwitchScene("Practice", false);
        }
        private void EnterSortAndFind()
        {
            _cts.Cancel();
            MajInstances.SceneSwitcher.SwitchScene("SortFind");
            _isExited = true;
        }
        private void RefreshList()
        {
            _cts.Cancel();
            MajInstances.AudioManager.StopSFX("bgm_select.mp3");
            _isExited = true;
            RefreshListBackgroundAsync();
        }
        /// <summary>Refreshes local collections, online collections, and online favorites before returning to the list scene.</summary>
        private static async void RefreshListBackgroundAsync()
        {
            var sceneSwitcher = MajInstances.SceneSwitcher;
            await sceneSwitcher.FadeInAsync();
            sceneSwitcher.SwitchScene("Empty", false);
            await UniTask.Delay(400);
            sceneSwitcher.SetLoadingText("MAJTEXT_WAITING_FOR_BACKGROUND_TASKS_SUSPEND".i18n());
            await UniTask.Delay(100);
            var bTasks = WaitForBackgroundTaskSuspendAsync();
            while (!bTasks.IsCompleted)
            {
                await UniTask.Yield();
            }
            var progress = new Progress<string>();
            progress.ProgressChanged += (o, e) =>
            {
                MajInstances.SceneSwitcher.SetLoadingText(e);
            };
            var localRefreshTask = SongStorage.RefreshLocal(progress);
            while (!localRefreshTask.IsCompleted)
            {
                await UniTask.Yield();
            }
            var onlineRefreshTask = SongStorage.RefreshOnline(progress);
            while (!onlineRefreshTask.IsCompleted)
            {
                await UniTask.Yield();
            }
            var isListRefreshSuccessful = localRefreshTask.IsCompletedSuccessfully && onlineRefreshTask.IsCompletedSuccessfully;
            if (!isListRefreshSuccessful)
            {
                sceneSwitcher.SetLoadingText("MAJTEXT_ERR_SCAN_CHARTS_FAILED".i18n(), Color.red);
            }
            else
            {
                sceneSwitcher.SetLoadingText(string.Empty);
            }

            // Before the favorites, which may leave an error on the loading screen
            var recommendTask = SongStorage.RefreshRecommendAsync(progress);
            while (!recommendTask.IsCompleted)
            {
                await UniTask.Yield();
            }

            var onlineFavoritesTask = SongStorage.RefreshUserOnlineFavAsync(progress);
            while (!onlineFavoritesTask.IsCompleted)
            {
                await UniTask.Yield();
            }
            if (!onlineFavoritesTask.IsCompletedSuccessfully || !onlineFavoritesTask.Result)
            {
                sceneSwitcher.SetLoadingText("MAJTEXT_ERR_SCAN_ONLINE_FAV_COLLECTION_FAILED".i18n(), Color.red);
            }
            else if (isListRefreshSuccessful)
            {
                sceneSwitcher.SetLoadingText(string.Empty);
            }

            await UniTask.Delay(3000);
            sceneSwitcher.SwitchScene("List", false);
        }
        private void EnterDan()
        {
            _cts.Cancel();
            var danInfo = _collectionListManager.SelectedCollection.DanInfo;
            var collection = _collectionListManager.SelectedCollection;
            if (danInfo is null)
            {
                return;
            }
            else if (danInfo.SongLevels.Length != collection.Count)
            {
                return;
            }
            MajInstances.AudioManager.StopSFX("bgm_select.mp3");
            MajInstances.AudioManager.PlaySFX("challenge_mode.wav");
            var levels = new ChartLevel[danInfo.SongLevels.Length];
            for (int i = 0; i < levels.Length; i++)
            {
                levels[i] = (ChartLevel)danInfo.SongLevels[i];
            }
            var info = new GameInfo(GameMode.Dan, collection.ToArray(), levels)
            {
                MaxHP = danInfo.StartHP,
                CurrentHP = danInfo.StartHP,
                HPRecover = danInfo.RestoreHP,
                DanInfo = danInfo
            };
            Majdata<GameInfo>.Instance = info;
            _ = SongStorage.RefreshStaleRecommendAsync();
            _collectionListManager.SelectedCollection.Index = 0;
            _isExited = true;
            MajInstances.SceneSwitcher.SwitchScene("Game", false);
        }
        private void EnterLogin()
        {
            _cts.Cancel();
            _isExited = true;
            MajInstances.AudioManager.StopSFX("bgm_select.mp3");
            ScoreManager.UnloadOnlineScores();
            EnterLoginBackgroundAsync();
        }
        private async void EnterLoginBackgroundAsync()
        {
            var sceneSwitcher = MajInstances.SceneSwitcher;
            await sceneSwitcher.FadeInAsync();
            sceneSwitcher.SwitchScene("Empty", false);
            await UniTask.Delay(400);
            sceneSwitcher.SetLoadingText("MAJTEXT_WAITING_FOR_BACKGROUND_TASKS_SUSPEND".i18n());
            await UniTask.Delay(100);
            var bTasks = WaitForBackgroundTaskSuspendAsync();
            while (!bTasks.IsCompleted)
            {
                await UniTask.Yield();
            }
            await UniTask.Delay(100);
            sceneSwitcher.SetLoadingText("MAJTEXT_LOGGING_OUT".i18n() + "...");
            var task = Online.Account.LogoutAllAsync();
            while (!task.IsCompleted)
            {
                await UniTask.Yield();
            }
            // Leaving the account brings back the local settings the account copy replaced.
            await UserSettingSync.DetachAsync();
            sceneSwitcher.SetLoadingText(string.Empty);
            await UniTask.Delay(1000);
            sceneSwitcher.SwitchScene("Login");
        }
        public static Task WaitForBackgroundTaskSuspendAsync()
        {
            if (AllBackgroundTasks.Count == 0)
            {
                return Task.CompletedTask;
            }
            var isAnyRunning = false;
            using var tasks = new PooledList<Task>();
            foreach (var task in AllBackgroundTasks)
            {
                if (!task.IsCompleted)
                {
                    isAnyRunning |= true;
                    tasks.Add(task);
                }
            }
            if (!isAnyRunning)
            {
                return Task.CompletedTask;
            }
            return Task.WhenAll(tasks);
        }

        private class QuickSlideJudge
        {
            public bool IsLeftMatch { get; private set; }
            public bool IsRightMatch { get; private set; }

            private readonly Path[] _leftPathList = new Path[]
            {
                // Left
                new Path(SensorArea.C, SensorArea.B7, new SensorArea[] { SensorArea.E7 }),
                new Path(SensorArea.C, SensorArea.B6, new SensorArea[] { SensorArea.E7 }),

                new Path(SensorArea.B2, SensorArea.C, new SensorArea[] { SensorArea.B7 }),
                new Path(SensorArea.B2, SensorArea.C, new SensorArea[] { SensorArea.B6 }),

                new Path(SensorArea.B3, SensorArea.C, new SensorArea[] { SensorArea.B7 }),
                new Path(SensorArea.B3, SensorArea.C, new SensorArea[] { SensorArea.B6 }),

                new Path(SensorArea.B2, SensorArea.C, new SensorArea[] { SensorArea.B7 }),
                new Path(SensorArea.B3, SensorArea.C, new SensorArea[] { SensorArea.B6 }),

                new Path(SensorArea.E3, SensorArea.B2, new SensorArea[] { SensorArea.C }),
                new Path(SensorArea.E3, SensorArea.B3, new SensorArea[] { SensorArea.C }),


                new Path(SensorArea.D3, SensorArea.E3, new SensorArea[] { SensorArea.B2, SensorArea.C }),
                new Path(SensorArea.D3, SensorArea.E3, new SensorArea[] { SensorArea.B3, SensorArea.C }),
            };
            private readonly Path[] _rightPathList = new Path[]
            {
                // Right
                new Path(SensorArea.C, SensorArea.B2, new SensorArea[] { SensorArea.E3 }),
                new Path(SensorArea.C, SensorArea.B3, new SensorArea[] { SensorArea.E3 }),

                new Path(SensorArea.B7, SensorArea.C, new SensorArea[] { SensorArea.B2 }),
                new Path(SensorArea.B7, SensorArea.C, new SensorArea[] { SensorArea.B3 }),

                new Path(SensorArea.B6, SensorArea.C, new SensorArea[] { SensorArea.B3 }),
                new Path(SensorArea.B6, SensorArea.C, new SensorArea[] { SensorArea.B2 }),

                new Path(SensorArea.D7, SensorArea.E7, new SensorArea[] { SensorArea.B7, SensorArea.C }),
                new Path(SensorArea.D7, SensorArea.E7, new SensorArea[] { SensorArea.B6, SensorArea.C }),
            };

            public void OnUpdate(in UiActionSnapshot rawSensors, UiActionBinding rawBinding)
            {
                IsLeftMatch = false;
                IsRightMatch = false;

                for (var i = 0; i < _leftPathList.Length; i++)
                {
                    ref var path = ref _leftPathList[i];
                    if (IsLeftMatch || IsRightMatch)
                    {
                        path.Reset();
                    }
                    else
                    {
                        path.OnUpdate(rawSensors, rawBinding);
                        IsLeftMatch |= path.IsMatch;
                    }
                }
                for (var i = 0; i < _rightPathList.Length; i++)
                {
                    ref var path = ref _rightPathList[i];
                    if (IsLeftMatch || IsRightMatch)
                    {
                        path.Reset();
                    }
                    else
                    {
                        path.OnUpdate(rawSensors, rawBinding);
                        IsRightMatch |= path.IsMatch;
                    }
                }
            }
            public void GenerateIgnoreAreaList(Span<bool> areaList)
            {
                for (var i = 0; i < 33; i++)
                {
                    var area = (SensorArea)i;
                    for (var x = 0; x < _leftPathList.Length; x++)
                    {
                        var path = _leftPathList[x];
                        areaList[i] |= path.IsShouldBeIgnored(area);
                    }
                    for (var x = 0; x < _rightPathList.Length; x++)
                    {
                        var path = _rightPathList[x];
                        areaList[i] |= path.IsShouldBeIgnored(area);
                    }
                }
            }

            private struct Path
            {
                public bool IsMatch { get; private set; }

                private byte _state;
                private TimeSpan _detectStartAt;

                private readonly SensorArea _headArea;
                private readonly SensorArea _area2;
                private readonly SensorArea[] _tailAreaList;
                private readonly TimeSpan _timeout;
                public Path(SensorArea headArea, SensorArea area2, SensorArea[] tailAreaList)
                    : this(headArea, area2, tailAreaList, TimeSpan.FromMilliseconds(300))
                {

                }
                public Path(SensorArea headArea, SensorArea area2, SensorArea[] tailAreaList, TimeSpan timeout)
                {
                    _headArea = headArea;
                    _area2 = area2;
                    _tailAreaList = tailAreaList;
                    _timeout = timeout;
                }

                public void OnUpdate(in UiActionSnapshot rawSensors, UiActionBinding rawBinding)
                {
                    if (IsMatch)
                    {
                        Reset();
                    }
                    var currentTimestamp = MajTimeline.UnscaledTime;
                    if (_state == 0)
                    {
                        if (rawBinding.WasPressed(rawSensors, _headArea))
                        {
                            _state = 1;
                            _detectStartAt = currentTimestamp;
                        }
                        else
                        {
                            return;
                        }
                    }
                    else if (currentTimestamp - _detectStartAt > _timeout)
                    {
                        Reset();
                        return;
                    }
                    if ((_state & (1 << 1)) == 0)
                    {
                        if (rawBinding.WasPressed(rawSensors, _area2))
                        {
                            _state |= 1 << 1;
                        }
                        else
                        {
                            return;
                        }
                    }
                    var allFinished = 0b0000_0011;
                    for (var i = 0; i < _tailAreaList.Length; i++)
                    {
                        var area = _tailAreaList[i];
                        var mask = (byte)(1 << (i + 2));
                        allFinished |= mask;
                        if ((_state & mask) == 0)
                        {
                            if (rawBinding.WasPressed(rawSensors, area))
                            {
                                _state |= mask;
                            }
                            else
                            {
                                break;
                            }
                        }
                    }
                    if (_state == allFinished)
                    {
                        IsMatch = true;
                    }
                }
                public void Reset()
                {
                    IsMatch = false;
                    _state = 0;
                    _detectStartAt = TimeSpan.Zero;
                }
                public bool IsShouldBeIgnored(SensorArea area)
                {
                    if ((_state & (1 << 1)) == 0)
                    {
                        return false;
                    }
                    if (area == _area2 || area == _headArea)
                    {
                        return true;
                    }
                    else
                    {
                        for (var i = 0; i < _tailAreaList.Length; i++)
                        {
                            if (area == _tailAreaList[i] && ((_state & (1 << (i + 2))) != 0))
                            {
                                return true;
                            }
                        }
                        return false;
                    }
                }
            }
        }
    }
}
