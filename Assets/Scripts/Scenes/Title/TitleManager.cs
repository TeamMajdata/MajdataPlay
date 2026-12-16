using Cysharp.Threading.Tasks;
using LitMotion;
using LitMotion.Extensions;
using MajdataPlay.Settings;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Utils;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using MajdataPlay.Diagnostics;
#nullable enable
namespace MajdataPlay.Scenes.Title
{
    public class TitleManager : MonoBehaviour
    {
        /// <summary>Gets the enabled manager instance that receives the current scene's input frames.</summary>
        internal static TitleManager? Active { get; private set; }

        /// <summary>One recorded any-area release, in callback arrival order.</summary>
        private struct PendingAreaEvent
        {
            /// <summary>Gets or sets whether the event came from a button.</summary>
            public bool IsButton { get; set; }

            /// <summary>Gets or sets the button zone of a button event.</summary>
            public ButtonZone Zone { get; set; }

            /// <summary>Gets or sets the sensor area of a sensor event.</summary>
            public SensorArea Area { get; set; }
        }

        /// <summary>The recorded releases of the current input frame.</summary>
        private readonly PendingAreaEvent[] _pendingAreaEvents = new PendingAreaEvent[64];

        /// <summary>The number of recorded releases.</summary>
        private int _pendingAreaEventCount;

        /// <summary>The timeline frame of the recorded releases.</summary>
        private ulong _pendingAreaEventFrame;

        /// <summary>The input generation of the recorded releases.</summary>
        private uint _pendingAreaEventGeneration;

        /// <summary>Whether any-area input is currently subscribed.</summary>
        private bool _isInputBound;

        [SerializeField]
        RectTransform _xxlbRect = null!;

        [SerializeField]
        Image _xxlbImage = null!;

        [SerializeField]
        RectTransform _majdataPlayRect = null!;

        [SerializeField]
        Image _majdataPlayImage = null!;

        [SerializeField]
        Image _ribbonImage = null!;

        [SerializeField]
        RectTransform _echoBackground = null!;

        [SerializeField]
        TextMeshProUGUI _echoText = null!;

        [SerializeField]
        RectTransform _loadingIndicator = null!;

        bool _flag = false;

        readonly CompositeMotionHandle _titleEntranceMotions = new(5);
        MotionHandle _loadingRotationMotion;
        float _xxlbTargetX;
        float _majdataPlayTargetX;
        float _echoBackgroundTargetWidth;
        bool _isInitializationDone;

        const float XXLB_ENTRANCE_DURATION_SEC = 80f / 60f;
        const float XXLB_START_OFFSET_X = -540f;
        const float MAJDATA_PLAY_START_OFFSET_X = 540f;
        const float RIBBON_REVEAL_DELAY_SEC = XXLB_ENTRANCE_DURATION_SEC;
        const float RIBBON_REVEAL_DURATION_SEC = 27f / 60f;
        const float ECHO_BACKGROUND_DELAY_SEC = 102f / 60f;
        const float ECHO_BACKGROUND_DURATION_SEC = 23f / 60f;
        const float ECHO_TEXT_DELAY_SEC = 122f / 60f;
        const float ECHO_TEXT_FADE_DURATION_SEC = 20f / 60f;
        const float LOADING_ROTATION_DURATION_SEC = 3f;

        /// <summary>Registers this manager as the receiver for the Title scene.</summary>
        void OnEnable()
        {
            Active = this;
        }

        /// <summary>Unregisters this manager and drops input recorded for a disabled timer.</summary>
        void OnDisable()
        {
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }
            _pendingAreaEventCount = 0;
        }

        void Awake()
        {
            _xxlbTargetX = _xxlbRect.anchoredPosition.x;
            _majdataPlayTargetX = _majdataPlayRect.anchoredPosition.x;
            _echoBackgroundTargetWidth = _echoBackground.sizeDelta.x;
            PrepareTitleEntrance();
        }

        void Start()
        {
            PlayTitleEntranceAnimation();
            InitAsync().Forget();
            CabinetLed.SetAllLight(Color.white);
            if (InputManager.IsTouchPanelConnected)
            {
                Destroy(GameObject.Find("EventSystem"));
            }
        }
        /// <summary>Initializes title services and song collections within the component's lifetime.</summary>
        /// <returns>A player-loop initialization operation.</returns>
        async UniTaskVoid InitAsync()
        {
            var cancellationToken = destroyCancellationToken;
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, cancellationToken);
            MajInstances.AudioManager.PlaySFX("MajdataPlay.wav");
            MajInstances.AudioManager.PlaySFX("bgm_title.mp3");

