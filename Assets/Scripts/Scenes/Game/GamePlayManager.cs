#if GODOT
using Cysharp.Text;
using MajdataPlay.Diagnostics;
using MajdataPlay.GodotPlayer;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Settings.Runtime;
using MajdataPlay.Timer;
using System;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Settings;
#else
using Cysharp.Text;
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.Editor;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Numerics;
using MajdataPlay.Recording;
using MajdataPlay.Recording.Android;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.List;
using MajdataPlay.Settings;
using MajdataPlay.Settings.Runtime;
using MajdataPlay.Timer;
using MajdataPlay.Utils;
using MajdataPlay.Utils.OffsetAnalysis;
using MajOffset;
using MajSimai;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Serialization;
using UnityEngine.UI;

#endif
namespace MajdataPlay.Scenes.Game
{
#nullable enable
#if GODOT
    /// <summary>Shares the source input ownership, manual start and failure actions with the Godot scene.</summary>
    internal sealed class GamePlayManager : IUiInputRoot
    {
        /// <summary>Host that carries out the requested scene and audio operations.</summary>
        private GameScene _host = null!;

        /// <summary>Game time of the previous audio sample, including negative lead-in.</summary>
        private float _thisFrameSec;

        /// <summary>Source track position at playback start, in chart seconds.</summary>
        private float _audioTrackStartAt;

        /// <summary>Original answer channel controller for the current chart.</summary>
        private NoteAudioManager _noteAudioManager = null!;

        /// <summary>Converted Unity synchronization readout.</summary>
        private SceneText _errText = null!;

        /// <summary>Gets the active rate after course and practice modifiers.</summary>
        private float PlaybackSpeed => _host.Mods.PlaybackSpeed;

        /// <summary>Gets the original clock used by the host mixer and the native stream.</summary>
        internal AudioLockedGameClock Clock => _gameClock;

        /// <summary>The active chart and its course or practice restrictions.</summary>
        private GameInfo _gameInfo = null!;

        /// <summary>Original controller reserving note contacts before UI gestures.</summary>
        private NoteManager _noteManager = null!;

        /// <summary>Counter used by the selected enforce-failure condition.</summary>
        private ObjectCounter _objectCounter = null!;

        /// <summary>Player settings bound at the start of this song.</summary>
        private UserSetting _userSettings = null!;

        /// <summary>Gets or sets the active input phase.</summary>
        public GamePlayStatus State { get; internal set; } = GamePlayStatus.Start;

        /// <summary>Gets whether practice disables enforced failures.</summary>
        private bool IsPracticeMode => _gameInfo.IsPracticeMode;

        /// <summary>Gets or sets whether the scene is waiting for a newly pressed A4.</summary>
        internal bool WaitingForManualStart
        {
            get => _waitingForManualStart;
            set => _waitingForManualStart = value;
        }

        /// <summary>Binds the source controller to its Godot playback services.</summary>
        /// <param name="host">The converted gameplay scene.</param>
        /// <param name="gameInfo">The current song queue and selected level.</param>
        /// <param name="playback">The shared note and judgment controllers.</param>
        /// <param name="history">The best score from before the current round.</param>
        internal void Initialize(GameScene host, GameInfo gameInfo, NotePlayback playback, Accurate history)
        {
            _host = host;
            _errText = new SceneText(host.StatusLabel);
            _gameInfo = gameInfo;
            _noteManager = playback.Input;
            _objectCounter = playback.Counter;
            _historyAccurate = history;
            _userSettings = MajEnv.UserSettings;
            _enforceGameFailureCondition = _userSettings.Game.EnforceGameFailure;
            _fnController = new FnController();
            _fnController.Init();
            State = GamePlayStatus.Loading;
        }

        /// <summary>Gets the selected song used by the original result recorder.</summary>
        private ISongDetail _songDetail => _gameInfo.Current!;

        /// <summary>Gets the active list configuration used for score lookups.</summary>
        private ListConfig _listConfig => MajEnv.RuntimeConfig.List;

        /// <summary>Gets the exported A4 skip control.</summary>
        private Godot.Control _skipBtn => _host.SkipControl;
#else
    public class GamePlayManager : MajBehaviour, INoteController, IUiInputRoot
    {
#endif
        /// <summary>Gets the logical scene that owns these gameplay controls.</summary>
        MajScenes IUiInputRoot.InputScene => MajScenes.Game;

#if !GODOT
        public float NoteSpeed { get; private set; } = 7f;
        public float TouchSpeed { get; private set; } = 7f;
#endif
        public bool IsClassicMode
        {
            get
            {
                return (_userSettings?.Judge.Mode ?? JudgeModeOption.Modern) == JudgeModeOption.Classic;
            }
        }
#if !GODOT
        // Timeline
        /// <summary>
        /// The timing of the current Update<para>Unit: Second</para>
        /// </summary>
        public float ThisFrameSec => _thisFrameSec;

        /// <summary>Maps an input timestamp of the current frame onto the chart time the press happened at.</summary>
        /// <param name="inputTicks">The <see cref="InputClock"/> timestamp of the press.</param>
        /// <param name="seconds">Receives the chart time of the press.</param>
        /// <returns>True when the timestamp belongs to the current frame and could be mapped.</returns>
        public bool TryGetMusicTimeAt(long inputTicks, out float seconds)
        {
            return _musicTimeMap.TryMap(inputTicks, MajTimeline.FrameCount, out seconds);
        }
        /// <summary>
        ///  The first Note appear timing
        /// </summary>
        public float FirstNoteAppearTiming
        {
            get => _firstNoteAppearTiming;
            set => _firstNoteAppearTiming = value;
        }
        /// <summary>
        /// Current audio Total length
        /// </summary>
        public float AudioLength { get; private set; } = 0f;
        /// <summary>
        /// The timing of audio starting to play
        /// </summary>
        public float AudioStartTime => _audioStartTime;
        // Control
        public bool IsStart { get; private set; } = false;
        public bool IsAutoplay => AutoplayMode != AutoplayModeOption.Disable;
        public AutoplayModeOption AutoplayMode
        {
            get => ModInfo.AutoPlay;
        }

        public JudgeGrade AutoplayGrade { get; private set; } = JudgeGrade.Perfect;
        public GameModInfo ModInfo { get; private set; }
        public float PlaybackSpeed
        {
            get => ModInfo.PlaybackSpeed;
        }
        public GamePlayStatus State { get; private set; } = GamePlayStatus.Start;
        // Data
        public bool IsPracticeMode => _gameInfo.IsPracticeMode;
        internal GameMode Mode => _gameInfo.Mode;
        public MaiScore? HistoryScore { get; private set; }
        public Material BreakMaterial { get; private set; }
        public Material DefaultMaterial { get; private set; }
        public Material HoldShineMaterial { get; private set; }

        [SerializeField]
        private GameObject _allPerfectAnimation;
        [SerializeField]
        private GameObject _fullComboAnimation;
        [SerializeField]
        private GameObject _gameOverAnimation;

        [SerializeField]
        [FormerlySerializedAs("chartVisualDisplayer")]
        private ChartVisualDisplayer _chartVisualDisplayer;

        [SerializeField]
        [FormerlySerializedAs("timeDisplayer")]
        private TimeDisplayer _timeDisplayer;

        [SerializeField]
        [FormerlySerializedAs("chartInfoDisplayer")]
        private ChartInfoDisplayer _chartInfoDisplayer;

        [SerializeField]
        [FormerlySerializedAs("levelCircleDisplayer")]
        private Image _levelCircleDisplayer;

        [SerializeField]
        [FormerlySerializedAs("levelBGDisplayer")]
        private Image _levelBGDisplayer;

        [SerializeField]
        private Sprite _maskSpriteA;
        [SerializeField]
        private Sprite _maskSpriteB;
        [SerializeField]
        private Animator _bgInfoHeaderAnim;
        private UserSetting _userSettings;
        private SystemSetting _systemSettings;
        [SerializeField]
        private GameObject _skipBtn;
        [SerializeField]
        private SpriteMask _noteMask;
        [SerializeField]
        private RectTransform _mainDisplayer;
        [ReadOnlyField]
        [SerializeField]
        private float _thisFrameSec = 0f;
        [ReadOnlyField]
        [SerializeField]
        private float _thisFixedUpdateSec = 0f;
        [ReadOnlyField]
        [SerializeField]
        private float _firstNoteAppearTiming = 0f;
        [ReadOnlyField]
        [SerializeField]
        private float _audioStartTime = -114514;
        private int _chartRotation = 0;

#endif
        /// <summary>The controller that owns gameplay shortcut input and hold state.</summary>
        private FnController _fnController = null!;

        /// <summary>Recognizes the end-of-track prompt when it is visible.</summary>
        private SkipButton? _skipButton;

        /// <summary>Accepts a new A4 button or sensor press at the manual start prompt.</summary>
        private readonly UiActionBinding _manualStart = new(UiActionSampling.ControlState,
            UiActionAggregation.PerSource, ButtonZone.A4, SensorArea.A4);

        /// <summary>Whether the loading sequence is waiting for a manual start command.</summary>
        private bool _waitingForManualStart;

        private Accurate _historyAccurate;

#if !GODOT
        private bool _isManualStartGame = false;
#endif
        /// <summary>Time of the first frame on which the chart has no unjudged notes.</summary>
        private float? _allNotesFinishedTiming = null;
        private EnforceGameFailureCondition _enforceGameFailureCondition = EnforceGameFailureCondition.Disabled;
#if !GODOT

        private float _devicePlaybackOffset = 0f;

