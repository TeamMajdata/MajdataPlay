using Cysharp.Threading.Tasks;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using MajdataPlay.Scenes.Test;
#else
using LitMotion;
using LitMotion.Extensions;
#endif
using MajdataPlay.Settings;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Utils;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
#if !GODOT
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#endif
using MajdataPlay.Diagnostics;
#nullable enable
namespace MajdataPlay.Scenes.Title
{
#if GODOT
    /// <summary>Shares the Unity title scan, object index and cabinet commands with Godot.</summary>
    internal sealed class TitleManager : IUiInputRoot
#else
    public class TitleManager : MonoBehaviour, IUiInputRoot
#endif
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.Title;

        /// <summary>Whether the title is ready to accept releases.</summary>
        private bool _acceptInput;

#if GODOT
        /// <summary>Original loading message rectangle.</summary>
        private readonly SceneText _echoText;

        /// <summary>Whether the original title initialization has completed.</summary>
        private bool _flag;

        /// <summary>Connects the original manager to the exported text component.</summary>
        /// <param name="label">Echo text in the Title scene.</param>
        internal TitleManager(Label label)
        {
            _echoText = new SceneText(label);
        }
#else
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

#endif
        const float XXLB_ENTRANCE_DURATION_SEC = 80f / 60f;
#if !GODOT
        const float XXLB_START_OFFSET_X = -540f;
#endif
        const float MAJDATA_PLAY_START_OFFSET_X = 540f;
        const float RIBBON_REVEAL_DELAY_SEC = XXLB_ENTRANCE_DURATION_SEC;
        const float RIBBON_REVEAL_DURATION_SEC = 27f / 60f;
        const float ECHO_BACKGROUND_DELAY_SEC = 102f / 60f;
        const float ECHO_BACKGROUND_DURATION_SEC = 23f / 60f;
        const float ECHO_TEXT_DELAY_SEC = 122f / 60f;
        const float ECHO_TEXT_FADE_DURATION_SEC = 20f / 60f;
        const float LOADING_ROTATION_DURATION_SEC = 3f;

#if GODOT
        /// <summary>Plays the logo, ribbon and status transitions from the authored title sequence.</summary>
        /// <param name="root">Converted main display with the original anchored rectangles.</param>
        internal static void PlayEntrance(Control root)
        {
            var logo = root.GetNode<TextureRect>("MajdataPlay");
            var ribbon = root.GetNode<TextureRect>("Ribbon");
            var panel = root.GetNode<Control>("Title echo bg");
            var echo = panel.GetNode<Label>("Echo");
            var indicator = panel.GetNode<Control>("LoadingPrefab");
            var start = logo.Position.X + MAJDATA_PLAY_START_OFFSET_X;
            var target = logo.Position.X;
            var width = panel.Size.X;
            var center = panel.Position.X + width * panel.PivotOffsetRatio.X;
            var fill = new ShaderMaterial { Shader = GD.Load<Shader>("res://Runtime/ImageFill.gdshader") };
            fill.SetShaderParameter("amount", 0f);
            ribbon.Material = fill;
            logo.Position = new Vector2(start, logo.Position.Y);
            logo.SelfModulate = new Color(1, 1, 1, 0);
            indicator.Modulate = new Color(1, 1, 1, 0);
            echo.Modulate = new Color(1, 1, 1, 0);
            panel.Modulate = new Color(1, 1, 1, 0);

            var sequence = root.CreateTween().SetParallel();
            sequence.TweenProperty(logo, "position:x", target, XXLB_ENTRANCE_DURATION_SEC)
                .SetTrans(Tween.TransitionType.Quart).SetEase(Tween.EaseType.Out);
            sequence.TweenProperty(logo, "self_modulate", Colors.White, XXLB_ENTRANCE_DURATION_SEC)
                .SetTrans(Tween.TransitionType.Quart).SetEase(Tween.EaseType.Out);
            sequence.TweenMethod(Callable.From<float>(amount => fill.SetShaderParameter("amount", amount)),
                    0f, 1f, RIBBON_REVEAL_DURATION_SEC)
                .SetDelay(RIBBON_REVEAL_DELAY_SEC).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
            sequence.TweenMethod(Callable.From<float>(value =>
            {
                panel.Modulate = Colors.White;
                panel.Size = new Vector2(value, panel.Size.Y);
                panel.Position = new Vector2(center - panel.Size.X * panel.PivotOffsetRatio.X, panel.Position.Y);
            }), 0f, width, ECHO_BACKGROUND_DURATION_SEC)
                .SetDelay(ECHO_BACKGROUND_DELAY_SEC).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
            sequence.TweenProperty(echo, "modulate:a", 1f, ECHO_TEXT_FADE_DURATION_SEC)
                .SetDelay(ECHO_TEXT_DELAY_SEC).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
            sequence.Chain().TweenCallback(Callable.From(() =>
            {
                if (indicator.Visible)
                {
                    indicator.Modulate = Colors.White;
                    indicator.CreateTween().SetLoops().TweenProperty(indicator, "rotation", Mathf.Tau, LOADING_ROTATION_DURATION_SEC)
                        .From(0f).SetTrans(Tween.TransitionType.Linear);
                }
            }));
        }

