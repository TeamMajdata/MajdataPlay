using Cysharp.Threading.Tasks;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using Color = MajdataPlay.GodotPlayer.LedColor;
#else
using LitMotion;
using SceneTiming = Cysharp.Threading.Tasks.UniTask;
#endif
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
#if !GODOT
using UnityEngine;
using UnityEngine.Serialization;
#endif
#nullable enable
namespace MajdataPlay.Scenes.List
{
#if GODOT
    /// <summary>Routes the original list actions and transitions through a converted Godot scene.</summary>
    internal sealed class ListManager : IUiInputRoot, IDisposable
    {
        /// <summary>Owner of the foreground animation and converted Unity controls.</summary>
        private readonly ListScene _scene;

        /// <summary>Attaches the original list controller to the active scene.</summary>
        /// <param name="scene">The host providing the serialized view references.</param>
        internal ListManager(ListScene scene)
        {
            _scene = scene;
            _coverListManager = scene.Carousel;
            _collectionListManager = scene.Collections;
            _userProfileDisplayer = scene.Profile;
            _favoriteAdder = scene.Favorite;
            Awake();
            UiInputRouter.Register(this, scene);
            Start();
        }

        /// <summary>Stops gesture dispatch and outstanding requests when the list is closed.</summary>
        public void Dispose()
        {
            UiInputRouter.Unregister(this);
            _quickSlideAnim.TryCancel();
            OnDestroy();
            _cts.Dispose();
        }
#else
    public class ListManager : MonoBehaviour, ISceneManager, IUiInputRoot
    {
#endif
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.List;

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

#if GODOT
        /// <summary>The source song carousel using the converted sprite slots.</summary>
        private readonly CoverListManager _coverListManager;

        /// <summary>The source collection controller of this scene.</summary>
        private readonly CollectionListManager _collectionListManager;

        /// <summary>Converted account view from the sub-display.</summary>
        private readonly UserInfoDisplayer _userProfileDisplayer;

        /// <summary>The favorite action bound to the centre cover.</summary>
        private readonly FavoriteAdder _favoriteAdder;
#else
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

#endif
        private const int QUICK_SLIDE_POSITION_INCREASE = 9;
        private const float QUICK_SLIDE_DURATION_SEC = 0.5f;