        // Offset
        private float _chartOffset = 0f;
        /// <summary>
        /// Setting - Judge - AudioOffset
        /// </summary>
        private float _audioTimeOffsetSec = 0f;
        private float _displayOffsetSec = 0f;

        // From simai command &mv_seek
        private float _videoOffsetSec = 0f;
        // From simai command &mv_wait
        private float _videoWaitTimeSec = 0f;

        private Task _generateAnswerSFXTask = Task.CompletedTask;
        private TextMeshProUGUI _errText;
        private MajTimer _timer = MajTimeline.CreateTimer();
        private float _audioTrackStartAt = 0f;

        private GameInfo _gameInfo;

        private SimaiFile _simaiFile;
        private SimaiChart _chart;
        private ChartSetting _chartSetting;
        private ISongDetail _songDetail;

        private float _trackVolume = 1f;

        private GameplayScreenRotationAngleOption _screenRotationAngle = GameplayScreenRotationAngleOption.Zero;

        private AudioSampleWrap? _audioSample = null;
#else
        /// <summary>Native music stream provided by the Godot player.</summary>
        private AudioSampleWrap _audioSample = null!;
#endif
        private bool _hasPreRollMusic;
#if !GODOT
        private float _preRollSeconds;
#endif
        /// <summary>The timeline time when the non-pre-roll stream started playing.</summary>
        private double? _musicPlaybackStartedAt;

#if !GODOT
        private BGManager _bgManager;
        private NoteLoader _noteLoader;
        private NoteManager _noteManager;
        private NoteAudioManager _noteAudioManager;
        private NotePoolManager _notePoolManager;
        private NoteEffectPool _noteEffectPool;
        private ObjectCounter _objectCounter;
        private RecorderStatusDisplayer _recorderStateDisplayer;

        private readonly CancellationTokenSource _cts = new();
        private readonly ListConfig _listConfig = MajEnv.RuntimeConfig?.List ?? new();
        private readonly SceneSwitcher _sceneSwitcher = MajInstances.SceneSwitcher;

#endif
        private static readonly Utf16PreparedFormat<float, float, float, float> ERROR_TEXT_FORMAT = ZString.PrepareUtf16<float, float, float, float>("Audio {0:F3}\nVideo {1:F3}\nLat {2:F3}\nRate {3:F0}ppm");

        /// <summary>Holds the time constant of the exponential smoothing applied to the diagnostic values.</summary>
        private const float DIAGNOSTIC_SMOOTHING_SEC = 0.5f;
        /// <summary>Holds the minimum interval between diagnostic text refreshes.</summary>
        private const float DIAGNOSTIC_TEXT_INTERVAL_SEC = 0.25f;


        private readonly AudioLockedGameClock _gameClock = new();
#if UNITY_ANDROID || UNITY_EDITOR || GODOT_ANDROID || (GODOT && DEBUG)
        /// <summary>Tracks Android BassSimple startup and recovery for this play only.</summary>
        private AudioSyncTrace? _syncTrace;
#endif
#if !GODOT
        private MusicTimeMap _musicTimeMap = new();
        /// <summary>The provider used for the previous chart clock sample.</summary>
        private ITimeProvider? _musicTimeProvider;
#endif
        private float _displayedAudioDifference;
        private float _displayedVideoDifference;
        private float _displayedLatency;
        private float _displayedRatePpm;
        private float _diagnosticTextTimer;
        private bool _hasDiagnosticValues;

#if !GODOT
        #region GameLoading

        protected override void Awake()
        {
            base.Awake();
            var gameplayCamera = Camera.main;
            if (gameplayCamera != null)
            {
                gameplayCamera.transparencySortMode = TransparencySortMode.CustomAxis;
                gameplayCamera.transparencySortAxis = Vector3.forward;
            }
            Majdata<GamePlayManager>.Instance = this;
            Majdata<INoteController>.Instance = this;
            Majdata<INoteTimeProvider>.Instance = this;
            _gameInfo = Majdata<GameInfo>.Instance!;
            _userSettings = MajEnv.UserSettings;
            _systemSettings = MajEnv.SystemSettings;
            _enforceGameFailureCondition = _userSettings.Game.EnforceGameFailure;
            _isManualStartGame = _userSettings.Game.ManualStartGame;
            DefaultMaterial = RuntimeDatabase.Note.DefaultMaterial;
            BreakMaterial = RuntimeDatabase.Note.BreakMaterial;
            HoldShineMaterial = RuntimeDatabase.Note.HoldShineMaterial;
            if (_gameInfo is null || _gameInfo.Current is null)
            {
                throw new ArgumentNullException(nameof(_gameInfo));
            }
            //print(MajInstances.GameManager.SelectedIndex);
            _screenRotationAngle = _systemSettings.Rendering.GameplayScreenRotationAngle;
            _songDetail = _gameInfo.Current;
            HistoryScore = ScoreManager.GetScore(_songDetail, _listConfig.SelectedDiff);
            if (HistoryScore is not null)
            {
                _historyAccurate = HistoryScore.Acc;
            }
            _timer = MajTimeline.CreateTimer();
            _chartSetting = _gameInfo.ChartSettings;
            var diffColor = RuntimeDatabase.DifficultyColors[(int)_gameInfo.CurrentLevel];
            _levelCircleDisplayer.color = diffColor;
            _levelBGDisplayer.color = diffColor;
            (_audioTimeOffsetSec, _displayOffsetSec) = GameplayChart.GetOffsets(_userSettings, _systemSettings, _chartSetting);
            _trackVolume = (MajEnv.UserSettings.Volume.Track + _chartSetting.TrackVolumeOffset).Clamp(0, 2);
#if !UNITY_EDITOR && UNITY_STANDALONE
            if(_systemSettings.Common.HideCursorInGame)
            {
                Cursor.visible = false;
            }
#endif
            LoadGameMod();
            if (_gameInfo.IsDanMode)
            {
                LoadDanModSettings();
            }
            if (InputManager.IsTouchPanelConnected)
            {
                Destroy(GameObject.Find("EventSystem"));
            }
#if UNITY_ANDROID || UNITY_IOS
            InputManager.UseOuterTouchAsSensor = _userSettings.Game.ButtonRingForTouch;
            InputManager.UseGameplayTouchEnhancementFeatures = true;
#endif
            InputManager.TouchButtonRingEdge = 5.4f;
            InputManager.Override_TouchSimulationRadius = default;
            InputManager.Override_TouchAAreaExtraRadius = default;
            InputManager.Override_TouchBAreaExtraRadius = default;
            InputManager.Override_TouchCAreaExtraRadius = default;
            InputManager.Override_TouchDAreaExtraRadius = default;
            InputManager.Override_TouchEAreaExtraRadius = default;

            MajInstances.BackgroundVideo.Hide();

            _chartInfoDisplayer.SetMetadata(_songDetail, _gameInfo.CurrentLevel);
            _skipButton = _skipBtn.GetComponent<SkipButton>();
            _fnController = GetComponent<FnController>();
            _fnController.Init();
        }
        private void Start()
        {
            _noteManager = Majdata<NoteManager>.Instance!;
            _bgManager = Majdata<BGManager>.Instance!;
            _objectCounter = Majdata<ObjectCounter>.Instance!;
            _noteAudioManager = Majdata<NoteAudioManager>.Instance!;
            _notePoolManager = Majdata<NotePoolManager>.Instance!;
            _noteEffectPool = Majdata<NoteEffectPool>.Instance!;
            _timeDisplayer = Majdata<TimeDisplayer>.Instance!;
            _noteLoader = Majdata<NoteLoader>.Instance!;
            _recorderStateDisplayer = Majdata<RecorderStatusDisplayer>.Instance!;

            _errText = GameObject.Find("ErrText").GetComponent<TextMeshProUGUI>();
            _chartRotation = _userSettings.Game.Rotation.Clamp(-7, 7);

            switch (_screenRotationAngle)
            {
                case GameplayScreenRotationAngleOption._90:
                    _mainDisplayer.rotation = Quaternion.Euler(0, 0, -90);
                    break;
                case GameplayScreenRotationAngleOption._180:
                    _mainDisplayer.rotation = Quaternion.Euler(0, 0, -180);
                    break;
                case GameplayScreenRotationAngleOption._270:
                    _mainDisplayer.rotation = Quaternion.Euler(0, 0, -270);
                    break;
            }

            InitGame().Forget();
            return;
        }
        private void LoadDanModSettings()
        {
            ModInfo = GameplayChart.WithDanSettings(ModInfo, _gameInfo.DanInfo!);
        }
        private void LoadGameMod()
        {
            var modsetting = MajInstances.GameManager.SystemSettings.Mod;
            ModInfo = new GameModInfo(modsetting, _userSettings.Game);
            //AutoplayParam = mod5.Value ?? 7;
        }
        /// <summary>
        /// Parse the chart and load it into memory, or dump it locally if the chart is online
        /// </summary>
        /// <returns></returns>
        private async UniTaskVoid InitGame()
        {
            State = GamePlayStatus.Loading;
            var token = _cts.Token;
            try
            {
                if (_songDetail.IsOnline)
                {
                    var progress = new NetProgress();
                    var lastPercent = 0f;
                    _sceneSwitcher.SetLoadingText($"{"MAJTEXT_DOWNLOADING".i18n()}...");
                    _sceneSwitcher.SetLoadingText($"{"MAJTEXT_DOWNLOADING_AUDIO_TRACK".i18n()}...");
                    var task1 = _songDetail.GetAudioTrackAsync(progress, token: _cts.Token);
                    while (!task1.IsCompleted)
                    {
                        await UniTask.Yield(cancellationToken: token);
                        var percent = progress.Percent.Clamp(0, 1);
                        LedRingLoadingUpdate(percent, lastPercent);
                        lastPercent = percent;
                        _sceneSwitcher.SetLoadingText($"{"MAJTEXT_DOWNLOADING_AUDIO_TRACK".i18n()}...\n{percent * 100:F2}%");
                    }
                    lastPercent = 0;
                    progress.Reset();
                    token.ThrowIfCancellationRequested();
                    _sceneSwitcher.SetLoadingText($"{"MAJTEXT_DOWNLOADING_MAIDATA".i18n()}...");
                    var task2 = _songDetail.GetMaidataAsync(false, progress, token: _cts.Token);
                    while (!task2.IsCompleted)
                    {
                        await UniTask.Yield(cancellationToken: token);
                        var percent = progress.Percent.Clamp(0, 1);
                        LedRingLoadingUpdate(percent, lastPercent);
                        lastPercent = percent;
                        _sceneSwitcher.SetLoadingText($"{"MAJTEXT_DOWNLOADING_MAIDATA".i18n()}...\n{percent * 100:F2}%");
                    }
                    lastPercent = 0;
                    progress.Reset();
                    token.ThrowIfCancellationRequested();
                    _sceneSwitcher.SetLoadingText($"{"MAJTEXT_DOWNLOADING_PICTURE".i18n()}...");
                    var task3 = _songDetail.GetCoverAsync(false, progress, token: _cts.Token);
                    while (!task3.IsCompleted)
                    {
                        await UniTask.Yield(cancellationToken: token);
                        var percent = progress.Percent.Clamp(0, 1);
                        LedRingLoadingUpdate(percent, lastPercent);
                        lastPercent = percent;
                        _sceneSwitcher.SetLoadingText($"{"MAJTEXT_DOWNLOADING_PICTURE".i18n()}...\n{percent * 100:F2}%");
                    }
                    if (!(_chartSetting.DisableVideoBG || _userSettings.Game.SkipVideoDownload))
                    {
                        lastPercent = 0;
                        progress.Reset();
                        token.ThrowIfCancellationRequested();
                        _sceneSwitcher.SetLoadingText($"{"MAJTEXT_DOWNLOADING_VIDEO".i18n()}...");
                        var task4 = _songDetail.GetVideoPathAsync(progress, token: _cts.Token);
                        while (!task4.IsCompleted)
                        {
                            await UniTask.Yield(cancellationToken: token);
                            var percent = progress.Percent.Clamp(0, 1);
                            LedRingLoadingUpdate(percent, lastPercent);
                            lastPercent = percent;
                            _sceneSwitcher.SetLoadingText($"{"MAJTEXT_DOWNLOADING_VIDEO".i18n()}...\n{percent * 100:F2}%");
                        }
                    }
                    _sceneSwitcher.SetLoadingText(string.Empty);
                }

                _chartInfoDisplayer.SetCover(await _songDetail.GetCoverAsync(false));
                await LoadAudioTrack();
                token.ThrowIfCancellationRequested();
                await InitBackground();
                token.ThrowIfCancellationRequested();
                await ParseChart();
                token.ThrowIfCancellationRequested();
                await LoadNotes();
                token.ThrowIfCancellationRequested();
                await PrepareToPlay();
            }
            catch (EmptyChartException)
            {
                await UniTask.SwitchToMainThread();
                InputManager.ClearAllSubscriber();
                MajInstances.SceneSwitcher.SetLoadingText("MAJTEXT_ERR_EMPTY_CHART".i18n(), Color.red);
                await UniTask.Delay(1000);
                ReturnTo().Forget();
            }
            catch (OBSRecorderException)
            {
                await UniTask.SwitchToMainThread();
                InputManager.ClearAllSubscriber();
                MajInstances.SceneSwitcher.SetLoadingText("MAJTEXT_ERR_OBSERROR".i18n(), Color.red);
                await UniTask.Delay(1000);
                ReturnTo().Forget();
            }
            catch (InvalidSimaiMarkupException syntaxE)
            {
                await UniTask.SwitchToMainThread();
                MajInstances.SceneSwitcher.SetLoadingText($"{"MAJTEXT_ERR_INVALID_SYNTAX".i18n()}\n(at L{syntaxE.Line}:C{syntaxE.Column}) \"{syntaxE.Content}\"\n{syntaxE.Message}", Color.red);
                MajDebug.LogError(syntaxE);
                return;
            }
            catch (HttpException httpEx)
            {
                await UniTask.SwitchToMainThread();
                MajInstances.SceneSwitcher.SetLoadingText("MAJTEXT_ERR_DOWNLOAD_FAILED".i18n(), Color.red);
                MajDebug.LogError(httpEx);
                return;
            }
            catch (InvalidAudioTrackException audioEx)
            {
                await UniTask.SwitchToMainThread();
                MajInstances.SceneSwitcher.SetLoadingText($"{"MAJTEXT_ERR_LOAD_CHART_FAILED".i18n()}\n{audioEx.Message}", Color.red);
                MajDebug.LogError(audioEx);
                return;
            }
            catch (TaskCanceledException e)
            {
                MajDebug.LogWarning(e);
                return;
            }
            catch (OperationCanceledException canceledEx)
            {
                MajDebug.LogWarning(canceledEx);
                return;
            }
            catch (Exception e)
            {
                await UniTask.SwitchToMainThread();
                MajInstances.SceneSwitcher.SetLoadingText($"{"MAJTEXT_ERR_UNKNOWN".i18n()}\n{e.Message}", Color.red);
                MajDebug.LogError(e);
                throw;
            }
        }
        private void LedRingLoadingUpdate(float percent, float lastPercent)
        {
            var progress = (int)(8 * percent);
            var lastProgress = (int)(8 * lastPercent);
            if (progress == lastProgress)
            {
                return;
            }
            CabinetLed.SetAllLight(Color.black);
            if (progress == 0)
            {
                CabinetLed.SetSineFunc(0, Color.green, 1000);
                return;
            }
            else if (progress == 8)
            {
                CabinetLed.SetAllLight(Color.green);
                return;
            }
            for (var i = 0; i < progress; i++)
            {
                CabinetLed.SetButtonLight(Color.green, i);
            }
            CabinetLed.SetSineFunc(progress, Color.green, 1000);
        }


