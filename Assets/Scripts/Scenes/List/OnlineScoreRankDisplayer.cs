#if GODOT
using MajdataPlay.GodotPlayer;
using Godot;
using TextMeshProUGUI = MajdataPlay.GodotPlayer.SceneText;
using GameObject = Godot.Control;
#else
using LitMotion;
#endif
using MajdataPlay.Diagnostics;
using MajdataPlay.i18n;
using MajdataPlay.Net;
using MajdataNet.Client.Models;
using SdkComboState = MajdataNet.Client.Models.ComboState;
#if !GODOT
using MajdataPlay.Threading;
using MajdataPlay.Utils;
#endif
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
#if !GODOT
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
#endif
#nullable enable
namespace MajdataPlay.Scenes.List
{
#if GODOT
    internal sealed class OnlineScoreRankDisplayer : IDisposable
    {
        /// <summary>The exported root of the rank fade animation.</summary>
        private readonly Control _canvasGroup;

        /// <summary>Active opacity animation for the selected score list.</summary>
        private Tween? _displayerAnim;

        /// <summary>The current user's rank.</summary>
        private readonly SceneText _rankDisplayer;

        /// <summary>The two alternate states of the score panel.</summary>
        private readonly Control _loadingIndicator, _emptyIndicator;

        /// <summary>Rank number tints in display order.</summary>
        private readonly Color[] _rankerRankColors;

        /// <summary>Combo colors supplied by the Unity component.</summary>
        private readonly Color _apColor, _fcColor;
#else
    public class OnlineScoreRankDisplayer : MonoBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("rankerDisplayerListRoot")]
        GameObject _rankerDisplayerListRoot;

        [SerializeField]
        [FormerlySerializedAs("rankDisplayer")]
        TextMeshProUGUI _rankDisplayer;

        [SerializeField]
        [FormerlySerializedAs("loadingIndicator")]
        GameObject _loadingIndicator;

        [SerializeField]
        [FormerlySerializedAs("emptyIndicator")]
        GameObject _emptyIndicator;

        [SerializeField]
        [FormerlySerializedAs("rankerRankColors")]
        Color[] _rankerRankColors = Array.Empty<Color>();

        [SerializeField]
        [FormerlySerializedAs("apColor")]
        Color _apColor = Color.white;

        [SerializeField]
        [FormerlySerializedAs("fcColor")]
        Color _fcColor = Color.white;

#endif
        RankerDisplayer[] _rankerDisplayers = Array.Empty<RankerDisplayer>();
        TextMeshProUGUI _emptyMessageDisplayer = null!;
        /// <summary>The message shown by the ranking panel when no rows can be displayed.</summary>
        private string _emptyMessageKey = EMPTY_MESSAGE_LOCALIZATION_KEY;

        float _loadTimer = 0f;
        float _loadDelayTimer = 0f;

        OnlineSongDetail? _currentSongDetail;
        ChartLevel _currentLevel;

        Task<ChartLeaderboard?>? _onlineScoreFetchTask;

        /// <summary>All returned usernames in rank order, including players below the visible rows.</summary>
        private readonly List<string> _rankedUsernames = new();

        /// <summary>The endpoint session that owns the displayed leaderboard.</summary>
        private ApiEndpointContext? _rankContext;

        /// <summary>The unique username used to compute the current personal rank.</summary>
        private string? _rankedUsername;

        CancellationToken _cancellationToken;

