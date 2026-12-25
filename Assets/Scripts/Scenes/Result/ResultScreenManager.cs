#if GODOT
using Cysharp.Threading.Tasks;
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.GodotPlayer;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.List;
using MajdataPlay.Scenes.Result.Components;
using MajdataPlay.Collections;
using MajdataPlay.Drawing;
using MajdataPlay.Numerics;
using SkiaSharp;
using System;
using System.Linq;
using MajdataPlay.Settings;
using MajdataPlay.Scenes.Result.Components.Indicators;
using MajdataPlay.Recording;
using System.Threading;
using System.Threading.Tasks;
using Texture = Godot.Texture2D;
#else
using MajdataPlay.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Cysharp.Threading.Tasks;
using MajdataPlay.Collections;
using System.Linq;
using System;
using SkiaSharp;
using MajdataPlay.Drawing;
using Random = UnityEngine.Random;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.List;
using MajdataPlay.Numerics;
using MajdataPlay.Settings;
using System.Threading.Tasks;
using MajdataPlay.Recording;
using MajdataPlay.Net;
using MajdataPlay.Scenes.Result.Components;
using MajdataPlay.Scenes.Result.Components.Indicators;
using UnityEngine.Serialization;
using System.Threading;
using LitMotion;
using LitMotion.Extensions;
using MajdataPlay.Diagnostics;
using MajdataPlay.Behaviours.UI;


#if UNITY_EDITOR
using System.Globalization;
using MajdataPlay.i18n;
#endif

#endif
#nullable enable
namespace MajdataPlay.Scenes.Result
{
#if GODOT
    internal sealed class ResultScreenManager : IUiInputRoot, IDisposable
    {
        /// <summary>Source favorite toggle bound to the converted results icon.</summary>
        private readonly FavoriteAdder favoriteAdder;

        /// <summary>Original feedback modal bound to its exported controls.</summary>
        private readonly SongFeedbackPanel _feedbackPanel;

        /// <summary>Converted confirmation control.</summary>
        private readonly Control _confirmBtnAnim;

        /// <summary>Round shared with the result scene.</summary>
        private readonly GameInfo _gameInfo;

        /// <summary>Host responsible for refreshing the favorite artwork.</summary>
        private readonly ResultScene _scene;

        /// <summary>Judgment colors serialized on the original result manager.</summary>
        private readonly Color critColor, perfectColor, greatColor, goodColor;

        /// <summary>Adapts Unity's serialized references and input registration to the converted scene.</summary>
        /// <param name="scene">The converted result scene and its bound controls.</param>
        internal ResultScreenManager(ResultScene scene)
        {
            _scene = scene;
            _recordSaveIndicator = scene.RecordingStatus;
            _gameInfo = PlayerSession.Instance.Round!;
            favoriteAdder = scene.Favorite;
            _feedbackPanel = scene.Feedback;
            _confirmBtnAnim = scene.Confirmation;
            _onlineInteractionSender = scene.Sender;
            UiInputRouter.Register(this, scene);
            SceneControls.Observe(_confirmBtnAnim, _actions.Advance);
            SceneControls.Bind(_confirmBtnAnim, Advance);
            SceneControls.Bind(scene.GetNode<Control>("CanvasTemplate/Main_Display/Buttons/Button5"), BackOrFavorite, onPress: true);
            SceneControls.Bind(scene.GetNode<Control>("CanvasTemplate/Main_Display/Indicators/FeedbackEntry"), OpenFeedback);
            critColor = scene.GetMeta(nameof(critColor)).AsColor();
            perfectColor = scene.GetMeta(nameof(perfectColor)).AsColor();
            greatColor = scene.GetMeta(nameof(greatColor)).AsColor();
            goodColor = scene.GetMeta(nameof(goodColor)).AsColor();
        }

        /// <summary>Converted recording notice sharing the authored result status line.</summary>
        private readonly RecordSaveIndicator _recordSaveIndicator;

        /// <summary>The original uploader attached to the converted result status.</summary>
        private readonly OnlineInteractionSender _onlineInteractionSender;

        /// <summary>Starts the original save transaction and observes the confirmation delay.</summary>
        /// <param name="result">The completed round stored in the original queue.</param>
        /// <param name="token">Cancelled when the result scene closes.</param>
        /// <returns>Completion of the original confirmation sequence.</returns>
        internal Task WaitForCompletionAsync(GameResult result, CancellationToken token)
        {
            SaveScores(result);
            return WaitForTaskAsync(token).AsTask();
        }

        /// <summary>Detaches input and the active modal before disposing the converted controls.</summary>
        public void Dispose()
        {
            _isExited = true;
            UiInputRouter.Unregister(this);
            _feedbackScope?.Dispose();
            _feedbackScope = null;
        }
#else
    public partial class ResultScreenManager : MajBehaviour, IUiInputRoot
    {
#endif
        /// <summary>Formats the result timing average using the player's offset unit.</summary>
        /// <param name="diffs">Hit time differences in milliseconds from the original result.</param>
        /// <returns>The signed average in seconds or frames, including its unit.</returns>
        internal static string FormatAverage(ReadOnlyMemory<float> diffs)
        {
            if (MajEnv.UserSettings.Judge.OffsetUnit == OffsetUnitOption.Second)
            {
                if (diffs.IsEmpty)
                {
                    return $"0.000s";
                }
                else
                {
                    return $"{diffs.ToArray().Average() / 1000f:F3}s";
                }
            }
            else
            {
                if (diffs.IsEmpty)
                {
                    return $"0.0f";
                }
                else
                {
                    return $"{diffs.ToArray().Average() / MajEnv.FRAME_LENGTH_MSEC:F1}f";
                }
            }
        }

        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.Result;

        /// <summary>Input actions owned by this view.</summary>
        private readonly ResultInputActions _actions = new();

#if !GODOT
        public bool IsDebug;
        public TextMeshProUGUI title;
        public TextMeshProUGUI artist;
        public TextMeshProUGUI designer;
        public TextMeshProUGUI level;