        private async UniTask LoadAudioTrack()
        {
            var audioSample = await _songDetail.GetAudioTrackAsync();
            if (audioSample is null || audioSample.IsEmpty)
            {
                throw new InvalidAudioTrackException("Failed to decode audio track", string.Empty);
            }
            _audioSample = audioSample;
            _audioSample.SetVolume(_trackVolume);
            _audioSample.Speed = PlaybackSpeed;
            _audioSample.IsLoop = false;
            _audioSample.CurrentSec = 0;
            if (IsPracticeMode)
            {
                if (_gameInfo.TimeRange is Range<double> timeRange)
                {
                    var playbackSpeed = PlaybackSpeed;
                    var startAt = timeRange.Start;
                    var endAt = timeRange.End;
                    startAt = Math.Max(startAt - 3, 0) / playbackSpeed;
                    endAt = Math.Min(endAt, _audioSample.Length.TotalSeconds) / playbackSpeed;

                    if (startAt >= endAt)
                    {
                        //throw a exception
                    }

                    _audioTrackStartAt = (float)startAt;
                }
            }
            AudioLength = (float)_audioSample.Length.TotalSeconds / MajEnv.SystemSettings.Mod.PlaybackSpeed;
        }
        /// <summary>
        /// Parse the chart into memory
        /// </summary>
        /// <returns></returns>
        /// <exception cref="TaskCanceledException"></exception>
        private async UniTask ParseChart()
        {
            void ChartMirror(ref string chartContent)
            {
                var mirrorType = _userSettings.Game.Mirror;
                if (mirrorType is MirrorOption.Off)
                {
                    return;
                }

                chartContent = SimaiMirror.NoteMirrorHandle(chartContent, mirrorType);
            }
            MajInstances.SceneSwitcher.SetLoadingText($"{"MAJTEXT_DESERIALIZATION".i18n()}...");

            _simaiFile = await _songDetail.GetMaidataAsync(true);
            _chartOffset = _simaiFile.Offset;
            var levelIndex = (int)_gameInfo.CurrentLevel;
            var maidata = _simaiFile.Charts[levelIndex].Fumen;

            if (string.IsNullOrEmpty(maidata))
            {
                throw new EmptyChartException();
            }

            ChartMirror(ref maidata);
            _chart = await SimaiParser.ParseChartAsync(_songDetail.Levels[levelIndex], _songDetail.Designers[levelIndex], maidata);
            var mvSeekCmd = _simaiFile.Commands.FirstOrDefault(x => x.Prefix == "mv_seek");
            var mvWaitCmd = _simaiFile.Commands.FirstOrDefault(x => x.Prefix == "mv_wait");
            if (float.TryParse(mvSeekCmd.Value, out var offsetSec))
            {
                if (offsetSec < 0)
                {
                    MajDebug.LogWarning($"Invalid \"&mv_seek\" value: {offsetSec}. Value must be non-negative. Ignored.");
                }
                else
                {
                    _videoOffsetSec = offsetSec;
                }
            }
            else
            {
                MajDebug.LogWarning($"Failed to parse \"&mv_seek\" value: {mvSeekCmd.Value}");
            }
            if (float.TryParse(mvWaitCmd.Value, out var waitTimeSec))
            {
                if (waitTimeSec < 0)
                {
                    MajDebug.LogWarning($"Invalid \"&mv_wait\" value: {waitTimeSec}. Value must be non-negative. Ignored.");
                }
                else
                {
                    _videoWaitTimeSec = waitTimeSec;
                }
            }
            else
            {
                MajDebug.LogWarning($"Failed to parse \"&mv_wait\" value: {mvSeekCmd.Value}");
            }
            if (IsPracticeMode)
            {
                if (_gameInfo.TimeRange is Range<double> timeRange)
                {
                    var range = new Range<double>(timeRange.Start - _simaiFile.Offset, timeRange.End - _simaiFile.Offset);
                    _chart = _chart.Clamp(range);
                }
                //else if (_gameInfo.ComboRange is Range<long> comboRange)
                //{
                //    _chart = _chart.Clamp(comboRange);
                //    if (_chart.NoteTimings.Length != 0)
                //    {
                //        var startAt = _chart.NoteTimings[0].Timing;
                //        startAt = Math.Max(startAt - 3, 0);

                //        _audioTrackStartAt = (float)startAt;
                //    }
                //}
            }
            // Setting - Judge - AutoAdjustAudioOffset: measure the chart once, remember the result in
            // the chart settings, and let later loads reuse it instead of measuring again.
            if (_userSettings.Judge.AutoAdjustAudioOffset)
            {
                var analysis = await OffsetAnalysisService.AnalyzeAndStoreAsync(
                    _songDetail, levelIndex, _chartSetting, _audioSample, _cts.Token);
                if (analysis is not null && analysis.Confidence is not OffsetConfidence.Unreliable)
                {
                    _audioTimeOffsetSec += (float)(analysis.DeltaMilliseconds / 1000.0);
                }
            }
            _chart = GameplayChart.ApplyModifiers(_chart, ModInfo, _chartOffset + _audioTimeOffsetSec, _displayOffsetSec);
            await UniTask.SwitchToMainThread();
            _chartVisualDisplayer.SetSimaiChart(_chart, _audioTimeOffsetSec, AudioLength);
            await UniTask.SwitchToThreadPool();
            var simaiCmd = _simaiFile.Commands.FirstOrDefault(x => x.Prefix == "clock_count");
            var countnum = 4;
            if (!int.TryParse(simaiCmd.Value, out countnum))
            {
                countnum = 4;
            }
            var generateAnswerSchedule = _noteAudioManager.GenerateAnswerSchedule(_chart, _audioSample, PlaybackSpeed, 1f, IsPracticeMode, countnum);
            _generateAnswerSFXTask = generateAnswerSchedule;
        }