        bool _isIn = false;
#if !GODOT
        MotionHandle _displayerAnim;
        CanvasGroup _canvasGroup = null!;

#endif
        const float LOAD_DEBOUNCE_INTERVAL_SEC = 0.4f;
        const float DISPLAYER_ANIM_DURATION_SEC = 0.3f;
        /// <summary>The message shown when the leaderboard request fails.</summary>
        private const string UNAVAILABLE_MESSAGE_LOCALIZATION_KEY = "MAJTEXT_LIST_RANK_UNAVAILABLE";
        const string EMPTY_MESSAGE_LOCALIZATION_KEY = "MAJTEXT_LIST_NO_PLAY_RECORD";

#if GODOT
        /// <summary>Connects the source sorting and selection state to the exported rows.</summary>
        /// <param name="panel">The Unity leaderboard panel from the List scene.</param>
        internal OnlineScoreRankDisplayer(Control panel)
        {
            _canvasGroup = panel;
            _canvasGroup.Modulate = new Color(1, 1, 1, 0);
            _rankDisplayer = new SceneText(panel.GetNode<Label>("Rank/Value"));
            _loadingIndicator = panel.GetNode<Control>("States/LoadingPrefab");
            _emptyIndicator = panel.GetNode<Control>("States/Empty");
            _emptyMessageDisplayer = new SceneText(_emptyIndicator.GetNode<Label>("Text"));
            _rankerRankColors = panel.GetMeta("rankerRankColors").AsColorArray();
            _apColor = panel.GetMeta("apColor").AsColor();
            _fcColor = panel.GetMeta("fcColor").AsColor();
            var rows = panel.GetNode<Control>("Rankers");
            _rankerDisplayers = new RankerDisplayer[rows.GetChildCount()];
            for (var i = 0; i < _rankerDisplayers.Length; i++)
            {
                var row = rows.GetChild<Control>(i);
                _rankerDisplayers[i] = new()
                {
                    Object = row,
                    RankDisplayer = new SceneText(row.GetNode<Label>("Rank")),
                    UsernameDisplayer = new SceneText(row.GetNode<Label>("Username")),
                    AccurateDisplayer = new SceneText(row.GetNode<Label>("Accurate"))
                };
            }
            UpdateEmptyMessage();
            Localization.OnLanguageChanged += OnLanguageChanged;
        }