        public TextMeshProUGUI accDX;
        public TextMeshProUGUI accHistory;
        public TextMeshProUGUI rank;

        public TextMeshProUGUI criticalCount;
        public TextMeshProUGUI perfectCount;
        public TextMeshProUGUI greatCount;
        public TextMeshProUGUI goodCount;
        public TextMeshProUGUI missCount;
        public TextMeshProUGUI criticalLabel;
        public TextMeshProUGUI perfectLabel;
        public TextMeshProUGUI greatLabel;
        public TextMeshProUGUI goodLabel;
        public TextMeshProUGUI missLabel;

        public TextMeshProUGUI fastCount;
        public TextMeshProUGUI lateCount;
        public TextMeshProUGUI avgJudgeTime;

        public TextMeshProUGUI omg;
        public ResultsSubDisplayManager subMonitorManager;
        public Color critColor;
        public Color perfectColor;
        public Color greatColor;
        public Color goodColor;


        public TextMeshProUGUI clearText;
        public GameObject xxlb;

        public UserInfoDisplayer userInfoDisplayer;

        public Image coverImg;

        public RawImage _noteJudgeDiffGraph;

        public FavoriteAdder favoriteAdder;

        [SerializeField]
        [FormerlySerializedAs("levelCircleDisplayer")]
        private Image _levelCircleDisplayer;

        [SerializeField]
        [FormerlySerializedAs("levelBGDisplayer")]
        private Image _levelBGDisplayer;

        [SerializeField]
        [FormerlySerializedAs("dxScoreDisplayer")]
        private DXScoreDisplayer _dxScoreDisplayer;

        [SerializeField]
        [FormerlySerializedAs("onlineInteractionSender")]
        private OnlineInteractionSender _onlineInteractionSender;

        /// <summary>Recording status in the result screen's rotating indicator line.</summary>
        [SerializeField]
        [FormerlySerializedAs("RecordSaveIndicator")]
        private RecordSaveIndicator _recordSaveIndicator = null!;

        [SerializeField]
        private SongFeedbackPanel _feedbackPanel;

        /// <summary>Animates the shared continue and submit button on the result screen.</summary>
        [SerializeField]
        [FormerlySerializedAs("ConfirmButtonAnimation")]
        private ButtonAnimation _confirmBtnAnim = null!;
#endif

        /// <summary>Whether the result screen can currently accept a confirmation.</summary>
        private bool CanAdvance => _isInited && _isAllTaskFinished && !_isExited && !_isAdvancePending;

        private bool _isAdvancePending;
        /// <summary>Arbitrates native UI and cabinet navigation in either update order.</summary>
        private UiNavigationGate _navigation;

        /// <summary>Routes score submission and the exclusive feedback view.</summary>
        private readonly UiInputStack _views = new();

        /// <summary>Ownership of the feedback panel while opening, editing or submitting.</summary>
        private UiInputScope? _feedbackScope;

#if !GODOT
        private GameInfo _gameInfo = Majdata<GameInfo>.Instance!;
#endif
        /// <summary>Original local transaction and any authenticated score submission.</summary>
        private Task _scoreSaveTask = Task.CompletedTask;

        private bool _isAllTaskFinished = false;
        private bool _isInited = false;
        private bool _isExited = false;
#if !GODOT
#if UNITY_EDITOR
        private bool _hasAchievementRollTarget = false;
        private bool _achievementRollIsClassic = false;
        private double _achievementRollTarget = 0d;
#endif
        private MotionHandle _achievementRollAnim;
        private readonly CompositeMotionHandle _judgeTextFadeAnims = new(5);
        private readonly CompositeMotionHandle _clearMarkAnims = new(2);
        private bool _isClearMarkScaleCached;
        private Vector3 _clearMarkOriginalScale;

        private const string PERFECT_COUNT_TEXT_TEMPLATE = "<line-height=60%>{0}\n<size=24>(-{1})</size>";
#endif
        public const float ACHIEVEMENT_ROLL_DURATION_SEC = 1.5f;
        public const float CLEAR_MARK_APPEAR_DURATION_SEC = 0.4f;
#if UNITY_EDITOR
        public const float RESULT_ANIMATION_DURATION_SEC = ACHIEVEMENT_ROLL_DURATION_SEC + CLEAR_MARK_APPEAR_DURATION_SEC;
#endif
        private const int JUDGE_TEXT_ROW_COUNT = 5;
        private const float JUDGE_TEXT_FADE_DURATION_SEC = ACHIEVEMENT_ROLL_DURATION_SEC / JUDGE_TEXT_ROW_COUNT;
        private const float CLEAR_MARK_START_SCALE_MULTIPLIER = 5f;

#if GODOT
        /// <summary>Gets the per-row fade duration from the source result animation.</summary>
        internal static float RowFadeDuration => JUDGE_TEXT_FADE_DURATION_SEC;

        /// <summary>Gets the source multiplier applied before the clear mark appears.</summary>
        internal static float StartScale => CLEAR_MARK_START_SCALE_MULTIPLIER;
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
            _actions.CancelAll();
            _views.CancelInput();
        }

        /// <inheritdoc/>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            if (_isExited || _isAdvancePending || !context.Frame.IsValid)
            {
                return;
            }