        /// <summary>
        /// Load the background picture and set brightness
        /// </summary>
        /// <returns></returns>
        private async UniTask InitBackground()
        {
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);

            var dim = _userSettings.Game.BackgroundDim;

            if (dim < 1f)
            {
                var isNeed2DownloadVideo = _songDetail.IsOnline && !_songDetail.IsVideoLoaded;
                var cover = await _songDetail.GetCoverAsync(false);
                await UniTask.SwitchToMainThread();
                if (_chartSetting.DisableVideoBG || (_userSettings.Game.SkipVideoDownload && isNeed2DownloadVideo))
                {
                    _bgManager.SetBackgroundPic(cover);
                }
                else
                {
                    var videoPath = await _songDetail.GetVideoPathAsync();
                    await UniTask.SwitchToMainThread();
                    if (string.IsNullOrEmpty(videoPath))
                    {
                        _bgManager.SetBackgroundPic(cover);
                    }
                    else
                    {
                        await _bgManager.SetMovieAsync(videoPath, cover);
                        await UniTask.SwitchToMainThread();
                    }
                }
            }

            _bgManager.SetBrightness(0f);
        }
        /// <summary>
        /// Parse and load notes into NotePool
        /// </summary>
        /// <returns></returns>
        private async UniTask LoadNotes()
        {
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);

            _noteLoader.NoteSpeed = GameplayChart.GetNoteSpeed(_userSettings.Game.TapSpeed);
            _noteLoader.TouchSpeed = _userSettings.Game.TouchSpeed;
            _noteLoader.SlidePathStyle = _userSettings.Display.SlidePathStyle;
            _noteLoader.ChartRotation = _chartRotation + (2 * (int)_screenRotationAngle);

            //var loaderTask = noteLoader.LoadNotes(Chart);
            var loaderTask = _noteLoader.LoadNotesIntoPoolAsync(_chart, _cts.Token);
            var lastPercent = 0f;
            while (!loaderTask.Status.IsCompleted())
            {
                var percent = (float)_noteLoader.Progress.Clamp(0, 1);
                MajInstances.SceneSwitcher.SetLoadingText($"{"MAJTEXT_LOADING_CHART".i18n()}...\n{_noteLoader.Progress * 100:F2}%");
                LedRingLoadingUpdate(percent, lastPercent);
                lastPercent = percent;
                await UniTask.Yield();
            }
            if (loaderTask.Status.IsCanceled())
            {
                CabinetLed.SetAllLight(Color.white);
                return;
            }
            else if (loaderTask.Status.IsFaulted())
            {
                var task = loaderTask.AsTask();
                var e = task.Exception.InnerException;

                MajInstances.SceneSwitcher.SetLoadingText($"{"MAJTEXT_ERR_LOAD_CHART_FAILED".i18n()}\n{e.Message}%", Color.red);
                CabinetLed.SetAllLight(Color.red);
                MajDebug.LogException(task.Exception);
                StopAllCoroutines();
                throw e;
            }
            MajInstances.SceneSwitcher.SetLoadingText($"{"MAJTEXT_LOADING_CHART".i18n()}...\n100.00%");

            _noteEffectPool.Init();
            await UniTask.Yield();
        }
        private async UniTask PrepareToPlay()
        {
            if (_audioSample is null)
            {
                return;
            }
            CabinetLed.SetAllLight(Color.white);
            await UniTask.SwitchToMainThread();
            switch (ModInfo.NoteMask)
            {
                case "Inner":
                    _noteMask.gameObject.SetActive(true);
                    _noteMask.sprite = _maskSpriteB;
                    break;
                case "Outer":
                    _noteMask.gameObject.SetActive(true);
                    _noteMask.sprite = _maskSpriteA;
                    break;
                case "Disable":
                    _noteMask.gameObject.SetActive(false);
                    break;
            }
            var token = _cts.Token;
            const float BG_FADE_IN_LENGTH_SEC = 0.25f;
            Time.timeScale = 1f;
            var firstClockTiming = _noteAudioManager.FirstClockTiming;
            var extraTime = GameplayChart.GetLeadIn(_userSettings.Game.LeadInTime, firstClockTiming, FirstNoteAppearTiming);

            // Bake the lead-in into the music stream so it starts before chart zero and the clock can lock to it from the
            // first frame. Practice mode seeks into the track and keeps the frame-driven start.
            AudioSampleWrap? preRollSample = null;
            if (!IsPracticeMode && PlaybackSpeed == 1f)
            {
                preRollSample = AudioManager.TryCreatePreRollMusic(_audioSample!, extraTime + GameplayChart.PreRollMargin);
            }
            _hasPreRollMusic = preRollSample is not null;
            if (_hasPreRollMusic)
            {
                _audioSample = preRollSample;
                _preRollSeconds = (float)((PreRollAudioSample)preRollSample!).PreRollSeconds;
                _audioSample!.SetVolume(_trackVolume);
            }
            // The answer track needs the same pre-roll, so it is built only after the length is known.
            _generateAnswerSFXTask = _noteAudioManager.BuildAnswerTrack(_hasPreRollMusic ? _preRollSeconds : 0f);

            await _noteManager.InitAsync();
            while (!_generateAnswerSFXTask.IsCompleted)
            {
                token.ThrowIfCancellationRequested();
                await UniTask.Yield();
            }
            var allBackgroundTasks = ListManager.WaitForBackgroundTaskSuspendAsync();
            await UniTask.SwitchToMainThread();
            var isAwaited = !allBackgroundTasks.IsCompleted;
            if (!allBackgroundTasks.IsCompleted)
            {
                _sceneSwitcher.SetLoadingText($"{"MAJTEXT_WAITING_FOR_BACKGROUND_TASKS_SUSPEND".i18n()}...");
            }
            while (!allBackgroundTasks.IsCompleted)
            {
                await UniTask.Yield(token);
            }
            if (isAwaited)
            {
                GC.Collect();
                await UniTask.Delay(2000, true, cancellationToken: token);
            }
            token.ThrowIfCancellationRequested();
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);