        /// <summary>Loads the title data in the original order, using the skin task owned by Init.</summary>
        /// <param name="token">Cancelled when the title is removed from the scene tree.</param>
        /// <returns>The task observed by the exported title scene.</returns>
        /// <exception cref="OperationCanceledException">The title scene has closed.</exception>
        internal async Task InitializeAsync(CancellationToken token)
        {
            var session = PlayerSession.Instance;
            _echoText.text = session.Text("MAJTEXT_LOADING_SCORE_STORAGE") + "...";
            await ScoreManager.InitAsync().AsTask();
            token.ThrowIfCancellationRequested();
            await ChartSettingStorage.InitAsync();
            await Task.Delay(2000, token);
            _echoText.text = session.Text("MAJTEXT_LOADING_SKIN") + "...";
            await session.LoadingSkin;
            token.ThrowIfCancellationRequested();
            _echoText.text = session.Text("MAJTEXT_SCANNING_CHARTS") + "...";
            await InitializeSongStorageAsync(token);
            token.ThrowIfCancellationRequested();
            session.RestoreCatalog();
            _acceptInput = true;
            _flag = true;
        }

        /// <summary>Forwards an unhandled desktop key or pointing device release to the title actions.</summary>
        /// <param name="service">Whether this release came from the test button.</param>
        internal void Release(bool service)
        {
            if (!_acceptInput || !UiInputRouter.IsCurrentRoot(this))
            {
                return;
            }
            if (service)
            {
                EnterTestMode();
            }
            else
            {
                NextScene();
            }
        }
#else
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
            // Releases are read directly from the frame, with no pending actions.
        }

#if !GODOT
        void Awake()
        {
            Majdata<TitleManager>.Instance = this;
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
                            _acceptInput = true;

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

#endif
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

#if !GODOT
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

#endif
        /// <summary>Processes releases in device order, stopping at the first transition.</summary>
        /// <param name="context">The active input dispatch.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            var frame = context.Frame;
            if (!_acceptInput || !frame.IsValid)
            {
                return;
            }
            for (var i = 0; i < UiInputSource.ButtonCount; i++)
            {
                var button = (ButtonZone)i;
                if (!frame.GetState(button).ReleasedThisFrame)
                {
                    continue;
                }
                if (button != ButtonZone.Test)
                {
                    NextScene();
                    return;
                }
                if (_flag)
                {
                    EnterTestMode();
                    return;
                }
            }
#if UNITY_ANDROID || UNITY_IOS || GODOT_ANDROID || GODOT_IOS
            for (var i = 0; i < UiInputSource.SensorCount; i++)
            {
                if (frame.GetState((SensorArea)i).ReleasedThisFrame)
                {
                    NextScene();
                    return;
                }
            }
#else
            if (frame.GetState(SensorArea.A8).ReleasedThisFrame)
            {
                MajInstances.AudioManager.OpenAsioPannel();
            }
            if (frame.GetState(SensorArea.E4).ReleasedThisFrame)
            {
                NextScene();
            }
#endif
        }

        void EnterTestMode()
        {
            _acceptInput = false;
            _flag = false;
            MajInstances.AudioManager.StopSFX("bgm_title.mp3");
#if GODOT
            IOListener.NextScene = nameof(MajScenes.List);
#else
            MajInstances.AudioManager.StopSFX("MajdataPlay.wav");
#endif
            MajInstances.SceneSwitcher.SwitchScene(nameof(MajScenes.Test));
        }
        void NextScene()
        {
            _acceptInput = false;
            _flag = false;
            MajInstances.AudioManager.StopSFX("bgm_title.mp3");
#if GODOT
            // The port retains an explicit guest step even without a configured endpoint.
            MajInstances.SceneSwitcher.SwitchScene("Login", false);
#else
            MajInstances.AudioManager.StopSFX("MajdataPlay.wav");
            if (MajEnv.SystemSettings.Network.Online.Enable)
            {
                MajInstances.SceneSwitcher.SwitchScene("Login", false);
            }
            else
            {
                MajInstances.SceneSwitcher.SwitchScene("List", false);
            }
#endif
        }

#if !GODOT
        void OnDestroy()
        {
            if (ReferenceEquals(Majdata<TitleManager>.Instance, this))
            {
                Majdata<TitleManager>.Free();
            }
            _acceptInput = false;
            _titleEntranceMotions.Cancel();
            _loadingRotationMotion.TryCancel();
        }
#endif
    }
}