            // Only A4 and A5 are shared across the result and feedback views.
            if (_isInited)
            {
                var back = context.TryConsume(_actions.BackOrFavorite, UiTrigger.Pressed);
                var advance = CanAdvance && context.TryConsume(_actions.Advance, UiTrigger.ClickCompleted);
                if (back)
                {
                    BackOrFavorite();
                    return;
                }
                if (advance)
                {
                    Advance();
                    return;
                }
            }
            if (_views.Dispatch(ref context) && _isInited &&
                context.TryConsume(_actions.OpenFeedback, UiTrigger.ClickCompleted))
            {
                OpenFeedback();
            }
        }

#if !GODOT
        protected override void Awake()
        {
            base.Awake();
            Majdata<ResultScreenManager>.Instance = this;
            InputManager.TouchButtonRingEdge = 4.8f;
#if UNITY_EDITOR
            // Direct scene previews bypass the startup scene's localization setup.
            if (string.IsNullOrEmpty(Localization.Current.Code))
            {
                Localization.Init();
                if (!Localization.SetLang(MajEnv.UserSettings.Display.Language)
                 && !Localization.SetLangByCode(Application.systemLanguage.ToLocale()))
                {
                    Localization.SetLangByCode("en-US");
                }
            }
#endif
            _confirmBtnAnim.Observe(_actions.Advance);
            _confirmBtnAnim.SetActive(false);
        }
        private void Start()
        {
            if (IsDebug)
            {
                var rect1 = _noteJudgeDiffGraph.GetComponent<RectTransform>().rect;
                var width = (int)rect1.width;
                var height = (int)rect1.height;


                // 生成随机样本用于测试
                const int sampleCount = 1000; // 可调整样本数量
                var arr = new float[sampleCount];
                var rng = new System.Random();
                for (int i = 0; i < sampleCount; i++)
                {
                    // 在 -150 .. 150 范围内生成随机浮点数
                    arr[i] = (float)((rng.NextDouble() * 300.0) - 150.0);
                }
                var testSpan = new ReadOnlySpan<float>(arr);


                _noteJudgeDiffGraph.texture = DrawNoteJudgeDiffGraph(testSpan, height, width);
                return;
            }


#else
        /// <summary>Runs the original result presentation against the converted canvas and active profile.</summary>
        /// <param name="userInfoDisplayer">The source account display mounted on this scene.</param>
        /// <returns>The interaction request observed by the scene until it is disposed.</returns>
        internal Task Present(UserInfoDisplayer userInfoDisplayer)
        {
            var main = _scene.GetNode<Control>("CanvasTemplate/Main_Display");
            var sub = _scene.GetNode<Control>("CanvasTemplate/Sub_Display");
            var output = main.GetNode<Control>("SongResult");
            var counts = output.GetNode<Control>("JudgmentDetail/Count");
            var info = main.GetNode<Control>("SongInfo");
            var cover = info.GetNode<Control>("EmbeddedSongCoverDisplayer");
            var title = new SceneText(info.GetNode<Label>("Title"));
            var artist = new SceneText(info.GetNode<Label>("Artist"));
            var designer = new SceneText(info.GetNode<Label>("Designer"));
            var level = new SceneText(cover.GetNode<Label>("LevelCircle/Level"));
            var omg = new SceneText(main.GetNode<Label>("Omg"));
            var rank = new SceneText(output.GetNode<Label>("Rank"));
            var clearText = new SceneText(output.GetNode<Label>("ClearMark"));
            var accHistory = new SceneText(output.GetNode<Label>("Acc/History"));
            var criticalCount = new SceneText(counts.GetNode<Label>("Critical"));
            var perfectCount = new SceneText(counts.GetNode<Label>("Perfect"));
            var greatCount = new SceneText(counts.GetNode<Label>("Great"));
            var goodCount = new SceneText(counts.GetNode<Label>("Good"));
            var missCount = new SceneText(counts.GetNode<Label>("Miss"));
            var fastCount = new SceneText(sub.GetNode<Label>("FastLate/Fast"));
            var lateCount = new SceneText(sub.GetNode<Label>("FastLate/Late"));
            var avgJudgeTime = new SceneText(sub.GetNode<Label>("FastLate/Avg"));
            var subMonitorManager = new ResultsSubDisplayManager(sub.GetNode<Control>("NoteResult"));
            var dxScoreDisplayer = new DXScoreDisplayer(output.GetNode<Control>("DXScoreDisplayer"));
#endif
            rank.text = "";
            var listConfig = MajEnv.RuntimeConfig.List;
            var result = _gameInfo.GetLastResult();
            var isClassic = MajEnv.UserSettings.Judge.Mode == JudgeModeOption.Classic;

#if GODOT_PC
            CabinetLed.SetAllLight(LedColor.white);
#elif !GODOT
            CabinetLed.SetAllLight(Color.white);
#endif
            var totalJudgeRecord = JudgeDetail.UnpackJudgeRecord(result.JudgeRecord.TotalJudgeInfo);
            var song = result.SongDetail;
            var historyResult = ScoreManager.GetScore(song, listConfig.SelectedDiff);
#if GODOT
            var diffColor = _scene.GetMeta("difficulty_colors").AsColorArray()[(int)_gameInfo.CurrentLevel];
            cover.GetNode<Control>("LevelCircle").SelfModulate = diffColor;
            cover.GetNode<Control>("BG/LevelColor").SelfModulate = diffColor;
            var interaction = PrepareInteractions(result).AsTask();
#else
            var diffColor = RuntimeDatabase.DifficultyColors[(int)_gameInfo.CurrentLevel];
            _levelCircleDisplayer.color = diffColor;
            _levelBGDisplayer.color = diffColor;
            PrepareInteractions(result).Forget();
#endif
            userInfoDisplayer.DisplayFromSong(song);


            if (result.Acc.DX < 97)
            {
                omg.text = "您输了";
#if !GODOT
                xxlb.GetComponent<Animator>().SetTrigger("Bad");
#endif
            }
            else
            {
                omg.text = "您赢了";
#if !GODOT
                xxlb.GetComponent<Animator>().SetTrigger("Good");
#endif
            }

            title.text = song.Title;
            artist.text = song.Artist;
            designer.text = song.Designers[(int)_gameInfo.CurrentLevel] ?? "Undefined";
            level.text = song.Levels[(int)_gameInfo.CurrentLevel];

            var nowAcc = isClassic ? result.Acc.Classic : result.Acc.DX;
            var historyAcc = isClassic ? historyResult.Acc.Classic : historyResult.Acc.DX;
            accHistory.text = $"{nowAcc - historyAcc:+0.0000;-0.0000;0}%";

#if GODOT
            dxScoreDisplayer.SetScore(result, ACHIEVEMENT_ROLL_DURATION_SEC);
#else
            _dxScoreDisplayer.SetScore(result, ACHIEVEMENT_ROLL_DURATION_SEC);
#endif

            criticalCount.text = $"{totalJudgeRecord.CriticalPerfect}";
            perfectCount.text = $"{totalJudgeRecord.Perfect}";
            greatCount.text = $"{totalJudgeRecord.Great}";
            goodCount.text = $"{totalJudgeRecord.Good}";
            missCount.text = $"{totalJudgeRecord.Miss}";
#if !GODOT
            PlayResultAnimation(nowAcc, isClassic);
#endif

            fastCount.text = $"{result.Fast}";
            lateCount.text = $"{result.Late}";

            subMonitorManager.SetJudgeDetail(result.JudgeRecord);

#if GODOT
            var graph = sub.GetNode<TextureRect>("NoteDiffGraph/Graph");
            graph.Texture = DrawNoteJudgeDiffGraph(result.NoteJudgeDiffs.Span, (int)graph.Size.Y, (int)graph.Size.X);
#else
            var rect = _noteJudgeDiffGraph.GetComponent<RectTransform>().rect;
            _noteJudgeDiffGraph.texture = DrawNoteJudgeDiffGraph(result.NoteJudgeDiffs.Span, (int)rect.height, (int)rect.width);
#endif
            avgJudgeTime.text = FormatAverage(result.NoteJudgeDiffs);

#if GODOT
            _ = PlayerSession.Instance.ShowCoverAsync(song, cover.GetNode<TextureRect>("CoverImage"));
            rank.text = MaiScoreDisplayer.FormatRank(result.Acc.DX);
#else
            LoadCover(song).Forget();

#endif
            var breakJudgeInfo = JudgeDetail.UnpackJudgeRecord(result.JudgeRecord[ScoreNoteType.Break]);


            if (totalJudgeRecord.IsAllPerfect)
            {
                if (breakJudgeInfo.IsTheoretical)
                {
                    clearText.text = "AP+";
                }
                else
                {
                    clearText.text = "AP";
                }
            }
            else if (totalJudgeRecord.IsFullCombo)
            {
                if (totalJudgeRecord.IsFullComboPlus)
                {
                    clearText.text = "FC+";
                }
                else
                {
                    clearText.text = "FC";
                }
            }
            else
            {
                clearText.text = "";
            }
#if GODOT
            _scene.AnimateResult(output, nowAcc, isClassic);
#else
            PlayClearMarkAnimation();
#endif

            MajInstances.AudioManager.PlaySFX("bgm_result.mp3", true);
#if GODOT
            return interaction;
        }
#else
            PlayVoice(result.Acc.DX,
                song,
                totalJudgeRecord.IsAllPerfect,
                totalJudgeRecord.IsFullCombo,
                gameObject.GetCancellationTokenOnDestroy()).Forget();
            SaveScores(result);
            WaitForTaskAsync(destroyCancellationToken).Forget();
        }
        private void PlayResultAnimation(double targetAchievement, bool isClassic)
        {
            PlayAchievementRollAnimation(targetAchievement, isClassic);
            PlayJudgeTextFadeInAnimation();
        }
        public void PlayAchievementRollAnimation(double targetAchievement, bool isClassic)
        {
            _achievementRollAnim.TryCancel();
#if UNITY_EDITOR
            _hasAchievementRollTarget = true;
            _achievementRollTarget = targetAchievement;
            _achievementRollIsClassic = isClassic;
#endif
            accDX.text = FormatAchievement(0d, isClassic);
            _achievementRollAnim = LMotion.Create(0d, targetAchievement, ACHIEVEMENT_ROLL_DURATION_SEC)
                                          .WithEase(Ease.OutQuart)
                                          .Bind(value => accDX.text = FormatAchievement(value, isClassic));
        }
#if UNITY_EDITOR
        public bool PreviewAchievementRollAnimation()
        {
            if (_hasAchievementRollTarget)
            {
                PlayResultAnimation(_achievementRollTarget, _achievementRollIsClassic);
                _dxScoreDisplayer.PlayAnimationPreview(ACHIEVEMENT_ROLL_DURATION_SEC);
                PlayClearMarkAnimation();
                return true;
            }

            var scoreText = accDX.text.Trim().TrimEnd('%');
            if (!double.TryParse(scoreText, NumberStyles.Float, CultureInfo.CurrentCulture, out var previewAchievement))
            {
                return false;
            }

            var decimalSeparator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
            var separatorIndex = scoreText.LastIndexOf(decimalSeparator, StringComparison.Ordinal);
            var decimalPlaces = separatorIndex < 0 ? 0 : scoreText.Length - separatorIndex - decimalSeparator.Length;
            PlayResultAnimation(previewAchievement, decimalPlaces <= 2);
            _dxScoreDisplayer.PlayAnimationPreview(ACHIEVEMENT_ROLL_DURATION_SEC);
            PlayClearMarkAnimation();
            return true;
        }
#endif
        private void PlayJudgeTextFadeInAnimation()
        {
            _judgeTextFadeAnims.Cancel();
            var judgeRows = new[]
            {
                (Label: criticalLabel, Count: criticalCount),
                (Label: perfectLabel, Count: perfectCount),
                (Label: greatLabel, Count: greatCount),
                (Label: goodLabel, Count: goodCount),
                (Label: missLabel, Count: missCount)
            };

            for (var i = 0; i < judgeRows.Length; i++)
            {
                var (label, count) = judgeRows[i];
                var delay = i * JUDGE_TEXT_FADE_DURATION_SEC;
                SetTextAlpha(label, 0f);
                SetTextAlpha(count, 0f);
                LMotion.Create(0f, 1f, JUDGE_TEXT_FADE_DURATION_SEC)
                       .WithDelay(delay)
                       .WithEase(Ease.OutQuad)
                       .Bind(alpha =>
                       {
                           SetTextAlpha(label, alpha);
                           SetTextAlpha(count, alpha);
                       })
                       .AddTo(_judgeTextFadeAnims);
            }
        }
        private void PlayClearMarkAnimation()
        {
            _clearMarkAnims.Cancel();
            var clearMarkTransform = clearText.transform;
            if (!_isClearMarkScaleCached)
            {
                _isClearMarkScaleCached = true;
                _clearMarkOriginalScale = clearMarkTransform.localScale;
            }

            var startScale = _clearMarkOriginalScale * CLEAR_MARK_START_SCALE_MULTIPLIER;
            clearMarkTransform.localScale = startScale;
            SetTextAlpha(clearText, 0f);
            if (string.IsNullOrEmpty(clearText.text))
            {
                return;
            }

            LMotion.Create(startScale, _clearMarkOriginalScale, CLEAR_MARK_APPEAR_DURATION_SEC)
                   .WithDelay(ACHIEVEMENT_ROLL_DURATION_SEC)
                   .WithEase(Ease.OutBack)
                   .BindToLocalScale(clearMarkTransform)
                   .AddTo(_clearMarkAnims);
            LMotion.Create(0f, 1f, CLEAR_MARK_APPEAR_DURATION_SEC)
                   .WithDelay(ACHIEVEMENT_ROLL_DURATION_SEC)
                   .WithEase(Ease.OutQuad)
                   .BindToColorA(clearText)
                   .AddTo(_clearMarkAnims);
        }
#if UNITY_EDITOR
        public void StopResultAnimationPreview()
        {
            _achievementRollAnim.TryCancel();
            _judgeTextFadeAnims.Cancel();
            _clearMarkAnims.Cancel();
            _dxScoreDisplayer.StopAnimationPreview();
            if (_hasAchievementRollTarget)
            {
                accDX.text = FormatAchievement(_achievementRollTarget, _achievementRollIsClassic);
            }

            SetTextAlpha(criticalCount, 1f);
            SetTextAlpha(perfectCount, 1f);
            SetTextAlpha(greatCount, 1f);
            SetTextAlpha(goodCount, 1f);
            SetTextAlpha(missCount, 1f);
            SetTextAlpha(criticalLabel, 1f);
            SetTextAlpha(perfectLabel, 1f);
            SetTextAlpha(greatLabel, 1f);
            SetTextAlpha(goodLabel, 1f);
            SetTextAlpha(missLabel, 1f);
            if (_isClearMarkScaleCached)
            {
                clearText.transform.localScale = _clearMarkOriginalScale;
            }
            SetTextAlpha(clearText, string.IsNullOrEmpty(clearText.text) ? 0f : 1f);
        }
#endif
        private static void SetTextAlpha(TextMeshProUGUI text, float alpha)
        {
            var color = text.color;
            color.a = alpha;
            text.color = color;
        }
#endif
        /// <summary>Truncates the final percentage to the selected scoring system's precision.</summary>
        /// <param name="achievement">The original achievement value.</param>
        /// <param name="isClassic">Whether to use classic precision.</param>
        /// <returns>The percentage shown on the result canvas.</returns>
        internal static string FormatAchievement(double achievement, bool isClassic)
        {
            var precision = isClassic ? 100d : 10000d;
            var digits = isClassic ? 2 : 4;
            var truncatedAchievement = Math.Floor(achievement * precision) / precision;
            return $"{truncatedAchievement.ToString($"F{digits}")}%";
        }
        /// <summary>Captures first-play feedback before this round increments the play count.</summary>
        /// <param name="result">The original result for this chart and difficulty.</param>
        /// <returns>Completion of the interaction availability request.</returns>
        internal UniTask PrepareInteractions(GameResult result)
        {
            var song = result.SongDetail;
            var score = song is OnlineSongDetail
                ? MaiScore.CreateFromResult(result, result.Level)
                : null;
            _onlineInteractionSender.Init(song, score, result.Level);
            _views.PushOverlay(_onlineInteractionSender);
            favoriteAdder.SetSong(song);
            return _feedbackPanel.InitAsync(song, !_gameInfo.IsDanMode);
        }