            var wait4Recorder = Recording.Recorder.StartRecordAsync($"{_songDetail.Title}_{_songDetail.Designers[(int)_gameInfo.CurrentLevel]}");
            while (!wait4Recorder.IsCompleted)
            {
                token.ThrowIfCancellationRequested();
                await UniTask.SwitchToMainThread();
                _sceneSwitcher.SetLoadingText($"{"MAJTEXT_WAITING_FOR_RECORDER".i18n()}...");
                await UniTask.Yield();
            }
            token.ThrowIfCancellationRequested();
            if (wait4Recorder.IsFaulted)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                var failure = wait4Recorder.Exception.GetBaseException();
                var outputUnavailable = AndroidCapturePolicy.IsOutputUnavailable(failure);
                if (MajEnv.SystemSettings.Common.RecordMode != RecordModeOption.FFmpeg ||
                    (!outputUnavailable && !AndroidCapturePolicy.IsHardwareUnavailable(failure)))
                {
                    throw failure;
                }
                await UniTask.SwitchToMainThread();
                if (!Recording.Recorder.HasReportedCameraFailure(failure))
                {
                    MajDebug.LogError(nameof(Recording.Recorder), $"Cannot start Android hardware recording: {failure.Message}");
                }
                var message = outputUnavailable ? "MAJTEXT_RECORDING_SAVE_FAILED" : "MAJTEXT_ERR_HARDWARE_RECORDING";
                _sceneSwitcher.SetLoadingText(message.i18n(), Color.red);
                await UniTask.Delay(1500, true, cancellationToken: token);
#else
                throw wait4Recorder.Exception.GetBaseException();
#endif
            }
            await UniTask.SwitchToMainThread();
            _sceneSwitcher.SetLoadingText("Loading...");
            MajInstances.GameManager.DisableGC();

            await UniTask.Delay(1000, cancellationToken: token);
            if (_isManualStartGame)
            {
                _sceneSwitcher.SetLoadingText($"{"MAJTEXT_GAME_PRESS_4TH_BUTTON_TO_CONTINUE".i18n()}...");
                _waitingForManualStart = true;
                try
                {
                    while (_waitingForManualStart)
                    {
                        await UniTask.Yield(PlayerLoopTiming.LastUpdate, token);
                    }
                }
                finally
                {
                    _waitingForManualStart = false;
                }
                _sceneSwitcher.SetLoadingText("Loading...");
                await UniTask.Yield(token);
            }
            _sceneSwitcher.SetLoadingText(string.Empty);

#if UNITY_ANDROID || UNITY_EDITOR
            if (Application.platform == RuntimePlatform.Android && MajDebug.MinLogLevel == LogLevel.Debug &&
                MajEnv.SystemSettings.Audio.Backend == SoundBackendOption.BassSimple)
            {
                _syncTrace = new AudioSyncTrace();
                MajDebug.LogDebug("Audio", $"[SyncTrace] start song={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_songDetail):X8} " +
                    $"online={_songDetail.IsOnline} preRoll={_preRollSeconds:F4} speed={PlaybackSpeed} " +
                    $"answer={_noteAudioManager.AnswerTrack is not null} firstClock={firstClockTiming:F4}");
            }
#endif
            await MajInstances.SceneSwitcher.FadeOutAsync(); //wait the animation

            if (_hasPreRollMusic)
            {
                _audioStartTime = (float)(_timer.ElapsedSecondsAsFloat + _preRollSeconds);
            }
            else
            {
                _audioStartTime = (float)(_timer.ElapsedSecondsAsFloat + _audioSample.CurrentSec) + extraTime;
            }
            _gameClock.Clear();
            _musicTimeMap.Clear();
            _thisFrameSec = _hasPreRollMusic ? -_preRollSeconds : -extraTime;
            _thisFixedUpdateSec = _thisFrameSec;

            State = GamePlayStatus.Running;
            IsStart = true;
            var startSec = _audioTrackStartAt * PlaybackSpeed;
            if (_hasPreRollMusic)
            {
                // Both streams start together at the beginning of the same pre-roll, so the answer track stays
                // sample-aligned with the music and the clock locks while the lead-in plays.
                _audioSample.CurrentSec = -_preRollSeconds;
                _audioSample.Play();
                _noteAudioManager.SeekAnswerTrack(-_preRollSeconds, 1f);
                _noteAudioManager.PlayAnswerTrack();
            }
            if (!IsPracticeMode)
            {
                var userSettingBGDim = _userSettings.Game.BackgroundDim;
                var dimDiff = 1 - userSettingBGDim;
                var bgFadeStartTiming = MathF.Min(firstClockTiming, -BG_FADE_IN_LENGTH_SEC);
                if (_hasPreRollMusic)
                {
                    // Both streams already run from the same pre-roll and the clock settles during it.
                    while (_thisFrameSec < 0f)
                    {
                        if (_thisFrameSec > bgFadeStartTiming)
                        {
                            var fadeProgress = ((_thisFrameSec - bgFadeStartTiming) / BG_FADE_IN_LENGTH_SEC).Clamp(0f, 1f);
                            _bgManager.SetBrightness(fadeProgress * dimDiff);
                        }
                        await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);
                        token.ThrowIfCancellationRequested();
                    }
                }
                else
                {
                    while (_timer.ElapsedSecondsAsFloat - _audioStartTime < 0)
                    {
                        var timeDiff = _timer.ElapsedSecondsAsFloat - _audioStartTime;
                        if (timeDiff > bgFadeStartTiming)
                        {
                            var fadeProgress = ((timeDiff - bgFadeStartTiming) / BG_FADE_IN_LENGTH_SEC).Clamp(0f, 1f);
                            var dim = fadeProgress * dimDiff;
                            _bgManager.SetBrightness(dim);
                        }
                        await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);
                        token.ThrowIfCancellationRequested();
                    }
                }
            }
            UniTask.Void(async () =>
            {
                MajDebug.LogDebug($"Waiting for the video to be ready to play\nVideo seek: {_videoOffsetSec}s\nVideo wait time: {_videoWaitTimeSec}s");
                var videoStartTime = startSec + (_videoWaitTimeSec * PlaybackSpeed);
                var videoWaitTimeSec = _videoWaitTimeSec;
                while (_timer.ElapsedSecondsAsFloat < videoWaitTimeSec)
                {
                    token.ThrowIfCancellationRequested();
                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);
                }
                token.ThrowIfCancellationRequested();
                var videoStartAt = startSec + (_videoOffsetSec * PlaybackSpeed);
                MajDebug.LogDebug($"Start playing video at {videoStartAt}s");
                _bgManager.PlayVideo(videoStartAt, PlaybackSpeed);
                MajDebug.LogDebug("Video wait loop exited");
            });
            _bgManager.SetBrightness(1 - _userSettings.Game.BackgroundDim);
            if (!_hasPreRollMusic)
            {
                _audioSample.Volume = 0;
                _audioSample.CurrentSec = startSec;
                _musicPlaybackStartedAt = _timer.ElapsedSeconds;
                _audioSample.Play();
                _noteAudioManager.SeekAnswerTrack(startSec, PlaybackSpeed);
                _noteAudioManager.PlayAnswerTrack();
            }
            // The pre-roll path started the answer track together with the music at the beginning of the lead-in.

            _audioStartTime = _timer.ElapsedSecondsAsFloat - _audioTrackStartAt;
            if (!_hasPreRollMusic)
            {
                // The pre-roll already locked the clock while the silence played; keep that lock across chart zero.
                _gameClock.Clear();
                _musicTimeMap.Clear();
            }
            MajDebug.LogInfo($"Chart playback speed: {PlaybackSpeed}x");
            _bgInfoHeaderAnim.SetTrigger("fadeIn");
            if (IsPracticeMode)
            {
                var elapsedSeconds = 0f;
                var originVol = _trackVolume;

                BgHeaderFadeOut();
                try
                {
                    while (elapsedSeconds < 3)
                    {
                        token.ThrowIfCancellationRequested();
                        _audioSample.Volume = elapsedSeconds / 3f * originVol;
                        await UniTask.Yield();
                        elapsedSeconds += MajTimeline.DeltaTime;
                    }
                }
                catch (Exception e)
                {
                    MajDebug.LogException(e);
                }
            }
            else
            {
                token.ThrowIfCancellationRequested();
                _audioSample.Volume = _trackVolume;
                await UniTask.Delay(3000);
                token.ThrowIfCancellationRequested();
                BgHeaderFadeOut();
            }
        }
        private void BgHeaderFadeOut()
        {
            if (_gameInfo.IsDanMode)
            {
                return;
            }
            switch (MajEnv.UserSettings.Display.BGInfo)
            {
                case BGInfoOption.Achievement_101:
                case BGInfoOption.Achievement_100:
                case BGInfoOption.Achievement:
                case BGInfoOption.AchievementClassical:
                case BGInfoOption.AchievementClassical_100:
                case BGInfoOption.S_Border:
                case BGInfoOption.SS_Border:
                case BGInfoOption.SSS_Border:
                case BGInfoOption.MyBest:
                case BGInfoOption.DXScore:
                    _bgInfoHeaderAnim.SetTrigger("fadeOut");
                    break;
                case BGInfoOption.CPCombo:
                case BGInfoOption.PCombo:
                case BGInfoOption.Combo:
                case BGInfoOption.DXScoreRank:
                case BGInfoOption.Diff:
                    break;
                default:
                    return;
            }
        }

        #endregion

#endif
        #region GameUpdate