        /// <summary>Unsubscribes the converted panel from global language events.</summary>
        public void Dispose()
        {
            _displayerAnim?.Kill();
#else
        void Awake()
        {
            if (!TryGetComponent(out _canvasGroup))
            {
                _canvasGroup = gameObject.AddComponent<CanvasGroup>();
            }
            _canvasGroup.alpha = 0f;

            _emptyMessageDisplayer = _emptyIndicator.GetComponentInChildren<TextMeshProUGUI>(true);
            UpdateEmptyMessage();
            Localization.OnLanguageChanged += OnLanguageChanged;

            var rankerDisplayerListRoot = _rankerDisplayerListRoot.transform;
            var displayerCount = rankerDisplayerListRoot.childCount;
            _rankerDisplayers = new RankerDisplayer[displayerCount];
            for (var i = 0; i < displayerCount; i++)
            {
                var displayer = rankerDisplayerListRoot.GetChild(i);
                _rankerDisplayers[i] = new()
                {
                    Object = displayer.gameObject,
                    AvatarDisplayer = displayer.Find("Avatar").GetComponent<Image>(),
                    RankDisplayer = displayer.Find("Rank").GetComponent<TextMeshProUGUI>(),
                    UsernameDisplayer = displayer.Find("Username").GetComponent<TextMeshProUGUI>(),
                    AccurateDisplayer = displayer.Find("Accurate").GetComponent<TextMeshProUGUI>()
                };
            }
        }
        void OnDestroy()
        {
#endif
            Localization.OnLanguageChanged -= OnLanguageChanged;
        }
        void OnLanguageChanged(object? sender, Language language)
        {
            UpdateEmptyMessage();
        }
        void UpdateEmptyMessage()
        {
            _emptyMessageDisplayer.text = _emptyMessageKey.i18n();
        }

#if GODOT
        /// <summary>Applies completed requests to the selected Godot rows.</summary>
        internal void LateUpdate()
#else
        void LateUpdate()
#endif
        {
            if (_cancellationToken.IsCancellationRequested)
            {
                ClearSelection();
                SetEmpty();
                return;
            }
            if (_currentSongDetail is null)
            {
                if (_rankContext is not null && _rankContext.UserProfile?.Username != _rankedUsername)
                {
                    RefreshPersonalRank();
                }
                return;
            }
            if (_loadTimer < LOAD_DEBOUNCE_INTERVAL_SEC)
            {
                _loadTimer += MajTimeline.DeltaTime;
                _loadDelayTimer -= MajTimeline.DeltaTime;
                return;
            }
            else if(_loadDelayTimer > 0)
            {
                _loadDelayTimer -= MajTimeline.DeltaTime;
                return;
            }
            else if (_onlineScoreFetchTask is null)
            {
#if GODOT
                _onlineScoreFetchTask = _currentSongDetail.Activity.GetLeaderboardAsync(_cancellationToken).AsTask();
                PlayerSession.Instance.TrackSelectionTask(_onlineScoreFetchTask, _cancellationToken,
                    $"[{nameof(OnlineScoreRankDisplayer)}]Fetch online ranking");
#else
                _onlineScoreFetchTask = _currentSongDetail.Activity.GetLeaderboardAsync(_cancellationToken)
                                              .AsTask()
                                              .Register($"[{nameof(OnlineScoreRankDisplayer)}]Fetch online ranking");
                ListManager.AllBackgroundTasks.Add(_onlineScoreFetchTask);
#endif
                return;
            }
            else if (!_onlineScoreFetchTask.IsCompleted)
            {
                return;
            }
            try
            {
                if (_onlineScoreFetchTask.IsFaulted)
                {
                    MajDebug.LogException(_onlineScoreFetchTask.Exception);
                }
                if (!_onlineScoreFetchTask.IsCompletedSuccessfully || _onlineScoreFetchTask.Result is not ChartLeaderboard scoreInfo)
                {
                    SetEmpty(UNAVAILABLE_MESSAGE_LOCALIZATION_KEY);
                    return;
                }

                var level = (int)_currentLevel;
                var scores = scoreInfo.Scores;
                if (scores is null || (uint)level >= (uint)scores.Length || scores[level] is null)
                {
                    SetEmpty();
                    return;
                }
                DisplayRanker(scores[level]);
            }
            finally
            {
                _currentSongDetail = null;
                _onlineScoreFetchTask = null;
                _loadTimer = 0f;
            }
        }

        /// <summary>Ranks every player in the selected difficulty and renders the rows that fit the panel.</summary>
        /// <param name="scores">The shared leaderboard entries in server order.</param>
        private void DisplayRanker(LeaderboardEntry[] scores)
        {
            if (scores.Length == 0)
            {
                SetEmpty();
                return;
            }

            _loadingIndicator.SetActive(false);
            _emptyIndicator.SetActive(false);
            _rankContext = MajEnv.Online.FindContext(_currentSongDetail!.ServerInfo);
            _rankedUsernames.Clear();

            // The stable sort preserves the server's tie order without modifying the cached array.
            foreach (var score in scores.OrderByDescending(entry => entry.Acc))
            {
                var player = score.Player;
                var index = _rankedUsernames.Count;
                _rankedUsernames.Add(player.Username);
                if (index >= _rankerDisplayers.Length)
                {
                    continue;
                }

                var row = _rankerDisplayers[index];
                row.Object.SetActive(true);
                row.UsernameDisplayer.text = player.Nickname is { Length: > 0 } nickname ? nickname : player.Username;
                row.RankDisplayer.color = _rankerRankColors[index];
                var combo = CombostateToStr(score.ComboState);
#if GODOT
                row.AccurateDisplayer.SetFormatted($"{combo}<pos=30%>{(int)score.Acc}.<size=70%>{(int)((score.Acc - Math.Truncate(score.Acc)) * 10000):D4}%");
#else
                row.AccurateDisplayer.text = $"{combo}<pos=30%>{(int)score.Acc}.<size=70%>{(int)((score.Acc - Math.Truncate(score.Acc)) * 10000):D4}%";
#endif
            }
            RefreshPersonalRank();
        }

        /// <summary>Uses the server username for this chart's endpoint, independently of nicknames and login emails.</summary>
        private void RefreshPersonalRank()
        {
            _rankedUsername = _rankContext?.UserProfile?.Username;
            if (_rankedUsername is not { Length: > 0 } username)
            {
                _rankDisplayer.text = string.Empty;
                return;
            }

            var index = _rankedUsernames.IndexOf(username);
            _rankDisplayer.text = index < 0 ? "--" : $"#{index + 1}";
        }

        private string CombostateToStr(SdkComboState cs)
        {
#if GODOT
            var apcolorstr = "#" + _apColor.ToHtml(false);
            var fccolorstr = "#" + _fcColor.ToHtml(false);
#else
            var apcolorstr = "#" + ColorUtility.ToHtmlStringRGB(_apColor);
            var fccolorstr = "#" + ColorUtility.ToHtmlStringRGB(_fcColor);
#endif
            if (cs == SdkComboState.APPlus)
            {
                return $"<color={apcolorstr}>AP<sup>+</sup></color>";
            }
            else if (cs == SdkComboState.FCPlus)
            {
                return $"<color={fccolorstr}>FC<sup>+</sup></color>";
            }
            else if (cs == SdkComboState.AP)
            {
                return $"<color={apcolorstr}>AP</color>";
            }
            else if (cs == SdkComboState.FC)
            {
                return $"<color={fccolorstr}>FC</color>";
            }
            else
            {
                return string.Empty;
            }
        }

        void SetLoading()
        {
            _loadingIndicator.SetActive(true);
            _emptyIndicator.SetActive(false);
        }
        /// <summary>Finishes loading and shows the supplied localized status in the empty panel.</summary>
        /// <param name="messageKey">The localization key for an empty or unavailable ranking.</param>
        private void SetEmpty(string messageKey = EMPTY_MESSAGE_LOCALIZATION_KEY)
        {
            _emptyMessageKey = messageKey;
            UpdateEmptyMessage();
            _emptyIndicator.SetActive(true);
            _loadingIndicator.SetActive(false);
        }

        /// <summary>Starts a new ranking query or hides the panel for a local song.</summary>
        /// <param name="songDetail">The selected song.</param>
        /// <param name="level">The selected difficulty.</param>
        /// <param name="loadDelayMS">The minimum delay before issuing a request, in milliseconds.</param>
        /// <param name="token">Cancels the selection, including results waiting for the next frame.</param>
        public void SetSongDetail(ISongDetail songDetail, ChartLevel level, int loadDelayMS = 0, CancellationToken token = default)
        {
            if (songDetail is not OnlineSongDetail onlineSongDetail)
            {
                Hide();
                return;
            }

            ClearSelection();
            Show();
            SetLoading();
            _cancellationToken = token;
            _currentSongDetail = onlineSongDetail;
            _currentLevel = level;
            _loadDelayTimer = loadDelayMS / 1000f;
        }

        /// <summary>Hides the ranking and drops the previous song's pending and displayed results.</summary>
#if GODOT
        /// <summary>Runs the original OutQuad fade on the Godot canvas.</summary>
        /// <param name="opacity">The end alpha of the panel.</param>
        private void Fade(float opacity)
        {
            _displayerAnim?.Kill();
            _displayerAnim = _canvasGroup.CreateTween().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quad);
            _displayerAnim.TweenProperty(_canvasGroup, "modulate:a", opacity, DISPLAYER_ANIM_DURATION_SEC);
        }
#endif
        public void Hide()
        {
            ClearSelection();
            if (_isIn)
            {
                _isIn = false;
#if GODOT
                Fade(0f);
#else
                _displayerAnim.TryCancel();
                _displayerAnim = LMotion.Create(_canvasGroup.alpha, 0f, DISPLAYER_ANIM_DURATION_SEC)
                                        .WithEase(Ease.OutQuad)
                                        .Bind(alpha => _canvasGroup.alpha = alpha);
#endif
            }
        }
        public void Show()
        {
            if (!_isIn)
            {
                _isIn = true;
#if GODOT
                Fade(1f);
#else
                _displayerAnim.TryCancel();
                _displayerAnim = LMotion.Create(_canvasGroup.alpha, 1f, DISPLAYER_ANIM_DURATION_SEC)
                                        .WithEase(Ease.OutQuad)
                                        .Bind(alpha => _canvasGroup.alpha = alpha);
#endif
            }
        }

        /// <summary>Forgets the current selection so a late response cannot restore a previous rank.</summary>
        private void ClearSelection()
        {
            _cancellationToken = default;
            _currentSongDetail = null;
            _onlineScoreFetchTask = null;
            _loadTimer = 0f;
            _rankContext = null;
            _rankedUsername = null;
            _rankedUsernames.Clear();
            _rankDisplayer.text = string.Empty;
            for (var i = 0; i < _rankerDisplayers.Length; i++)
            {
                var displayer = _rankerDisplayers[i];
                displayer.Object.SetActive(false);
            }
        }

        readonly struct RankerDisplayer
        {
            public required GameObject Object { get; init; }
#if !GODOT
            public required Image AvatarDisplayer { get; init; }
#endif
            public required TextMeshProUGUI RankDisplayer { get; init; }
            public required TextMeshProUGUI UsernameDisplayer { get; init; }
            public required TextMeshProUGUI AccurateDisplayer { get; init; }
        }
    }
}