        /// <summary>Applies the original modifier and login checks to this round's score.</summary>
        /// <param name="result">The round recorded by the game queue.</param>
        private void SaveScores(GameResult result)
        {
            var song = result.SongDetail;
            if (!MajEnv.SystemSettings.Mod.IsAnyModActive())
            {
                var localScoreSaveTask = ScoreManager.SaveScore(result, result.Level);
                if (song is OnlineSongDetail onlineSong && MajEnv.Online.HasSignInMethod(onlineSong.ServerInfo))
                {
                    var task = _onlineInteractionSender.SendScoreAsync();
                    _scoreSaveTask = Task.WhenAll(localScoreSaveTask, task);
                }
                else
                {
                    _scoreSaveTask = localScoreSaveTask;
                }
            }
        }

        /// <summary>Reveals confirmation once the result delay, score save and recording have finished.</summary>
        /// <param name="token">Cancels the wait when the result screen is destroyed.</param>
        /// <returns>The wait for confirmation to become available.</returns>
        /// <exception cref="OperationCanceledException">The screen was destroyed during the wait.</exception>
        private async UniTask WaitForTaskAsync(CancellationToken token)
        {
#if GODOT
            await Task.Delay(3000, token);
            _isInited = true;
#if GODOT_PC
            CabinetLed.SetButtonLight(LedColor.yellow, 4);
#endif
#else
            await UniTask.Delay(3000, cancellationToken: token);
            _isInited = true;
            CabinetLed.SetButtonLight(Color.yellow, 4);
#endif
            var scoreSave = _scoreSaveTask;
            if (Recorder.IsEnabled)
            {
#if GODOT
                await Task.Delay(3000, token);
#else
                await UniTask.Delay(3000, cancellationToken: token);
#endif
            }
            // A synchronous stop can mean either a completed save or no recording at all.
            var isBuiltIn = MajEnv.SystemSettings.Common.RecordMode == RecordModeOption.FFmpeg;
            var hadRecording = isBuiltIn && (Recorder.IsRecording || Recorder.IsSaving);
            var recordingSave = Recorder.StopRecordAsync();
            if (isBuiltIn)
            {
                var hasSaveStatus = hadRecording || !recordingSave.IsCompletedSuccessfully || Recorder.LastSaveFailed;
                if (hasSaveStatus)
                {
                    await ShowRecordingSaveAsync(recordingSave, token);
                }
            }
#if GODOT
            while (!scoreSave.IsCompleted || !recordingSave.IsCompleted)
            {
                await PlayerSession.Instance.NextFrameAsync(token);
            }
            token.ThrowIfCancellationRequested();
            if (scoreSave.Exception is { } failure)
            {
                MajDebug.LogWarning(nameof(ResultScreenManager), $"Score request failed ({failure.GetBaseException().GetType().Name}).");
            }
#else
            await UniTask.WaitUntil(() => scoreSave.IsCompleted && recordingSave.IsCompleted, cancellationToken: token);
#endif
            if (recordingSave.IsFaulted && !isBuiltIn)
            {
                MajDebug.LogException(recordingSave.Exception.GetBaseException());
            }
            else if (Recorder.IsEnabled && recordingSave.IsCompletedSuccessfully && !Recorder.LastSaveFailed)
            {
                MajDebug.LogInfo(nameof(ResultScreenManager), "Recording and score tasks finished, enabling confirmation");
            }
            _isAllTaskFinished = true;
            _confirmBtnAnim.SetActive(CanAdvance);
#if GODOT_PC
            CabinetLed.SetButtonLight(LedColor.green, 3);
#elif !GODOT
            CabinetLed.SetButtonLight(Color.green, 3);
#endif
        }