#if !GODOT
        /// <summary>Advances the chart clock and updates the gameplay components for the current input frame.</summary>
        /// <param name="timeProvider">The provider sampled before processing input.</param>
        /// <param name="frameInputTicks">The input ticks paired with the timeline sample, or zero if unavailable.</param>
        /// <param name="inputCutoffTicks">The input ticks recorded after collecting the current frame's input.</param>
        internal void OnPreUpdate(ITimeProvider timeProvider, long frameInputTicks, long inputCutoffTicks)
        {
            using (UnityProfiler.Create("GamePlayManager.OnPreUpdate"))
            {
                if (!ReferenceEquals(_musicTimeProvider, timeProvider))
                {
                    _musicTimeMap.Clear();
                    _musicTimeProvider = timeProvider;
                }

                AudioTimeUpdate(frameInputTicks, inputCutoffTicks);
                ComponentPreUpdate();
            }
        }
        /// <summary>Finishes note updates before Game receives the current UI publication.</summary>
        internal void OnUpdate()
        {
            using (UnityProfiler.Create("GamePlayManager.OnUpdate"))
            {
                NoteManagerUpdate();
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

#endif
        /// <summary>Clears pending shortcut progress when the scene loses input ownership.</summary>
        void IUiInputHandler.CancelInput()
        {
            _manualStart.Cancel();
            if (_fnController != null)
            {
                _fnController.CancelInput();
            }
        }

        /// <summary>Executes at most one gameplay shortcut after the notes have processed this frame.</summary>
        /// <param name="context">The current scene input and its physical ownership mask.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            if (State == GamePlayStatus.Ended)
            {
                ((IUiInputHandler)this).CancelInput();
                return;
            }
            if (_noteManager != null)
            {
                _noteManager.BlockUiInput(ref context);
            }
            if (_waitingForManualStart && context.TryConsume(_manualStart, UiTrigger.Pressed))
            {
                _waitingForManualStart = false;
                // The start press must not double as the A4 contact of a retry chord.
                ((IUiInputHandler)this).CancelInput();
                return;
            }
            if (State == GamePlayStatus.WaitForEnd && _skipButton != null && _skipButton.TryConsume(ref context))
            {
                RequestResults();
                return;
            }
#if GODOT
            if (_fnController == null)
#else
            if (_fnController == null || !_fnController.isActiveAndEnabled)
#endif
            {
                return;
            }
#if GODOT
            var action = _fnController.UpdateInputState(ref context, MajTimeline.DeltaTime);
            if (action != FnController.FnAction.None)
            {
                _host.PerformShortcut(action, false);
            }
#else
            switch (_fnController.UpdateInputState(ref context, MajTimeline.DeltaTime))
            {
                case FnController.FnAction.TrackSkip:
                    SkipTrack().Forget();
                    break;
                case FnController.FnAction.QuickTrackSkip:
                    SkipTrack(quickReturn: true).Forget();
                    break;
                case FnController.FnAction.FastRetry:
                    FastRetry().Forget();
                    break;
                case FnController.FnAction.FastPractice:
                    FastPractice();
                    break;
            }
#endif
        }

#if GODOT
        /// <summary>Runs the original end-of-round checks after the host has processed its note pools.</summary>
        internal void OnLateUpdate()
        {
            _thisFrameSec = _host.Seconds;
            if (_objectCounter.IsGameOver)
            {
                CalculateScore(playEffect: false);
                _host.EndCourse();
                return;
            }
            EnforceGameFailureLateUpdate();
            if (!_host.IsLeaving)
            {
                GameControlLateUpdate();
            }
        }
#else
        internal void OnLateUpdate()
        {
            using (UnityProfiler.Create("GamePlayManager.OnLateUpdate"))
            {
                switch (State)
                {
                    case GamePlayStatus.WaitForEnd:
                    case GamePlayStatus.Blocking:
                    case GamePlayStatus.Running:
                        _noteAudioManager.OnLateUpdate();
                        _noteManager.OnLateUpdate();
                        _objectCounter.OnLateUpdate();
                        EnforceGameFailureLateUpdate();
                        break;
                }
                GameControlLateUpdate();
                _noteEffectPool.OnLateUpdate();
                _recorderStateDisplayer.OnLateUpdate();
                if (_bgManager.IsVideoEnded)
                {
                    _bgManager.SetBrightness(0f);
                }
            }
        }
#endif
        /// <summary>Checks the final judgment delay, completion effect and the end of the track.</summary>
        private void GameControlLateUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("GamePlayManager.GameControlUpdate"))
#endif
            {
#if !GODOT
                if (_audioSample is null)
                {
                    return;
                }
#endif
                if (State < GamePlayStatus.Running)
                {
                    return;
                }
                else if (!_objectCounter.AllFinished)
                {
                    return;
                }
                if (_allNotesFinishedTiming is null)
                {
                    _allNotesFinishedTiming = _thisFrameSec;
                    return;
                }
                else
                {
                    if (_thisFrameSec - (float)_allNotesFinishedTiming < 0.1)
                    {
                        return;
                    }
                }
#if GODOT
                var remainingTime = _thisFrameSec - _host.AudioLength;
#else
                var remainingTime = _thisFrameSec - (_audioSample.Length.TotalSeconds / PlaybackSpeed);
#endif
                switch (State)
                {
                    case GamePlayStatus.Running:
                        {
                            var result = CalculateScore();

                            switch (result.ComboState)
                            {
                                case ComboState.APPlus:
                                case ComboState.AP:
                                case ComboState.FCPlus:
                                case ComboState.FC:
                                    if (IsPracticeMode)
                                    {
                                        RequestPracticeRound(2000);
                                    }
                                    else
                                    {
                                        RequestResults(5000);
                                    }
                                    return;
                            }
                            if (remainingTime < -7 && !IsPracticeMode)
                            {
                                _skipBtn.SetActive(true);
#if GODOT
                                _skipButton = new SkipButton();
#endif
                            }
                            State = GamePlayStatus.WaitForEnd;
                        }
                        break;
                    case GamePlayStatus.WaitForEnd:
                        {
                            if (IsPracticeMode)
                            {
                                RequestPracticeRound();
                                return;
                            }
                            else if (remainingTime >= 0)
                            {
                                _skipBtn.SetActive(false);
                                RequestResults(2000);
                            }
                        }
                        break;
                }
            }
        }
        /// <summary>Starts the result transition with the delay selected by the source state machine.</summary>
        /// <param name="delayMilliseconds">Time to leave the field visible before fading.</param>
        private void RequestResults(int delayMilliseconds = 100)
        {
#if GODOT
            _host.FinishTrack(delayMilliseconds);
#else
            EndGame(delayMilliseconds).Forget();
#endif
        }

        /// <summary>Schedules the original practice fade and advances the round queue.</summary>
        /// <param name="delayMilliseconds">Time to leave the field visible before fading audio.</param>
        private void RequestPracticeRound(int delayMilliseconds = 100)
        {
#if GODOT
            _host.AdvancePractice(delayMilliseconds);
#else
            NextRound4Practice(delayMilliseconds).Forget();
#endif
        }

#if !GODOT
        private void ComponentPreUpdate()
        {
            switch (State)
            {
                case GamePlayStatus.WaitForEnd:
                case GamePlayStatus.Blocking:
                case GamePlayStatus.Running:
                    _noteAudioManager.OnPreUpdate();
                    _noteManager.OnPreUpdate();
                    _notePoolManager.OnPreUpdate();
                    _objectCounter.OnPreUpdate();
                    break;
            }
            Profiler.BeginSample("TimeDisplayer.OnPreUpdate");
            _timeDisplayer.OnPreUpdate();
            Profiler.EndSample();
        }
        private void NoteManagerUpdate()
        {
            switch (State)
            {
                case GamePlayStatus.WaitForEnd:
                case GamePlayStatus.Blocking:
                case GamePlayStatus.Running:
                    _noteManager.OnUpdate();
                    break;
            }
        }
#endif
        /// <summary>Applies the selected failure condition after the original judgment and shortcut updates.</summary>
        private void EnforceGameFailureLateUpdate()
        {
            if (_enforceGameFailureCondition == EnforceGameFailureCondition.Disabled)
            {
                return;
            }
            else if (State != GamePlayStatus.Running && State != GamePlayStatus.Blocking)
            {
                return;
            }
            else if (_gameInfo.IsDanMode || IsPracticeMode)
            {
                return;
            }

            var action = FnController.GetFailureAction(_enforceGameFailureCondition, IsClassicMode, _historyAccurate, _objectCounter);
#if GODOT
            if (action != FnController.FnAction.None)
            {
                _host.PerformShortcut(action, true);
            }
#else
            if (action == FnController.FnAction.FastRetry)
            {
                EnforceFastRetry().Forget();
            }
            else if (action == FnController.FnAction.TrackSkip)
            {
                EnforceTrackSkipTo().Forget();
            }
#endif
        }
#if !GODOT
        /// <summary>Advances the chart clock and records its relationship to the current input frame.</summary>
        /// <param name="frameInputTicks">The input ticks paired with the elapsed timeline sample.</param>
        /// <param name="inputCutoffTicks">The input ticks recorded after collecting input.</param>
        private void AudioTimeUpdate(long frameInputTicks, long inputCutoffTicks)
        {
            using (UnityProfiler.Create("GamePlayManager.AudioTimeUpdate"))
            {
                if (_audioSample is null)
                {
                    return;
                }
                else if (AudioStartTime == -114514f)
                {
                    return;
                }

                switch (State)
                {
                    case GamePlayStatus.Running:
                    case GamePlayStatus.Blocking:
                    case GamePlayStatus.WaitForEnd:
                        {
                            //Do not use this!!!! This have connection with sample batch size
                            //AudioTime = (float)audioSample.GetCurrentTime();
                            var elapsedSeconds = _timer.ElapsedSeconds;
                            var fallbackTime = (float)(elapsedSeconds - _audioStartTime + _devicePlaybackOffset);
                            SampleMusicClock(elapsedSeconds, fallbackTime, frameInputTicks, inputCutoffTicks);
                        }
                        break;
                }
            }
        }