            _echoText.text = $"{"MAJTEXT_LOADING_SCORE_STORAGE".i18n()}...";
            await UniTask.DelayFrame(9, cancellationToken: cancellationToken);
            var task1 = ScoreManager.InitAsync().AsValueTask();
            while (!task1.IsCompleted)
            {
                await UniTask.Yield(cancellationToken);
            }

            task1 = ChartSettingStorage.InitAsync();

            while (!task1.IsCompleted)
            {
                await UniTask.Yield(cancellationToken);
            }
            await UniTask.Delay(2000, cancellationToken: cancellationToken);
            _echoText.text = $"{"MAJTEXT_LOADING_SKIN".i18n()}...";
            var task2 = MajInstances.SkinManager.InitAsync();
            while (!task2.IsCompleted)
            {
                await UniTask.Yield(cancellationToken);
            }

            _echoText.text = $"{"MAJTEXT_SCANNING_CHARTS".i18n()}...";
            var task3 = InitializeSongStorageAsync(cancellationToken);
            try
            {
                while (true)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);

                    if (task3.IsCompleted)
                    {
                        if (task3.IsCanceled)
                        {
                            return;
                        }
                        else if (task3.IsFaulted)
                        {
                            _echoText.text = "MAJTEXT_ERR_SCAN_CHARTS_FAILED".i18n();
                            MajDebug.LogException(task3.Exception);
                        }
                        else
                        {
                            _echoText.text = "MAJTEXT_PRESS_ANY_KEY".i18n();
                            _isInputBound = true;
                            _pendingAreaEventCount = 0;
                            InputManager.BindAnyArea(OnAreaClick);

                            var list = new string[] { "game_init.wav", "game_init_2.wav", "game_init_3.wav" };
                            MajInstances.AudioManager.PlaySFX(list[UnityEngine.Random.Range(0, list.Length)]);

                        }
                        break;
                    }
                }
                FinishLoadingAnimation();
            }
            finally
            {
                _flag = true;
            }
        }

        /// <summary>Initializes song storage, refreshes local and online collections, and restores the saved selection.</summary>
        /// <param name="cancellationToken">Cancels initialization and refreshes when the title component is destroyed.</param>
        /// <returns>A task that completes after the song library and selection are ready.</returns>
        /// <exception cref="OperationCanceledException">The title component was destroyed before initialization completed.</exception>
        async Task InitializeSongStorageAsync(CancellationToken cancellationToken)
        {
            var progress = new Progress<string>();
            progress.ProgressChanged += (o, e) =>
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    _echoText.text = e;
                }
            };
            await Task.Delay(3000, cancellationToken);
            await ScanObjectStoreAsync(cancellationToken);
            await SongStorage.InitAsync(cancellationToken);
            await SongStorage.RefreshLocal(progress, cancellationToken);
            await ScoreManager.MigrateLegacyScoresAsync(
                SongStorage.Collections.SelectMany(collection => collection.GetOriginSnapshot()).Where(song => !song.IsOnline),
                cancellationToken);
        }

        /// <summary>Indexes the stored online objects, so cached charts can be listed offline, and deletes the objects nothing references any more.</summary>
        /// <param name="cancellationToken">Cancels the scan when the title component is destroyed.</param>
        /// <returns>A task that completes after the scan; a failed scan is logged, and objects are then looked up on demand.</returns>
        /// <exception cref="OperationCanceledException">The title component was destroyed before the scan completed.</exception>
        static async Task ScanObjectStoreAsync(CancellationToken cancellationToken)
        {
            try
            {
                // Every component keeping objects must be ready before the scan, which keeps only the objects they reference.
                await OnlineChartCache.Shared.InitializeAsync(cancellationToken);
                await ObjectStore.Shared.ScanAsync(cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                MajDebug.LogException(nameof(TitleManager), e);
            }
        }

        void PrepareTitleEntrance()
        {
            _titleEntranceMotions.Cancel();
            _loadingRotationMotion.TryCancel();
            SetXxlbPositionX(_xxlbTargetX + XXLB_START_OFFSET_X);
            SetGraphicAlpha(_xxlbImage, 0f);
            SetMajdataPlayPositionX(_majdataPlayTargetX + MAJDATA_PLAY_START_OFFSET_X);
            SetGraphicAlpha(_majdataPlayImage, 0f);
            _ribbonImage.type = Image.Type.Filled;
            _ribbonImage.fillMethod = Image.FillMethod.Horizontal;
            _ribbonImage.fillOrigin = (int)Image.OriginHorizontal.Left;
            _ribbonImage.fillAmount = 0f;
            SetGraphicAlpha(_ribbonImage, 1f);
            SetGraphicAlpha(_echoText, 0f);
            SetEchoBackgroundWidth(0f);
            _loadingIndicator.localEulerAngles = Vector3.zero;
            _loadingIndicator.gameObject.SetActive(false);
        }

        void PlayTitleEntranceAnimation()
        {
            LMotion.Create(0f, 1f, XXLB_ENTRANCE_DURATION_SEC)
                   .WithEase(Ease.OutQuart)
                   .Bind(progress =>
                   {
                       SetXxlbPositionX(Mathf.LerpUnclamped(
                           _xxlbTargetX + XXLB_START_OFFSET_X,
                           _xxlbTargetX,
                           progress));
                       SetGraphicAlpha(_xxlbImage, progress);
                   })
                   .AddTo(_titleEntranceMotions);

            LMotion.Create(0f, 1f, XXLB_ENTRANCE_DURATION_SEC)
                   .WithEase(Ease.OutQuart)
                   .Bind(progress =>
                   {
                       SetMajdataPlayPositionX(Mathf.LerpUnclamped(
                           _majdataPlayTargetX + MAJDATA_PLAY_START_OFFSET_X,
                           _majdataPlayTargetX,
                           progress));
                       SetGraphicAlpha(_majdataPlayImage, progress);
                   })
                   .AddTo(_titleEntranceMotions);

            LMotion.Create(0f, 1f, RIBBON_REVEAL_DURATION_SEC)
                   .WithDelay(RIBBON_REVEAL_DELAY_SEC)
                   .WithEase(Ease.InOutSine)
                   .BindToFillAmount(_ribbonImage)
                   .AddTo(_titleEntranceMotions);

            LMotion.Create(0f, _echoBackgroundTargetWidth, ECHO_BACKGROUND_DURATION_SEC)
                   .WithDelay(ECHO_BACKGROUND_DELAY_SEC)
                   .WithEase(Ease.OutBack)
                   .Bind(SetEchoBackgroundWidth)
                   .AddTo(_titleEntranceMotions);

            LMotion.Create(0f, 1f, ECHO_TEXT_FADE_DURATION_SEC)
                   .WithDelay(ECHO_TEXT_DELAY_SEC)
                   .WithEase(Ease.InOutSine)
                   .WithOnComplete(StartLoadingAnimation)
                   .Bind(alpha => SetGraphicAlpha(_echoText, alpha))
                   .AddTo(_titleEntranceMotions);
        }

        void StartLoadingAnimation()
        {
            if (_isInitializationDone)
            {
                return;
            }

            _loadingIndicator.gameObject.SetActive(true);
            _loadingRotationMotion.TryCancel();
            _loadingRotationMotion = LMotion.Create(0f, -360f, LOADING_ROTATION_DURATION_SEC)
                                            .WithEase(Ease.Linear)
                                            .WithLoops(-1)
                                            .BindToLocalEulerAnglesZ(_loadingIndicator);
        }

        void FinishLoadingAnimation()
        {
            _isInitializationDone = true;
            _loadingRotationMotion.TryCancel();
            _loadingIndicator.localEulerAngles = Vector3.zero;
            _loadingIndicator.gameObject.SetActive(false);
        }

        void SetXxlbPositionX(float x)
        {
            var position = _xxlbRect.anchoredPosition;
            position.x = x;
            _xxlbRect.anchoredPosition = position;
        }

        void SetMajdataPlayPositionX(float x)
        {
            var position = _majdataPlayRect.anchoredPosition;
            position.x = x;
            _majdataPlayRect.anchoredPosition = position;
        }

        void SetEchoBackgroundWidth(float width)
        {
            var size = _echoBackground.sizeDelta;
            size.x = width;
            _echoBackground.sizeDelta = size;
        }

        static void SetGraphicAlpha(Graphic graphic, float alpha)
        {
            var color = graphic.color;
            color.a = alpha;
            graphic.color = color;
        }

        /// <summary>Records an any-area release for the next published frame without performing business logic.</summary>
        private void OnAreaClick(object sender, InputEventArgs e)
        {
            if (!_isInputBound || e.IsDown)
            {
                return;
            }
            var frame = MajTimeline.FrameCount;
            var generation = InputManager.UiInputGeneration;
            if (_pendingAreaEventCount > 0
                && (_pendingAreaEventFrame != frame || _pendingAreaEventGeneration != generation))
            {
                _pendingAreaEventCount = 0;
            }
            if (_pendingAreaEventCount == 0)
            {
                _pendingAreaEventFrame = frame;
                _pendingAreaEventGeneration = generation;
            }
            if (_pendingAreaEventCount >= _pendingAreaEvents.Length)
            {
                return;
            }
            _pendingAreaEvents[_pendingAreaEventCount] = new PendingAreaEvent
            {
                IsButton = e.IsButton,
                Zone = e.BZone,
                Area = e.SArea
            };
            _pendingAreaEventCount++;
        }

        /// <summary>Processes the releases recorded during the published input frame in arrival order.</summary>
        /// <param name="frame">The published input frame.</param>
        internal void OnPreUpdate(in UiInputFrame frame)
        {
            if (!_isInputBound || _pendingAreaEventCount == 0 || !frame.IsValid)
            {
                return;
            }
            if (_pendingAreaEventFrame != frame.Frame || _pendingAreaEventGeneration != frame.Generation)
            {
                _pendingAreaEventCount = 0;
                return;
            }
            var count = _pendingAreaEventCount;
            _pendingAreaEventCount = 0;
            for (var i = 0; i < count; i++)
            {
                if (HandleAreaEvent(_pendingAreaEvents[i]))
                {
                    return;
                }
            }
        }

        /// <summary>Executes one recorded release, matching the original any-area callback order.</summary>
        /// <param name="areaEvent">The recorded release.</param>
        /// <returns>Whether the event started a scene transition.</returns>
        private bool HandleAreaEvent(in PendingAreaEvent areaEvent)
        {
            if (!_isInputBound)
            {
                return true;
            }
            if (areaEvent.IsButton)
            {
                if (areaEvent.Zone == ButtonZone.Test)
                {
                    if (_flag)
                    {
                        EnterTestMode();
                        return true;
                    }
                    return false;
                }
                NextScene();
                return true;
            }
#if UNITY_ANDROID || UNITY_IOS
            NextScene();
            return true;
#else
            switch (areaEvent.Area)
            {
                case SensorArea.A8:
                    MajInstances.AudioManager.OpenAsioPannel();
                    return false;
                case SensorArea.E4:
                    NextScene();
                    return true;
                default:
                    return false;
            }
#endif
        }

        void EnterTestMode()
        {
            _isInputBound = false;
            _pendingAreaEventCount = 0;
            InputManager.UnbindAnyArea(OnAreaClick);
            _flag = false;
            MajInstances.AudioManager.StopSFX("bgm_title.mp3");
            MajInstances.AudioManager.StopSFX("MajdataPlay.wav");
            MajInstances.SceneSwitcher.SwitchScene(nameof(MajScenes.Test));
        }
        void NextScene()
        {
            _isInputBound = false;
            _pendingAreaEventCount = 0;
            InputManager.UnbindAnyArea(OnAreaClick);
            _flag = false;
            MajInstances.AudioManager.StopSFX("bgm_title.mp3");
            MajInstances.AudioManager.StopSFX("MajdataPlay.wav");
            if (MajEnv.SystemSettings.Network.Online.Enable)
            {
                MajInstances.SceneSwitcher.SwitchScene("Login", false);
            }
            else
            {
                MajInstances.SceneSwitcher.SwitchScene("List", false);
            }
        }

        void OnDestroy()
        {
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }
            if (_isInputBound)
            {
                _isInputBound = false;
                _pendingAreaEventCount = 0;
                InputManager.UnbindAnyArea(OnAreaClick);
            }
            _titleEntranceMotions.Cancel();
            _loadingRotationMotion.TryCancel();
        }
    }
}