        /// <summary>Updates the recording indicator until the save completes and preserves the failure notice.</summary>
        /// <param name="save">The recording task, which continues even if the screen is destroyed.</param>
        /// <param name="token">Cancels only the result screen's progress display.</param>
        /// <returns>Completion of the save and any failure notice.</returns>
        /// <exception cref="OperationCanceledException">The result screen was destroyed.</exception>
        private async UniTask ShowRecordingSaveAsync(Task save, CancellationToken token)
        {
#if GODOT
            var start = MajTimeline.UnscaledTime;
#else
            var start = Time.unscaledTime;
#endif
            var displayed = -1;
            while (!save.IsCompleted)
            {
#if GODOT
                var elapsed = (int)(MajTimeline.UnscaledTime - start).TotalSeconds;
#else
                var elapsed = (int)(Time.unscaledTime - start);
#endif
                if (elapsed != displayed)
                {
                    _recordSaveIndicator.SetSaving(elapsed);
                    displayed = elapsed;
                }
#if GODOT
                await PlayerSession.Instance.NextFrameAsync(token);
#else
                await UniTask.Yield(PlayerLoopTiming.Update, token);
#endif
            }

            var saved = save.IsCompletedSuccessfully && !Recorder.LastSaveFailed;
            _recordSaveIndicator.SetResult(saved);
            if (!saved)
            {
#if GODOT
                await Task.Delay(2500, token);
#else
                await UniTask.Delay(2500, ignoreTimeScale: true, cancellationToken: token);
#endif
            }
        }

#if !GODOT
        private async UniTask LoadCover(ISongDetail song)
        {
            var cover = await song.GetCoverAsync(true);
            await UniTask.SwitchToMainThread();
            coverImg.sprite = cover;
        }