#else
        /// <summary>Pairs the native stream and its answer track with the current play request.</summary>
        /// <param name="music">Stream whose audible position determines chart time.</param>
        /// <param name="sounds">Original note audio service for the current chart.</param>
        /// <param name="startedAt">Host timestamp at which the device received the play request.</param>
        /// <param name="start">Start of the played range in chart seconds.</param>
        internal void BindNativeMusic(AudioSampleWrap music, NoteAudioManager sounds, double startedAt, float start)
        {
            _audioSample = music;
            _noteAudioManager = sounds;
            _musicPlaybackStartedAt = startedAt;
            _audioTrackStartAt = start;
            _thisFrameSec = _host.Seconds;
            _hasPreRollMusic = music is PreRollAudioSample;
#if GODOT_ANDROID || DEBUG
            if (MajDebug.MinLogLevel == LogLevel.Debug)
            {
                _syncTrace = new AudioSyncTrace();
            }
#endif
        }

        /// <summary>Samples the device clock at the same unscaled time used by the current input frame.</summary>
        /// <param name="now">Monotonic time at frame start.</param>
        /// <param name="fallback">Chart time before any audible position is available.</param>
        /// <param name="available">Whether the stream returned a usable position.</param>
        /// <returns>The time for the original note and input pipelines.</returns>
        internal float AudioTimeUpdate(double now, float fallback, out bool available)
        {
            var session = PlayerSession.Instance;
            available = SampleMusicClock(now, fallback, session.FrameInputTicks, session.InputCutoffTicks);
            return _thisFrameSec;
        }

        /// <summary>Passes the current Godot frame and video position to the original readout.</summary>
        /// <param name="audioDifference">Audible playback time relative to chart time, in seconds.</param>
        /// <param name="latency">Reported output latency in seconds.</param>
        /// <param name="seconds">Current chart time in seconds.</param>
        internal void UpdateHostDiagnostics(float audioDifference, float latency, float seconds)
        {
            var videoDifference = (float)_host.BackgroundTime - seconds * PlaybackSpeed;
            var ratePpm = (float)((_gameClock.Rate - 1) * 1_000_000);
            UpdateDiagnosticText(audioDifference, videoDifference, latency, ratePpm, MajTimeline.UnscaledDeltaTime);
        }
#endif

        /// <summary>Samples and aligns the source playback clock with this frame's input cutoff.</summary>
        /// <param name="elapsedSeconds">Monotonic time provided by the player loop.</param>
        /// <param name="fallbackTime">Chart time before the device is ready.</param>
        /// <param name="frameInputTicks">Clock timestamp paired with the elapsed time.</param>
        /// <param name="inputCutoffTicks">Last input timestamp in the current frame.</param>
        /// <returns>Whether the music supplied an audible position.</returns>
        private bool SampleMusicClock(double elapsedSeconds, float fallbackTime, long frameInputTicks, long inputCutoffTicks)
        {
            var playbackSpeed = PlaybackSpeed;
            var latency = AudioManager.GetOutputLatencySeconds();
            var heardSampleBefore = InputClock.Now;
            var heardSourceSeconds = 0d;
            var hasHeardPosition = (_hasPreRollMusic || _musicPlaybackStartedAt.HasValue) &&
                                   _audioSample!.TryGetHeardPosition(out heardSourceSeconds);
            var heardSampleAfter = InputClock.Now;
            var heardOutputSeconds = hasHeardPosition ? heardSourceSeconds / playbackSpeed : 0;
            if (hasHeardPosition && frameInputTicks > 0)
            {
                // Output seconds advance at approximately wall-clock rate during playback.
                var heardSampleTicks = heardSampleBefore + (heardSampleAfter - heardSampleBefore) / 2;
                heardOutputSeconds = GameplayChart.AlignHeardPosition(
                    heardOutputSeconds, heardSampleTicks, frameInputTicks, _hasPreRollMusic);
            }

            if (!_hasPreRollMusic && _audioSample is (BassAudioSample or BassSimpleAudioSample))
            {
                _thisFrameSec = (float)_gameClock.TickFromPlaybackStart(elapsedSeconds, fallbackTime,
                    _audioTrackStartAt, _musicPlaybackStartedAt, hasHeardPosition ? heardOutputSeconds : null);
            }
            else
            {
                _thisFrameSec = (float)_gameClock.TickFromReference(elapsedSeconds, fallbackTime,
                    hasHeardPosition ? heardOutputSeconds : null, _hasPreRollMusic, _thisFrameSec);
            }

#if !GODOT
            _musicTimeMap.Update(frameInputTicks, _thisFrameSec, MajTimeline.FrameCount, inputCutoffTicks);
#endif
            float audioDifference;
            if (hasHeardPosition && _gameClock.IsInitialized)
            {
                audioDifference = (float)(heardOutputSeconds - _thisFrameSec);
            }
            else
            {
                audioDifference = (float)_audioSample!.CurrentSec - (_thisFrameSec * playbackSpeed);
            }
#if GODOT
            UpdateHostDiagnostics(audioDifference, (float)latency, _thisFrameSec);
#else
            var videoDifference = (float)_bgManager.CurrentSec - (_thisFrameSec * playbackSpeed);
            var ratePpm = (float)((_gameClock.Rate - 1) * 1_000_000);
            UpdateDiagnosticText(audioDifference, videoDifference, (float)latency, ratePpm, Time.unscaledDeltaTime);
#endif
#if UNITY_ANDROID || UNITY_EDITOR || GODOT_ANDROID || (GODOT && DEBUG)
            if (_syncTrace is not null && (_hasPreRollMusic || _musicPlaybackStartedAt.HasValue))
            {
                var outputPosition = hasHeardPosition ? heardOutputSeconds : double.NaN;
                var sourcePosition = hasHeardPosition ? heardSourceSeconds : double.NaN;
                var report = _syncTrace.Sample(_gameClock, elapsedSeconds, outputPosition, sourcePosition,
                    heardSampleBefore, heardSampleAfter, _audioSample!, _noteAudioManager.AnswerTrack);
                if (report is not null)
                {
                    MajDebug.LogDebug("Audio", report);
                }
            }
#endif
            return hasHeardPosition;
        }

        /// <summary>Updates the smoothed audio/video synchronization text at a fixed, readable rate.</summary>
        /// <param name="audioDifference">The heard audio position minus the game time, in seconds.</param>
        /// <param name="videoDifference">The video position minus the game time, in seconds.</param>
        /// <param name="latency">The output latency reported by the audio backend, in seconds.</param>
        /// <param name="ratePpm">The clock rate deviation from the system clock, in parts per million.</param>
        /// <param name="deltaTime">The frame time in seconds.</param>
        private void UpdateDiagnosticText(float audioDifference, float videoDifference, float latency, float ratePpm, float deltaTime)
        {
            if (!_hasDiagnosticValues)
            {
                _displayedAudioDifference = audioDifference;
                _displayedVideoDifference = videoDifference;
                _displayedLatency = latency;
                _displayedRatePpm = ratePpm;
                _hasDiagnosticValues = true;
                _diagnosticTextTimer = DIAGNOSTIC_TEXT_INTERVAL_SEC;
            }
            else if (deltaTime > 0f)
            {
                // Frame-rate independent exponential smoothing keeps the last digits readable without hiding the trend.
                var blend = 1f - MathF.Exp(-deltaTime / DIAGNOSTIC_SMOOTHING_SEC);
                _displayedAudioDifference += (audioDifference - _displayedAudioDifference) * blend;
                _displayedVideoDifference += (videoDifference - _displayedVideoDifference) * blend;
                _displayedLatency += (latency - _displayedLatency) * blend;
                _displayedRatePpm += (ratePpm - _displayedRatePpm) * blend;
            }

            _diagnosticTextTimer += deltaTime;
            if (_diagnosticTextTimer < DIAGNOSTIC_TEXT_INTERVAL_SEC)
            {
                return;
            }
            _diagnosticTextTimer %= DIAGNOSTIC_TEXT_INTERVAL_SEC;

            if (_errText is null)
            {
                return;
            }

            var sb = ZString.CreateStringBuilder(true);
            try
            {
                ERROR_TEXT_FORMAT.FormatTo(ref sb, _displayedAudioDifference, _displayedVideoDifference, _displayedLatency, _displayedRatePpm);
                var a = sb.AsArraySegment();
                _errText.SetCharArray(a.Array, a.Offset, a.Count);
            }
            finally
            {
                sb.Dispose();
            }
        }

        #endregion

        /// <summary>Captures the current chart and stores its result in the original play queue.</summary>
        /// <param name="playEffect">Whether a combo award may play before leaving this chart.</param>
        /// <returns>The score and judgment record for this stage.</returns>
        private GameResult CalculateScore(bool playEffect = true)
        {
#if GODOT
            _host.ValidateJudgments();
#else
            var accStats = _objectCounter.AccurateStats;
            print("GameResult: " + accStats.Achievement_A);
#endif
            var result = _objectCounter.GetPlayRecord(_songDetail, _listConfig.SelectedDiff);
            _gameInfo.RecordResult(result);

            if (!playEffect)
            {
                return result;
            }
#if GODOT
            _host.PlayComboEffect(result);
#else
            PlayComboEffect(result);
#endif
            return result;
        }