        private int _quickSlideRemaining = 0;
        private int _quickSlideDirection = 0;
#if GODOT
        /// <summary>Godot driver for the original linear quick-slide distance.</summary>
        private Tween? _quickSlideAnim;
#else
        private MotionHandle _quickSlideAnim;

#endif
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
#if !GODOT
            InputManager.TouchButtonRingEdge = 4.8f;
#endif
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
#if !GODOT
            _coverListManager = Majdata<CoverListManager>.Instance!;
            _collectionListManager = Majdata<CollectionListManager>.Instance!;
#endif
            InitializeCoverListAsync().Forget();
            var selectsfx = MajInstances.AudioManager.GetSFX("bgm_select.mp3");
            if (!selectsfx.IsPlaying)
            {
                MajInstances.AudioManager.PlaySFX("bgm_select.mp3", true);
#if !GODOT
                var list = new string[] { "select_song.wav", "select_song_2.wav", "select_song_3.wav", "select_song_4.wav" };
                MajInstances.AudioManager.PlaySFX(list[UnityEngine.Random.Range(0, list.Length)]);
#endif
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

        /// <summary>Loads the sorted collections under the loading canvas and reveals the settled selection.</summary>
        /// <returns>A player-loop initialization operation.</returns>
        private async UniTaskVoid InitializeCoverListAsync()
        {
            try
            {
                await SceneTiming.Yield();
                _collectionListManager.Init();
                //_coverListDisplayer.SwitchToDirList();
                //_coverListDisplayer.SwitchToSongList();
                await SceneTiming.Yield();
            }
            finally
            {
                MajInstances.SceneSwitcher.FadeOut();
                _buttonGestures.SuppressSelectionUntilRelease();
                _isInited = true;
#if !GODOT || GODOT_PC
                CabinetLed.SetButtonLight(Color.green, 3);
                CabinetLed.SetButtonLight(Color.red, 4);
                CabinetLed.SetButtonLight(Color.blue, 2);
                CabinetLed.SetButtonLight(Color.blue, 5);
                CabinetLed.SetButtonLight(Color.yellow, 6);
                CabinetLed.SetButtonLight(Color.yellow, 1);
#endif
            }
        }
#if !GODOT
        private void OnEnable()
        {
            UiInputRouter.Register(this);
        }

        private void OnDisable()
        {
            UiInputRouter.Unregister(this);
        }

#endif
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

#if !GODOT
            InputManager.TouchButtonRingEdge = 5.4f;
#endif
            if (ReferenceEquals(Majdata<ListManager>.Instance, this))
            {
                Majdata<ListManager>.Free();
            }
            MajEnv.Online.CancelForegroundRequests();
            MajEnv.SharedHttpClient.CancelPendingRequests();
        }
#if GODOT
        /// <summary>Advances the original gesture motion and online timers on the Godot frame.</summary>
        internal void Update()
#else
        private void Update()
#endif
        {
            if (_isExited || !_isInited)
            {
                return;
            }
            var deltaTime = MajTimeline.UnscaledDeltaTime;
            ListOnlineTiming.RefreshRecommendations(ref _recommendRefreshTimer, deltaTime);
            ApplyQuickSlideMotion();
            if (_quickSlideRemaining == 0 && ListOnlineTiming.ShouldLogout(ref _inactiveTimeSec, deltaTime, _isOnlineEnabled))
            {
                EnterLogin();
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
#if GODOT
            _quickSlideAnim = _scene.CreateTween();
            _quickSlideAnim.TweenMethod(Callable.From<float>(value => _quickSlideProgress = value),
                0f, _quickSlideMotionTarget, QUICK_SLIDE_DURATION_SEC);
#else
            _quickSlideAnim = LMotion.Create(0f, _quickSlideMotionTarget, QUICK_SLIDE_DURATION_SEC)
                                     .WithEase(Ease.Linear)
                                     .Bind(x => _quickSlideProgress = x);
#endif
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
#if !GODOT
            if (context.TryConsume(_actions.TouchMascot, UiTrigger.Pressed))
            {
                MajInstances.AudioManager.PlaySFX(s_touchVoices[UnityEngine.Random.Range(0, s_touchVoices.Length)]);
                XxlbAnimation.instance.PlayTouchAnimation();
            }
#endif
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
#if !GODOT
                    MajInstances.AudioManager.PlaySFX(s_difficultyVoices[(int)_listConfig.SelectedDiff]);
#endif
                    break;
            }
        }