        private async UniTask PlayVoice(double dxacc, ISongDetail song, bool isAP, bool isFC, CancellationToken token = default)
        {
            try
            {
                AudioSampleWrap? lastSample = null;
                if (dxacc >= 97)
                {
                    lastSample = MajInstances.AudioManager.PlaySFX("clear.wav")!;
                    while (lastSample.IsPlaying)
                    {
                        await UniTask.Yield(token, true);
                    }
                }
                if (dxacc >= 100.5f)
                {
                    lastSample = MajInstances.AudioManager.PlaySFX("SSS+.wav")!;
                    rank.text = "SSS+";
                }
                else if (dxacc >= 100f)
                {
                    lastSample = MajInstances.AudioManager.PlaySFX("SSS.wav")!;
                    rank.text = "SSS";
                }
                else if (dxacc >= 99.5f)
                {
                    lastSample = MajInstances.AudioManager.PlaySFX("SS+.wav")!;
                    rank.text = "SS+";
                }
                else if (dxacc >= 99f)
                {
                    lastSample = MajInstances.AudioManager.PlaySFX("SS.wav")!;
                    rank.text = "SS";
                }
                else if (dxacc >= 98f)
                {
                    lastSample = MajInstances.AudioManager.PlaySFX("S+.wav")!;
                    rank.text = "S+";
                }
                else if (dxacc >= 97f)
                {
                    lastSample = MajInstances.AudioManager.PlaySFX("S.wav")!;
                    rank.text = "S";
                }

                while (lastSample != null && lastSample.IsPlaying)
                {
                    await UniTask.Yield(token, true);
                }

                if (isAP)
                {
                    var list = new string[] { "ap_comment.wav", "ap_comment_2.wav" };
                    lastSample = MajInstances.AudioManager.PlaySFX(list[Random.Range(0, list.Length)]);
                }
                else if (isFC)
                {
                    var list = new string[] { "fc_comment.wav", "fc_comment_2.wav" };
                    lastSample = MajInstances.AudioManager.PlaySFX(list[Random.Range(0, list.Length)]);
                }
                else if (dxacc >= 97f)
                {
                    var list = new string[] { "clear_comment.wav", "clear_comment_2.wav", "clear_comment_3.wav", "clear_comment_4.wav" };
                    lastSample = MajInstances.AudioManager.PlaySFX(list[Random.Range(0, list.Length)]);
                }
                else
                {
                    var list = new string[] { "fail_comment.wav", "fail_comment_2.wav", "fail_comment_3.wav", "fail_comment_4.wav", "fail_comment_5.wav" };
                    lastSample = MajInstances.AudioManager.PlaySFX(list[Random.Range(0, list.Length)]);
                }

                while (lastSample != null && lastSample.IsPlaying)
                {
                    await UniTask.Yield(token, true);
                }

                if (song is OnlineSongDetail)
                {
                    MajInstances.AudioManager.PlaySFX("dian_zan.wav");
                }
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
        }

#endif
        public void BackOrFavorite()
        {
            var ready = _isInited && !_isExited && !_isAdvancePending;
            if (!ready || !UiInputRouter.IsCurrentRoot(this) || !_navigation.TryClaim())
            {
                return;
            }

            if (_feedbackPanel.IsOpen)
            {
                ExitResults();
            }
            else
            {
                favoriteAdder.FavoratePressed();
#if GODOT
                _scene.ShowFavorite();
#endif
            }
        }

        public void Advance()
        {
            if (!CanAdvance
             || !UiInputRouter.IsCurrentRoot(this) || !_navigation.TryClaim())
            {
                return;
            }

            if (_feedbackPanel.IsAvailable && _feedbackPanel.IsFirstPlay && !_feedbackPanel.IsOpen)
            {
                OpenFeedbackAsync().Forget();
                return;
            }
            if (_feedbackPanel.IsOpen)
            {
                SubmitFeedbackAsync().Forget();
                return;
            }
            ExitResults();
        }

        public void OpenFeedback()
        {
            var canOpen = CanAdvance && _feedbackPanel.IsAvailable && !_feedbackPanel.IsFirstPlay && !_feedbackPanel.IsOpen;
            if (!canOpen || !UiInputRouter.IsCurrentRoot(this) || !_navigation.TryClaim())
            {
                return;
            }

            OpenFeedbackAsync().Forget();
        }

        /// <summary>Hides confirmation while the feedback view changes or submits, then restores it for retries.</summary>
        /// <param name="pending">Whether a feedback operation owns navigation.</param>
        private void SetAdvancePending(bool pending)
        {
            _isAdvancePending = pending;
            if (pending)
            {
                _actions.CancelAll();
            }
            if (this != null && !_isExited)
            {
                _confirmBtnAnim.SetActive(CanAdvance);
            }
        }

        private async UniTask OpenFeedbackAsync()
        {
            SetAdvancePending(true);
            _feedbackScope = _views.PushModal(_feedbackPanel);
            try
            {
                await _feedbackPanel.OpenAsync();
            }
#if GODOT
            catch (OperationCanceledException) when (_isExited)
            {
            }
#else
            catch (OperationCanceledException) when (this == null) { }
#endif
            finally
            {
                if (this != null && !_feedbackPanel.IsOpen)
                {
                    _feedbackScope?.Dispose();
                    _feedbackScope = null;
                }
                SetAdvancePending(false);
            }
        }

        private async UniTask SubmitFeedbackAsync()
        {
            SetAdvancePending(true);
            try
            {
                if (await _feedbackPanel.SubmitAsync() && this != null)
                {
                    ExitResults();
                }
            }
            finally
            {
                SetAdvancePending(false);
            }
        }

        private void ExitResults()
        {
            if (!_isAllTaskFinished || _isExited)
            {
                return;
            }

            var canNextRound = _gameInfo.NextRound();
            _isExited = true;
            _confirmBtnAnim.SetActive(false);
            if (_gameInfo.IsDanMode && !canNextRound)
            {
                MajInstances.SceneSwitcher.SwitchScene("TotalResult");
                return;
            }
            MajInstances.AudioManager.StopSFX("bgm_result.mp3");
            MajInstances.SceneSwitcher.SwitchScene(_gameInfo.IsDanMode ? "Game" : "List", false);
        }
#if !GODOT
        private void OnDestroy()
        {
            if (ReferenceEquals(Majdata<ResultScreenManager>.Instance, this))
            {
                Majdata<ResultScreenManager>.Free();
            }
            _feedbackScope?.Dispose();
            _feedbackScope = null;
            if (_confirmBtnAnim != null)
            {
                _confirmBtnAnim.Observe(null);
            }
            _achievementRollAnim.TryCancel();
            _judgeTextFadeAnims.Cancel();
            _clearMarkAnims.Cancel();
            InputManager.TouchButtonRingEdge = 5.4f;
            DestroyImmediate(_noteJudgeDiffGraph.texture, true);
        }
#endif
        /// <summary>Renders the timing distribution in the original graph rectangle.</summary>
        /// <param name="dataset">Signed judgment differences in milliseconds.</param>
        /// <param name="height">Height of the converted display in pixels.</param>
        /// <param name="width">Width of the converted display in pixels.</param>
        /// <returns>The original timing histogram as a host texture.</returns>
        internal Texture DrawNoteJudgeDiffGraph(ReadOnlySpan<float> dataset,
                               int height,
                               int width)
        {
            const float DIFF_MIN = -150f;
            const float DIFF_MAX = 150f;
            const float DIFF_RANGE = DIFF_MAX - DIFF_MIN;

            const int CHART_PADDING_LEFT = 0;
            const int CHART_PADDING_RIGHT = 0;
            const int CHART_PADDING_TOP = 0;
            const int CHART_PADDING_BOTTOM = 0;

            const int BAR_COUNT = 72;

            var chartWidth = width - CHART_PADDING_LEFT - CHART_PADDING_RIGHT;
            var chartHeight = height - CHART_PADDING_TOP - CHART_PADDING_BOTTOM;

            var imageInfo = new SKImageInfo(width, height);
            Span<Point> points = stackalloc Point[BAR_COUNT];
            var maxSampleCount = 0;
            using var surface = SKSurface.Create(imageInfo);
            using var critPaint = new SKPaint();
            using var perfectPaint = new SKPaint();
            using var greatPaint = new SKPaint();
            using var goodPaint = new SKPaint();
            using var emptyPaint = new SKPaint();
            //using var linePaint = new SKPaint();
            //using var midLinePaint = new SKPaint();
            var canvas = surface.Canvas;

            canvas.Clear(SKColor.Empty);

            critPaint.Color = critColor.ToSkColor();
            critPaint.IsAntialias = true;
            critPaint.Style = SKPaintStyle.Fill;

            perfectPaint.Color = perfectColor.ToSkColor();
            perfectPaint.IsAntialias = true;
            perfectPaint.Style = SKPaintStyle.Fill;

            greatPaint.Color = greatColor.ToSkColor();
            greatPaint.IsAntialias = true;
            greatPaint.Style = SKPaintStyle.Fill;

            goodPaint.Color = goodColor.ToSkColor();
            goodPaint.IsAntialias = true;
            goodPaint.Style = SKPaintStyle.Fill;

            emptyPaint.Color = SKColors.Transparent;
            emptyPaint.IsAntialias = true;
            emptyPaint.Style = SKPaintStyle.Fill;

            //linePaint.Color = SKColors.White.WithAlpha(180);
            //linePaint.IsAntialias = true;
            //linePaint.Style = SKPaintStyle.Stroke;
            //linePaint.StrokeWidth = 1f;

            //midLinePaint.Color = SKColors.Red.WithAlpha(180);
            //midLinePaint.IsAntialias = true;
            //midLinePaint.Style = SKPaintStyle.Stroke;
            //midLinePaint.StrokeWidth = 2f;

            // 计算每个 bin 的区间
            var binWidthDiff = DIFF_RANGE / (float)BAR_COUNT; // 每个 bin 覆盖的 diff 范围
            for (int i = 0; i < BAR_COUNT; i++)
            {
                var binCenter = DIFF_MIN + ((i + 0.5f) * binWidthDiff);
                var binStart = DIFF_MIN + (i * binWidthDiff);
                var binEnd = binStart + binWidthDiff;
                var range = new Range<float>(binStart, binEnd, ContainsType.Closed);
                var samples = dataset.FindAll(x => range.InRange(x));
                var sampleCount = samples.Length;

                if (sampleCount > maxSampleCount)
                {
                    maxSampleCount = sampleCount;
                }

                points[i] = new Point()
                {
                    X = binCenter, // 存储中心 diff 以便后续判断颜色
                    Y = sampleCount,
                    Diff = binCenter,
                    IsEmpty = samples.IsEmpty
                };
            }

            // 柱状图参数：间距与圆角
            var barSpacing = 2f; // 每个柱子之间的 padding（像素），可调整
            var totalSpacing = barSpacing * (BAR_COUNT - 1);
            var barWidth = Math.Max(1f, (chartWidth - totalSpacing) / BAR_COUNT);
            var cornerRadius = MathF.Min(barWidth, chartHeight) * 0.5f;

            // 绘制每个柱子
            for (int i = 0; i < BAR_COUNT; i++)
            {
                var origin = points[i];
                if (maxSampleCount == 0)
                {
                    // 没有样本，直接跳出（或可绘制占位）
                    continue;
                }

                // 归一化高度
                var normalizedHeight = origin.Y / (float)maxSampleCount; // 0..1
                var drawHeight = normalizedHeight * chartHeight;

                // 计算 x 位置：从左 padding 开始，按宽度+间距排列
                var x = CHART_PADDING_LEFT + (i * (barWidth + barSpacing));
                var yTop = CHART_PADDING_TOP + (chartHeight - drawHeight);
                var rect = new SKRect(x, yTop, x + barWidth, CHART_PADDING_TOP + chartHeight);

                // 选择颜色（根据柱子中心 diff）
                var absDiff = Math.Abs(origin.Diff);
                SKPaint paintToUse;
                if (absDiff <= MajEnv.FRAME_LENGTH_MSEC)
                {
                    paintToUse = critPaint;
                }
                else if (absDiff <= MajEnv.FRAME_LENGTH_MSEC * 3)
                {
                    paintToUse = perfectPaint;
                }
                else if (absDiff <= MajEnv.FRAME_LENGTH_MSEC * 6)
                {
                    paintToUse = greatPaint;
                }
                else
                {
                    paintToUse = goodPaint;
                }

                // 如果你想跳过空桶：保持 continue；否则可绘制浅色占位
                if (origin.IsEmpty)
                {
                    // 跳过绘制空桶（若想显示占位，改为绘制 emptyPaint）
                    continue;
                }

                // 绘制圆角矩形柱子
                canvas.DrawRoundRect(rect, cornerRadius, cornerRadius, paintToUse);

                // 可选细边框增强分隔感
                using var borderPaint = new SKPaint
                {
                    Color = SKColors.White.WithAlpha(0),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 0.5f,
                    IsAntialias = true
                };
                canvas.DrawRoundRect(rect, cornerRadius, cornerRadius, borderPaint);
            }

            // 绘制底线
            //canvas.DrawLine(CHART_PADDING_LEFT,
            //                CHART_PADDING_TOP + chartHeight + 0.5f,
            //                CHART_PADDING_LEFT + chartWidth,
            //                CHART_PADDING_TOP + chartHeight + 0.5f, linePaint);

            // 绘制竖向网格线（可保留）
            //for (var i = -9; i < 10; i++)
            //{
            //    var index = i + 9f;
            //    var gridX = (chartWidth * (index / 18f)) + CHART_PADDING_LEFT;
            //    var start = new SKPoint()
            //    {
            //        X = gridX,
            //        Y = CHART_PADDING_TOP
            //    };
            //    var end = new SKPoint()
            //    {
            //        X = gridX,
            //        Y = CHART_PADDING_TOP + chartHeight
            //    };
            //    canvas.DrawLine(start, end, linePaint);
            //}

            // 绘制中线（Diff = 0）
            // 计算中线 x 坐标：Diff=0 对应的相对位置为 (0 - DIFF_MIN) / DIFF_RANGE
            //var centerRatio = (0f - DIFF_MIN) / DIFF_RANGE; // 0..1
            //var centerX = CHART_PADDING_LEFT + centerRatio * chartWidth;
            //// 中线从顶部到底部
            //canvas.DrawLine(centerX, CHART_PADDING_TOP, centerX, CHART_PADDING_TOP + chartHeight, midLinePaint);

            return surface.ToTexture2D(imageInfo);
        }

        private readonly struct Point
        {
            public float X { get; init; }
            public float Y { get; init; }
            public float Diff { get; init; }
            public bool IsEmpty { get; init; }
        }
    }
}
