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
    public class ListManager : MonoBehaviour, ISceneManager, IUiInputRoot
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.List;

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

        /// <summary>Difficulty announcements in chart level order.</summary>
        private static readonly string[] s_difficultyVoices =
        {
            "easy.wav", "basic.wav", "advanced.wav", "expert.wav", "master.wav", "remaster.wav", "original.wav"
        };

        /// <summary>Voice variants for the lower mascot touch area.</summary>
        private static readonly string[] s_touchVoices =
        {
            "no_touch.wav", "no_touch_2.wav", "no_touch_3.wav", "no_touch_4.wav",
            "no_touch_5.wav", "no_touch_6.wav", "no_touch_7.wav"
        };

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
        /// <summary>Ordered quick-slide candidates for this scene lifetime.</summary>
        private readonly QuickSlideRecognizer _quickSlide = new();

        /// <summary>Resolves holds, directional repeats and release priority.</summary>
        private ListButtonGestures _buttonGestures;

        /// <summary>Tracks how long the center sensor has been held for random selection.</summary>
        private UiHoldState _centerHold;

        /// <summary>All physical bindings owned by the selection screen.</summary>
        private readonly ListInputActions _actions = new();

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
            var apiEndpoint = MajEnv.ApiEndpoints.FirstOrDefault(MajEnv.Online.IsLoggedIn)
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
                _buttonGestures.SuppressSelectionUntilRelease();
                _isInited = true;
                CabinetLed.SetButtonLight(Color.green, 3);
                CabinetLed.SetButtonLight(Color.red, 4);
                CabinetLed.SetButtonLight(Color.blue, 2);
                CabinetLed.SetButtonLight(Color.blue, 5);
                CabinetLed.SetButtonLight(Color.yellow, 6);
                CabinetLed.SetButtonLight(Color.yellow, 1);
            }
        }
        private void OnEnable()
        {
            UiInputRouter.Register(this);
        }

        private void OnDisable()
        {
            UiInputRouter.Unregister(this);
        }

        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            _actions.CancelAll();
            _quickSlide.Reset();
            CancelHolds();
            _quickSlideAnim.TryCancel();
            _quickSlideMotionActive = false;
            _quickSlideRemaining = 0;
            _quickSlideDirection = 0;
            _quickSlideProgress = 0f;
        }

        /// <summary>Disarms independent interactions as soon as a swipe takes ownership.</summary>
        private void CancelHolds()
        {
            _buttonGestures = default;
            _centerHold.Cancel();
            if (_favoriteAdder != null)
            {
                _favoriteAdder.CancelHold();
            }
        }

        private void OnDestroy()
        {
            _isExited = true;
            _cts.Cancel();

            InputManager.TouchButtonRingEdge = 5.4f;
            if (ReferenceEquals(Majdata<ListManager>.Instance, this))
            {
                Majdata<ListManager>.Free();
            }
            MajEnv.Online.CancelForegroundRequests();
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
        /// <param name="context">The active input dispatch.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            var frame = context.Frame;
            if (!frame.IsValid)
            {
                return;
            }
            if (frame.HasActivity)
            {
                _inactiveTimeSec = 0f;
            }
            if (_isExited || !_isInited)
            {
                return;
            }
            var rawSensors = context.Read(_actions.Swipe);
            var direction = _quickSlide.Update(rawSensors.PressedMask, MajTimeline.UnscaledTime);
            if (direction != 0)
            {
                CancelHolds();
                _actions.CancelAll(frame);
                var pending = _quickSlideRemaining * _quickSlideDirection + direction * QUICK_SLIDE_POSITION_INCREASE;
                _quickSlideDirection = Math.Sign(pending);
                _quickSlideRemaining = Math.Abs(pending);
                if (pending == 0)
                {
                    _quickSlideAnim.TryCancel();
                    _quickSlideMotionActive = false;
                }
                else
                {
                    StartQuickSlideMotion();
                }
                return;
            }
            if (_quickSlideRemaining != 0)
            {
                if (frame.PressedSources != 0)
                {
                    _actions.CancelAll(frame);
                }
                return;
            }

            HandleTouches(ref context);
            var command = _buttonGestures.Update(ref context, _actions, MajTimeline.DeltaTime,
                _coverListManager.SelectedSong is not null, _isOnlineEnabled);
            ApplyButtonCommand(command);
        }

        /// <summary>Routes ordinary touch actions after excluding contacts captured by a swipe.</summary>
        /// <param name="context">The active input dispatch.</param>
        private void HandleTouches(ref UiInputContext context)
        {
            if (_quickSlide.IsReserved(SensorArea.B2))
            {
                context.Block(_actions.Favorite);
                _favoriteAdder.CancelHold();
            }
            if (_quickSlide.IsReserved(SensorArea.C))
            {
                context.Block(_actions.Random);
                _centerHold.Cancel();
            }

            if (context.TryConsume(_actions.PreviousCollection, UiTrigger.Pressed))
            {
                _collectionListManager.PreviousCollection();
                return;
            }
            if (context.TryConsume(_actions.NextCollection, UiTrigger.Pressed))
            {
                _collectionListManager.NextCollection();
                return;
            }
            if (context.TryConsume(_actions.TouchMascot, UiTrigger.Pressed))
            {
                MajInstances.AudioManager.PlaySFX(s_touchVoices[UnityEngine.Random.Range(0, s_touchVoices.Length)]);
                XxlbAnimation.instance.PlayTouchAnimation();
            }
            if (context.TryConsume(_actions.Favorite, UiTrigger.Pressed))
            {
                _favoriteAdder.SetState(true);
            }
            else if (!context.Read(_actions.Favorite).IsPressed)
            {
                _favoriteAdder.SetState(false);
            }

            if (context.TryConsume(_actions.Random, UiTrigger.Pressed))
            {
                _centerHold.Begin();
            }
            else if (!context.Read(_actions.Random).IsPressed)
            {
                _centerHold.Cancel();
            }
            else if (_centerHold.IsAtLeast(1f))
            {
                _centerHold.Cancel();
                _coverListManager.RandomSelect();
            }
            else if (_centerHold.IsHeld)
            {
                _centerHold.Advance(true, MajTimeline.DeltaTime);
            }
        }

        /// <summary>Applies the winning command after all button gestures have been evaluated.</summary>
        /// <param name="command">The command selected for this frame.</param>
        private void ApplyButtonCommand(ListButtonCommand command)
        {
            switch (command)
            {
                case ListButtonCommand.Start:
                    if (_collectionListManager.SelectedCollection.Type == ChartStorageType.Dan)
                    {
                        EnterDan();
                    }
                    else if (_coverListManager.SelectedSong is not null)
                    {
                        EnterGame();
                    }
                    break;
                case ListButtonCommand.PracticeCue:
                    MajInstances.AudioManager.PlaySFX("bgm_explosion.mp3");
                    break;
                case ListButtonCommand.Practice:
                    EnterPractice();
                    break;
                case ListButtonCommand.Search:
                    EnterSortAndFind();
                    break;
                case ListButtonCommand.Refresh:
                    RefreshList();
                    break;
                case ListButtonCommand.Logout:
                    EnterLogin();
                    break;
                case ListButtonCommand.Settings:
                    _isExited = true;
                    MajInstances.SceneSwitcher.SwitchScene("Setting", false);
                    break;
                case ListButtonCommand.NextSong:
                case ListButtonCommand.PreviousSong:
                    _coverListManager.SlideList(command == ListButtonCommand.NextSong ? 1 : -1);
                    break;
                case ListButtonCommand.NextDifficulty:
                case ListButtonCommand.PreviousDifficulty:
                    _collectionListManager.SlideDifficulty(command == ListButtonCommand.NextDifficulty ? 1 : -1);
                    MajInstances.AudioManager.PlaySFX(s_difficultyVoices[(int)_listConfig.SelectedDiff]);
                    break;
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
            EnterLoginBackgroundAsync().Forget();
        }

        /// <summary>Drains player settings before scene teardown cancels foreground HTTP requests and logout retires the session.</summary>
        /// <returns>A task completing when the login scene is requested.</returns>
        private static async UniTaskVoid EnterLoginBackgroundAsync()
        {
            var token = MajEnv.GlobalCT;
            var sceneSwitcher = MajInstances.SceneSwitcher;
            await sceneSwitcher.FadeInAsync();
            await UserSettingSync.DetachAsync(token);
            await UniTask.SwitchToMainThread(token);
            sceneSwitcher.SwitchScene("Empty", false);
            await UniTask.Delay(400, cancellationToken: token);
            sceneSwitcher.SetLoadingText("MAJTEXT_WAITING_FOR_BACKGROUND_TASKS_SUSPEND".i18n());
            await UniTask.Delay(100, cancellationToken: token);
            try
            {
                await WaitForBackgroundTaskSuspendAsync();
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // The old scene cancels its outstanding reads as it is destroyed.
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                MajDebug.LogWarning("Network", $"[List] Background work ended before logout. Error={error.GetType().Name}");
            }
            await UniTask.Delay(100, cancellationToken: token);
            sceneSwitcher.SetLoadingText("MAJTEXT_LOGGING_OUT".i18n() + "...");
            await MajEnv.Online.LogoutAllAsync(token);
            await UniTask.SwitchToMainThread(token);
            sceneSwitcher.SetLoadingText(string.Empty);
            await UniTask.Delay(1000, cancellationToken: token);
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
    }
}