        private void EnterGame()
        {
            _cts.Cancel();
            MajInstances.AudioManager.StopSFX("bgm_select.mp3");
#if !GODOT
            var list = new string[] { "track_start.wav", "track_start_2.wav", "track_start_3.wav" };
            MajInstances.AudioManager.PlaySFX(list[UnityEngine.Random.Range(0, list.Length)]);
#endif
            var levels = new ChartLevel[]
            {
                _listConfig.SelectedDiff
            };
            var charts = new ISongDetail[]
            {
                _coverListManager.SelectedSong!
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
                _coverListManager.SelectedSong!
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
#if GODOT
            MajInstances.SceneSwitcher.LibraryTransition = RefreshListBackgroundAsync();
#else
            RefreshListBackgroundAsync();
#endif
        }
#if GODOT
        /// <summary>Runs the source scan while the persistent host displays the loading canvas.</summary>
        /// <returns>Completion of local, online, recommendation and favorite refresh work.</returns>
        private static async Task RefreshListBackgroundAsync()
#else
        private static async void RefreshListBackgroundAsync()
#endif
        {
            var sceneSwitcher = MajInstances.SceneSwitcher;
#if GODOT
            await sceneSwitcher.SwitchSceneAsync("Empty", false);
#else
            await sceneSwitcher.FadeInAsync();
            sceneSwitcher.SwitchScene("Empty", false);
#endif
            await SceneTiming.Delay(400);
            sceneSwitcher.SetLoadingText("MAJTEXT_WAITING_FOR_BACKGROUND_TASKS_SUSPEND".i18n());
            await SceneTiming.Delay(100);
            var bTasks = WaitForBackgroundTaskSuspendAsync();
            while (!bTasks.IsCompleted)
            {
                await SceneTiming.Yield();
            }
            ObserveBackgroundFailure(bTasks);
            var progress = new Progress<string>();
            progress.ProgressChanged += (o, e) =>
            {
                MajInstances.SceneSwitcher.SetLoadingText(e);
            };
            var localRefreshTask = SongStorage.RefreshLocal(progress);
            while (!localRefreshTask.IsCompleted)
            {
                await SceneTiming.Yield();
            }
            var onlineRefreshTask = SongStorage.RefreshOnline(progress);
            while (!onlineRefreshTask.IsCompleted)
            {
                await SceneTiming.Yield();
            }
            var isListRefreshSuccessful = localRefreshTask.IsCompletedSuccessfully && onlineRefreshTask.IsCompletedSuccessfully;
            if (!isListRefreshSuccessful)
            {
#if GODOT
                sceneSwitcher.SetLoadingText("MAJTEXT_ERR_SCAN_CHARTS_FAILED".i18n(), Godot.Colors.Red);
#else
                sceneSwitcher.SetLoadingText("MAJTEXT_ERR_SCAN_CHARTS_FAILED".i18n(), Color.red);
#endif
            }
            else
            {
                sceneSwitcher.SetLoadingText(string.Empty);
            }

            // Before the favorites, which may leave an error on the loading screen
            var recommendTask = SongStorage.RefreshRecommendAsync(progress);
            while (!recommendTask.IsCompleted)
            {
                await SceneTiming.Yield();
            }

            var onlineFavoritesTask = SongStorage.RefreshUserOnlineFavAsync(progress);
            while (!onlineFavoritesTask.IsCompleted)
            {
                await SceneTiming.Yield();
            }
            if (!onlineFavoritesTask.IsCompletedSuccessfully || !onlineFavoritesTask.Result)
            {
#if GODOT
                sceneSwitcher.SetLoadingText("MAJTEXT_ERR_SCAN_ONLINE_FAV_COLLECTION_FAILED".i18n(), Godot.Colors.Red);
#else
                sceneSwitcher.SetLoadingText("MAJTEXT_ERR_SCAN_ONLINE_FAV_COLLECTION_FAILED".i18n(), Color.red);
#endif
            }
            else if (isListRefreshSuccessful)
            {
                sceneSwitcher.SetLoadingText(string.Empty);
            }

            await SceneTiming.Delay(3000);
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
#if !GODOT
            MajInstances.AudioManager.PlaySFX("challenge_mode.wav");
#endif
            var info = GameInfo.CreateCourse(collection.ToArray(), danInfo);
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
#if GODOT
            MajInstances.SceneSwitcher.LibraryTransition = EnterLoginBackgroundAsync();
#else
            EnterLoginBackgroundAsync().Forget();
#endif
        }

        /// <summary>Drains player settings before scene teardown cancels foreground HTTP requests and logout retires the session.</summary>
        /// <returns>A task completing when the login scene is requested.</returns>
#if GODOT
        private static async Task EnterLoginBackgroundAsync()
#else
        private static async UniTaskVoid EnterLoginBackgroundAsync()
#endif
        {
            var token = MajEnv.GlobalCT;
            var sceneSwitcher = MajInstances.SceneSwitcher;
            await sceneSwitcher.FadeInAsync();
            await UserSettingSync.DetachAsync(token);
#if GODOT
            await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
            await UniTask.SwitchToMainThread(token);
#endif
#if GODOT
            await sceneSwitcher.SwitchSceneAsync("Empty", false);
#else
            sceneSwitcher.SwitchScene("Empty", false);
#endif
            await SceneTiming.Delay(400, cancellationToken: token);
            sceneSwitcher.SetLoadingText("MAJTEXT_WAITING_FOR_BACKGROUND_TASKS_SUSPEND".i18n());
            await SceneTiming.Delay(100, cancellationToken: token);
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
            await SceneTiming.Delay(100, cancellationToken: token);
            sceneSwitcher.SetLoadingText("MAJTEXT_LOGGING_OUT".i18n() + "...");
            await MajEnv.Online.LogoutAllAsync(token);
#if GODOT
            await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
            await UniTask.SwitchToMainThread(token);
#endif
            sceneSwitcher.SetLoadingText(string.Empty);
            await SceneTiming.Delay(1000, cancellationToken: token);
            sceneSwitcher.SwitchScene("Login");
        }
        /// <summary>Reports a failed selection request after a transition has waited for its completion.</summary>
        /// <param name="pending">The aggregate task for the retired selection.</param>
        internal static void ObserveBackgroundFailure(Task pending)
        {
            if (pending.Exception is { } error)
            {
                MajDebug.LogWarning("Network", $"[List] Background request failed ({error.GetBaseException().GetType().Name}).");
            }
        }

        /// <summary>Collects pending selection requests before the next scene starts.</summary>
        /// <returns>The task covering the current selection, or a completed task if idle.</returns>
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