#if !GODOT
        #region GameEnding

        private void PlayComboEffect(GameResult result)
        {
            switch (result.ComboState)
            {
                case ComboState.APPlus:
                    _allPerfectAnimation.SetActive(true);
                    MajInstances.AudioManager.PlaySFX("all_perfect_plus.wav");
                    MajInstances.AudioManager.PlaySFX("bgm_explosion.mp3");
                    CabinetLed.SetAllLightSineFunc(Color.yellow, 2000);
                    break;
                case ComboState.AP:
                    _allPerfectAnimation.SetActive(true);
                    MajInstances.AudioManager.PlaySFX("all_perfect.wav");
                    MajInstances.AudioManager.PlaySFX("bgm_explosion.mp3");
                    CabinetLed.SetAllLightSineFunc(Color.red, 2000);
                    break;
                case ComboState.FCPlus:
                    _fullComboAnimation.SetActive(true);
                    MajInstances.AudioManager.PlaySFX("full_combo_plus.wav");
                    MajInstances.AudioManager.PlaySFX("bgm_explosion.mp3");
                    CabinetLed.SetAllLightSineFunc(Color.green, 2000);
                    break;
                case ComboState.FC:
                    _fullComboAnimation.SetActive(true);
                    MajInstances.AudioManager.PlaySFX("full_combo.wav");
                    MajInstances.AudioManager.PlaySFX("bgm_explosion.mp3");
                    CabinetLed.SetAllLightSineFunc(Color.green, 2000);
                    break;
            }
        }
        private void PlayGameOverEffect()
        {
            if (_gameOverAnimation is null)
            {
                return;
            }

            _gameOverAnimation.SetActive(true);
            MajInstances.AudioManager.PlaySFX("GameOver.wav");
        }
        private async UniTaskVoid NextRound4Practice(int delayMiliseconds = 100)
        {
            if (State == GamePlayStatus.Ended)
            {
                return;
            }

            State = GamePlayStatus.Ended;

            await UniTask.Delay(delayMiliseconds);
            ClearAllResources();
            var remainingSeconds = 1f;
            var originVol = _trackVolume;
            _audioSample!.Volume = 0;
            while (remainingSeconds > 0)
            {
                _audioSample.Volume = remainingSeconds / 1f * originVol;

                await UniTask.Yield();
                remainingSeconds -= Time.deltaTime;
            }
            _audioSample.Volume = 0;
            _audioSample.Pause();
            _noteAudioManager.PauseAnswerTrack();

            await UniTask.Delay(200);
            if (_gameInfo.NextRound())
            {
                MajInstances.SceneSwitcher.SwitchScene("Game", false);
            }
            else
            {
                MajInstances.SceneSwitcher.SwitchScene("Result");
            }
        }
        /// <summary>Stops the current run and reloads the gameplay scene after recording has finished.</summary>
        /// <returns>The asynchronous gameplay restart.</returns>
        internal async UniTaskVoid FastRetry()
        {
            if (State == GamePlayStatus.Ended)
            {
                return;
            }
            await MajInstances.SceneSwitcher.FadeInAsync();
            State = GamePlayStatus.Ended;
            _sceneSwitcher.SetLoadingText($"{"MAJTEXT_WAITING_FOR_RECORDER".i18n()}...");
            var wait4Recorder = Recording.Recorder.StopRecordAsync();
            while (!wait4Recorder.IsCompleted)
            {
                await UniTask.Yield();
            }
            _sceneSwitcher.SetLoadingText(string.Empty);
            await UniTask.Delay(400);
            ClearAllResources();
            MajInstances.SceneSwitcher.SwitchScene("Game", false);
        }

        public void GameOver()
        {
            if (State == GamePlayStatus.Ended)
            {
                return;
            }

            CalculateScore(playEffect: false);
            _cts.Cancel();
            StopPlayback();
            PlayGameOverEffect();
            EndGame(5000, targetScene: "TotalResult").Forget();
        }

        /// <summary>Skips the current track or returns to the current practice selection.</summary>
        /// <param name="quickReturn">Whether practice mode uses the shorter return transition.</param>
        /// <returns>The asynchronous transition to the song list or practice selection.</returns>
        internal UniTaskVoid SkipTrack(bool quickReturn = false)
        {
            if (State == GamePlayStatus.Ended)
            {
                return default;
            }
            if (!IsPracticeMode)
            {
                return TrackSkipTo();
            }

            var info = _gameInfo.CreatePractice(_gameInfo.TimeRange);
            Majdata<GameInfo>.Instance = info;
            if (quickReturn)
            {
                return ReturnTo("Practice");
            }
            return TrackSkipTo("Practice", 2000);
        }

        /// <summary>Opens practice selection around the current playback time and stops the current run.</summary>
        internal void FastPractice()
        {
            if (State == GamePlayStatus.Ended)
            {
                return;
            }

            if (_audioSample is null)
            {
                return;
            }

            var range = GetFastPracticeRange(ThisFrameSec, PlaybackSpeed, _audioSample.Length.TotalSeconds);
            var info = _gameInfo.CreatePractice(range);
            Majdata<GameInfo>.Instance = info;

            State = GamePlayStatus.Ended;
            _cts.Cancel();
            StopPlayback();
            ExitToScene("Practice", 0).Forget();
        }

        /// <summary>Gets the practice window around the current position in the original audio track.</summary>
        /// <param name="gameTime">Elapsed seconds on the speed-adjusted gameplay clock.</param>
        /// <param name="playbackSpeed">The ratio of source seconds to gameplay seconds.</param>
        /// <param name="trackLength">The duration of the original audio in seconds.</param>
        /// <returns>The source-time interval from five seconds before to ten seconds after the position, bounded by the track.</returns>
        internal static Range<double> GetFastPracticeRange(double gameTime, double playbackSpeed, double trackLength)
        {
            return GameplayChart.GetFastPracticeRange(gameTime, playbackSpeed, trackLength);
        }

        private async UniTaskVoid ReturnTo(string sceneName = "List")
        {
            State = GamePlayStatus.Ended;
            StopPlayback();
            await ExitToScene(sceneName, 500, false);
        }
        private async UniTaskVoid TrackSkipTo(string sceneName = "List", int delayMiliseconds = 0)
        {
            if (State == GamePlayStatus.Ended)
            {
                return;
            }

            State = GamePlayStatus.Ended;
            _cts.Cancel();
            StopPlayback();
            await ExitToScene(sceneName, delayMiliseconds);
        }
        private async UniTaskVoid EnforceTrackSkipTo(string sceneName = "List")
        {
            if (State == GamePlayStatus.Ended)
            {
                return;
            }

            State = GamePlayStatus.Ended;
            _cts.Cancel();
            StopPlayback();
            PlayGameOverEffect();
            await ExitToScene(sceneName, 5000, true);
        }
        private async UniTaskVoid EnforceFastRetry()
        {
            if (State == GamePlayStatus.Ended)
            {
                return;
            }

            State = GamePlayStatus.Ended;
            _cts.Cancel();
            StopPlayback();
            PlayGameOverEffect();
            await UniTask.Delay(5000);
            MajInstances.SceneSwitcher.FadeIn();
            await UniTask.Delay(400);
            ClearAllResources();
            MajInstances.SceneSwitcher.SwitchScene("Game", false);
        }
        public async UniTaskVoid EndGame(int delayMiliseconds = 100, string targetScene = "Result")
        {
            if (State == GamePlayStatus.Ended)
            {
                return;
            }
            State = GamePlayStatus.Ended;

            await UniTask.Delay(delayMiliseconds);
            await MajInstances.SceneSwitcher.FadeInAsync();
            ClearAllResources();
            await UniTask.DelayFrame(5);

            MajInstances.SceneSwitcher.SwitchScene(targetScene);
        }
        private async UniTask ExitToScene(string sceneName, int delayMiliseconds = 0, bool delayBeforeFade = false)
        {
            var sceneSwitcher = MajInstances.SceneSwitcher;
            if (delayBeforeFade && delayMiliseconds > 0)
            {
                await UniTask.Delay(delayMiliseconds);
            }
            await sceneSwitcher.FadeInAsync();
            if (!delayBeforeFade && delayMiliseconds > 0)
            {
                await UniTask.Delay(delayMiliseconds);
            }
            ClearAllResources();
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);

            var wait4Recorder = Recording.Recorder.StopRecordAsync();
            while (!wait4Recorder.IsCompleted)
            {
                _sceneSwitcher.SetLoadingText($"{"MAJTEXT_WAITING_FOR_RECORDER".i18n()}...");
                await UniTask.Yield();
            }
            _sceneSwitcher.SetLoadingText(string.Empty);
            sceneSwitcher.SwitchScene(sceneName, false);
        }

        #endregion

        #region Events

        #endregion

        #region Clean Up
        /// <summary>Stops the music and the answer track immediately, before an exit transition starts.</summary>
        private void StopPlayback()
        {
            _audioSample?.Stop();
            if (_noteAudioManager != null)
            {
                _noteAudioManager.Clear();
            }
        }
        private void DisposeAudioTrack()
        {
            if (_noteAudioManager != null)
            {
                _noteAudioManager.Clear();
            }
            var audioSample = _audioSample;
            _audioSample = null;
            if (audioSample is PreRollAudioSample preRoll)
            {
                preRoll.Dispose();
            }
            else
            {
                audioSample?.Stop();
            }
        }
        private void ClearAllResources()
        {
            if (_noteAudioManager != null)
            {
                _noteAudioManager.Clear();
            }
            StopAllCoroutines();

            _cts.Cancel();

            InputManager.ClearAllSubscriber();
            MajInstances.SceneSwitcher.SetLoadingText(string.Empty, Color.white);
            MajInstances.GameManager.EnableGC();
            Majdata<GamePlayManager>.Free();
            Majdata<INoteController>.Free();
            Majdata<INoteTimeProvider>.Free();
        }

        private void OnDestroy()
        {
            try
            {
                MajDebug.LogInfo("GPManagerDestroy");
                //we dont StopRecordAsync at here because we want the result screen as well
                DisposeAudioTrack();
                ClearAllResources();
            }
            finally
            {
                Cursor.visible = true;
                InputManager.UseOuterTouchAsSensor = false;
                InputManager.UseGameplayTouchEnhancementFeatures = false;
                InputManager.Override_TouchSimulationRadius = 0.1f;
                InputManager.Override_TouchAAreaExtraRadius = 0f;
                InputManager.Override_TouchBAreaExtraRadius = 0f;
                InputManager.Override_TouchCAreaExtraRadius = 0f;
                InputManager.Override_TouchDAreaExtraRadius = 0f;
                InputManager.Override_TouchEAreaExtraRadius = 0f;

                MajInstances.BackgroundVideo.Show();
            }
        }
        #endregion
#endif
    }
}
