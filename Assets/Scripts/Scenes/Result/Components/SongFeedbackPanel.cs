using System;
using System.Net;
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataNet.Client.Models;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using System.Threading;
#else
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Result.Components
{
#if GODOT
    internal sealed class SongFeedbackPanel : IDisposable, IUiInputHandler
#else
    public sealed class SongFeedbackPanel : MonoBehaviour, IUiInputHandler
#endif
    {
        /// <summary>Input actions owned by this view.</summary>
        private readonly FeedbackInputActions _actions = new();

#if GODOT
        /// <summary>Lifetime of the result scene and its interaction requests.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>Mutually exclusive exported content panels.</summary>
        private readonly Control _panel, _songResult, _scoreIndicators, _feedbackEntry;

        /// <summary>Labels for switching, submitting and showing feedback state.</summary>
        private readonly SceneText _feedbackEntryLabel, _backLabel, _nextLabel, _status;

        /// <summary>Original confirmation button graphics.</summary>
        private readonly Control _backIcon, _nextIcon;

        /// <summary>Source controls for the current vote and the comment clear action.</summary>
        private readonly Control _likeOutline, _dislikeOutline, _clearButton;

        /// <summary>Disabled color of the clear button's ColorBlock in the source scene.</summary>
        private static readonly Color s_disabledTint = new(0.78431374f, 0.78431374f, 0.78431374f, 0.5019608f);

        /// <summary>Fade duration in seconds of the clear button's ColorBlock in the source scene.</summary>
        private const float TintDuration = 0.1f;

        /// <summary>Tint of the clear button once its running fade ends.</summary>
        private Color _clearTint = Colors.White;

        /// <summary>Running fade of the clear button between its enabled and disabled tint.</summary>
        private Tween? _clearFade;

        /// <summary>Native editor in the original TMP rectangle.</summary>
        private readonly SceneField _commentInput;

        /// <summary>Active panel transition.</summary>
        private Tween? _fade;

        /// <summary>Gets whether the feedback panel is active.</summary>
        public bool IsOpen => _panel.Visible;

        /// <summary>Gets whether this binding is still attached to Result.</summary>
        private bool IsAlive => !_lifetime.IsCancellationRequested;

        /// <summary>Connects the source UI actions to the original Unity rectangles.</summary>
        /// <param name="display">Main display of the converted Result scene.</param>
        internal SongFeedbackPanel(Control display)
        {
            _panel = display.GetNode<Control>("SongFeedback");
            _songResult = display.GetNode<Control>("SongResult");
            _scoreIndicators = display.GetNode<Control>("Indicators");
            _feedbackEntry = _scoreIndicators.GetNode<Control>("FeedbackEntry");
            _feedbackEntryLabel = new SceneText(_feedbackEntry.GetNode<Label>("Label"));
            _backIcon = display.GetNode<Control>("Buttons/Button5/Image");
            _nextIcon = display.GetNode<Control>("Buttons/Button4/Image");
            _backLabel = new SceneText(display.GetNode<Label>("Buttons/Button5/BackLabel"));
            _nextLabel = new SceneText(display.GetNode<Label>("Buttons/Button4/NextLabel"));
            _status = new SceneText(_panel.GetNode<Label>("Status"));
            _likeOutline = _panel.GetNode<Control>("Like/SelectionOutline");
            _dislikeOutline = _panel.GetNode<Control>("Dislike/SelectionOutline");
            _clearButton = _panel.GetNode<Control>("CommentInput/Image");
            _commentInput = new SceneField(_panel.GetNode<Control>("CommentInput"), UpdateClearButton, "Image");
            SceneControls.Bind(_panel.GetNode<Control>("Like/RoundedMask"), () => SelectVote(1), onPress: true);
            SceneControls.Bind(_panel.GetNode<Control>("Dislike/RoundedMask"), () => SelectVote(-1), onPress: true);
        }

        /// <summary>Returns the token used by the ported result component.</summary>
        /// <returns>The scene cancellation token.</returns>
        private CancellationToken GetCancellationTokenOnDestroy()
        {
            return _lifetime.Token;
        }
#else
        [SerializeField] GameObject _panel = null!;
        [SerializeField] GameObject _songResult = null!;
        [SerializeField] GameObject _scoreIndicators = null!;
        [SerializeField] GameObject _feedbackEntry = null!;
        [SerializeField] TMP_Text _feedbackEntryLabel = null!;
        [SerializeField] CanvasGroup _scoreCanvasGroup = null!;
        [SerializeField] CanvasGroup _scoreIndicatorsCanvasGroup = null!;
        [SerializeField] CanvasGroup _feedbackCanvasGroup = null!;
        [SerializeField] Button _likeButton = null!;
        [SerializeField] Button _dislikeButton = null!;
        [SerializeField] GameObject _likeOutline = null!;
        [SerializeField] GameObject _dislikeOutline = null!;
        [SerializeField] TMP_InputField _commentInput = null!;
        [SerializeField] Button _clearButton = null!;
        [SerializeField] TMP_Text _status = null!;
        [SerializeField] GameObject _backIcon = null!;
        [SerializeField] GameObject _nextIcon = null!;
        [SerializeField] TMP_Text _backLabel = null!;
        [SerializeField] TMP_Text _nextLabel = null!;

        public bool IsOpen => _panel.activeSelf;
        /// <summary>Gets whether Unity still owns the feedback panel.</summary>
        private bool IsAlive => this != null;
#endif
        /// <summary>Gets whether the panel may be shown: the player may send and the server answers the interaction API.</summary>
        public bool IsAvailable { get; private set; }
        public bool IsFirstPlay { get; private set; }
        public bool IsBusy { get; private set; }

        public const float TRANSITION_DURATION_SEC = 0.4f;

        OnlineSongDetail? _song;
        bool _canSend;
        bool _loaded;
        bool _loading;
        int _vote;
        int _submittedVote;
        /// <summary>
        /// Whether the last vote request failed, so the server may or may not hold it; the next submit then sends the
        /// vote even when it equals <see cref="_submittedVote"/>.
        /// </summary>
        bool _isVoteUnconfirmed;
#if !GODOT
        MotionHandle _fade;

        void Awake()
        {
            _clearButton.onClick.AddListener(ClearComment);
            _commentInput.onValueChanged.AddListener(_ => UpdateClearButton());
            _commentInput.richText = false;
            ApplyInputFontToLabels();
        }

        /// <summary>
        /// Draws every label of the panel with the font of the comment input, so each label is taken from one atlas.
        /// </summary>
        /// <remarks>
        /// The labels are authored with the Japanese UI face, whose atlas has no glyph for 提, 继, 续, 评 and the other
        /// characters of the panel's own text. TMP renders such a character from the dynamic fallback atlases that the
        /// whole screen shares, so one short label mixes atlases: the submit label takes 交 from the static atlas and
        /// 提 from a fallback. A label that is generated again after another string rasterized a glyph into the same
        /// fallback atlas can then show that other glyph (the wrong character reported for the submit button). The
        /// comment input already uses the face that contains the panel's text, so the labels follow it and no label
        /// needs a fallback to be drawn.
        /// </remarks>
        internal void ApplyInputFontToLabels()
        {
            var source = _commentInput == null ? null : _commentInput.textComponent;
            if (source == null || source.font == null)
            {
                return;
            }
            var font = source.font;
            var material = source.fontSharedMaterial;
            foreach (var label in _panel.GetComponentsInChildren<TMP_Text>(true))
            {
                UseFont(label, font, material);
            }
            UseFont(_feedbackEntryLabel, font, material);
            UseFont(_backLabel, font, material);
            UseFont(_nextLabel, font, material);
            UseFont(_status, font, material);
        }

        /// <summary>Switches one label to the panel font, keeping its size, color and alignment.</summary>
        /// <param name="label">The label to switch; skipped when it is null or already uses the font.</param>
        /// <param name="font">The font asset the panel draws its text with.</param>
        /// <param name="material">The material of <paramref name="font"/>, or null to keep the default material of the font.</param>
        static void UseFont(TMP_Text? label, TMP_FontAsset font, Material? material)
        {
            if (label == null || label.font == font)
            {
                return;
            }
            label.font = font;
            if (material != null)
            {
                label.fontSharedMaterial = material;
            }
        }

#endif
        /// <summary>
        /// Prepares the panel for a played chart and offers it only when the server provides the chart interaction
        /// API, which is found by reading the counts of the chart.
        /// </summary>
        /// <param name="song">The chart that was played.</param>
        /// <param name="allowFeedback">Whether the result screen allows rating the chart, which it disallows in dan mode.</param>
        /// <returns>A task that completes when the availability of the panel is settled.</returns>
        public async UniTask InitAsync(ISongDetail song, bool allowFeedback)
        {
            _song = song as OnlineSongDetail;
            IsAvailable = false;
            IsFirstPlay = false;
            _canSend = allowFeedback && _song != null
                && MajEnv.Online.FindContext(_song.ServerInfo) is { IsLoggedIn: true, AuthMethod: not NetAuthMethodOption.None };
            if (_canSend)
            {
                // Ratings belong to the song/chart ID, shared by all its difficulties.
                // Capture this before saving the current result increments PlayCount.
                var history = ScoreManager.GetSongScores(song);
                var unplayedThroughExpert = history.Easy.PlayCount == 0 && history.Basic.PlayCount == 0
                    && history.Advance.PlayCount == 0 && history.Expert.PlayCount == 0;
                var unplayedThroughReMaster = unplayedThroughExpert && history.Master.PlayCount == 0
                    && history.ReMaster.PlayCount == 0;
                IsFirstPlay = unplayedThroughReMaster && history.UTAGE.PlayCount == 0;
            }
            SetVisible(false);
            if (!_canSend)
            {
                return;
            }
            // A server without GET maichart/{chartId}/interactsum has no votes or comments to show, so reading the
            // counts is also the check for the API; the counts are then reused when the panel opens.
            await LoadInteractionAsync();
            if (!IsAlive)
            {
                return;
            }
            IsAvailable = _loaded;
            SetVisible(false);
            RefreshControls();
        }

        public async UniTask OpenAsync()
        {
            if (!IsAvailable || IsOpen || IsBusy) return;
            await TransitionToFeedbackAsync();
            if (!_loaded && !_loading)
            {
                LoadInteractionAsync().Forget();
            }
        }

        async UniTask TransitionToFeedbackAsync()
        {
            var token = this.GetCancellationTokenOnDestroy();
            IsBusy = true;
            RefreshControls();
            try
            {
#if GODOT
                var duration = TRANSITION_DURATION_SEC / 2;
                // The feedback canvas is disabled until halfway through this transition.
                _fade = _panel.GetParent<Control>().CreateTween()
                    .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
                _fade.TweenMethod(Callable.From<float>(SetScoreAlpha), 1f, 0f, duration);
                _fade.TweenCallback(Callable.From(() =>
                {
                    SetVisible(true);
                    _panel.Modulate = new Color(_panel.Modulate, 0);
                }));
                _fade.TweenProperty(_panel, "modulate:a", 1f, duration);
                while (_fade.IsRunning())
                {
                    await PlayerSession.Instance.NextFrameAsync(token);
                }
#else
                _fade = LMotion.Create(1f, 0f, TRANSITION_DURATION_SEC / 2)
                    .WithEase(Ease.InOutSine)
                    .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                    .Bind(SetScoreAlpha);
                await _fade.ToUniTask(token);

                SetVisible(true);
                _feedbackCanvasGroup.alpha = 0;
                _fade = LMotion.Create(0f, 1f, TRANSITION_DURATION_SEC / 2)
                    .WithEase(Ease.InOutSine)
                    .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                    .Bind(alpha => _feedbackCanvasGroup.alpha = alpha);
                await _fade.ToUniTask(token);
#endif
            }
            finally
            {
#if GODOT
                _fade?.Kill();
                _fade = null;
#else
                _fade.TryCancel();
#endif
                IsBusy = false;
                if (IsAlive)
                {
                    RefreshControls();
                }
            }
        }

#if UNITY_EDITOR
        public UniTask PreviewFeedbackTransitionAsync()
        {
            if (Application.isPlaying || IsBusy) return UniTask.CompletedTask;
            SetVisible(false);
            // Exercise the runtime transition without changing eligibility or contacting the server.
            return TransitionToFeedbackAsync();
        }

        public void ResetFeedbackPreview()
        {
            if (Application.isPlaying) return;
            _fade.TryCancel();
            SetVisible(false);
        }
#endif

        void SetScoreAlpha(float alpha)
        {
#if GODOT
            _songResult.Modulate = new Color(_songResult.Modulate, alpha);
            _scoreIndicators.Modulate = new Color(_scoreIndicators.Modulate, alpha);
#else
            _scoreCanvasGroup.alpha = alpha;
            _scoreIndicatorsCanvasGroup.alpha = alpha;
#endif
        }

        public void SetVisible(bool visible)
        {
            _panel.SetActive(visible);
            _songResult.SetActive(!visible);
            _scoreIndicators.SetActive(!visible);
            _feedbackEntry.SetActive(!visible && IsAvailable && !IsFirstPlay);
            _feedbackEntryLabel.text = "MAJTEXT_FEEDBACK_OPEN".i18n();
            SetScoreAlpha(1);
#if GODOT
            _panel.Modulate = new Color(_panel.Modulate, 1);
#else
            _feedbackCanvasGroup.alpha = 1;
#endif
            _backIcon.SetActive(!visible);
            _backLabel.gameObject.SetActive(visible);
            _backLabel.text = "MAJTEXT_FEEDBACK_BACK".i18n();
            _nextIcon.SetActive(!visible && !IsAvailable);
            _nextLabel.gameObject.SetActive(visible || IsAvailable);
            _nextLabel.text = (visible ? "MAJTEXT_FEEDBACK_SUBMIT" : "MAJTEXT_FEEDBACK_NEXT").i18n();
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                _backLabel.text = "返回";
                _nextLabel.text = visible ? "提交" : "继续";
            }
#endif
            if (!visible) _commentInput.DeactivateInputField();
        }

        /// <summary>Loads the current vote of the user on the song from <c>GET maichart/{chartId}/interactsum</c>.</summary>
        /// <returns>A task that completes when the vote was loaded or the failure was shown.</returns>
        async UniTask LoadInteractionAsync()
        {
            _loading = true;
            _status.text = "MAJTEXT_FEEDBACK_LOADING".i18n();
            RefreshControls();
            var token = this.GetCancellationTokenOnDestroy();
            try
            {
                var response = await _song!.Activity.GetSummaryAsync(token, forceRefresh: true);
#if GODOT
                await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
                await UniTask.SwitchToMainThread(token);
#endif
                if (response is not InteractionSummary summary)
                {
                    _status.text = "MAJTEXT_FEEDBACK_LOAD_FAILED".i18n();
                    return;
                }
                _loaded = true;
                _vote = Math.Sign(summary.MyVote);
                _submittedVote = _vote;
                _isVoteUnconfirmed = false;
                _status.text = "";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e)
            {
#if GODOT
                await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread);
#else
                await UniTask.SwitchToMainThread();
#endif
                if (IsAlive)
                {
                    _status.text = "MAJTEXT_FEEDBACK_LOAD_FAILED".i18n();
                }
                MajDebug.LogException(e);
            }
            finally
            {
#if GODOT
                await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread);
#else
                await UniTask.SwitchToMainThread();
#endif
                _loading = false;
                if (IsAlive)
                {
                    RefreshControls();
                }
            }
        }

        public void SelectVote(int vote)
        {
            var readyToVote = !IsBusy && !_loading && _loaded && _canSend;
            if (!readyToVote || (vote != 1 && vote != -1))
            {
                return;
            }
            _vote = _vote == vote ? 0 : vote;
            RefreshControls();
        }

        /// <summary>
        /// Sends the vote when it changed or its last request failed, then the comment when one was written. The vote
        /// states the wanted result, so it is safe to send again; the comment is sent once.
        /// </summary>
        /// <returns>True when nothing is left to send and the result screen may continue; false while busy or after a failure.</returns>
        public async UniTask<bool> SubmitAsync()
        {
            if (IsBusy || _loading) return false;
            if (!_canSend) return true;
            if (!_loaded)
            {
                await LoadInteractionAsync();
                return false;
            }
            var vote = _vote;
            var comment = _commentInput.text.Trim();
            var sendsVote = vote != _submittedVote || _isVoteUnconfirmed;
            if (!sendsVote && comment.Length == 0)
            {
                return true;
            }

            IsBusy = true;
            _commentInput.DeactivateInputField();
            _status.text = "MAJTEXT_FEEDBACK_SENDING".i18n();
            RefreshControls();
            var token = this.GetCancellationTokenOnDestroy();
            try
            {
                if (sendsVote)
                {
                    // A failed response does not prove that the server rejected the vote, so it stays unconfirmed.
                    _isVoteUnconfirmed = true;
                    var response = await _song!.Activity.VoteAsync(vote, token);
#if GODOT
                    await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
                    await UniTask.SwitchToMainThread(token);
#endif
                    if (!response.IsSuccess)
                    {
                        ShowFailure(response.StatusCode);
                        return false;
                    }
                    _submittedVote = vote;
                    _isVoteUnconfirmed = false;
                }
                if (comment.Length != 0)
                {
                    var response = await _song!.Activity.PostCommentAsync(comment, token);
#if GODOT
                    await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
                    await UniTask.SwitchToMainThread(token);
#endif
                    if (!response.IsSuccess)
                    {
                        ShowFailure(response.StatusCode);
                        return false;
                    }
                }
                _commentInput.text = "";
                return true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
            catch (Exception e)
            {
#if GODOT
                await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread);
#else
                await UniTask.SwitchToMainThread();
#endif
                if (IsAlive)
                {
                    ShowFailure(null);
                }
                MajDebug.LogException(e);
                return false;
            }
            finally
            {
#if GODOT
                await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread);
#else
                await UniTask.SwitchToMainThread();
#endif
                IsBusy = false;
                if (IsAlive)
                {
                    RefreshControls();
                }
            }
        }

        void ShowFailure(HttpStatusCode? code)
        {
            _status.text = (code == HttpStatusCode.Unauthorized
                ? "MAJTEXT_LOGIN_SESSION_EXPIRED" : "MAJTEXT_FEEDBACK_FAILED").i18n();
        }

        void RefreshControls()
        {
            var editable = _canSend && _loaded && !IsBusy && !_loading;
#if !GODOT
            _feedbackCanvasGroup.interactable = editable;
            _feedbackCanvasGroup.blocksRaycasts = editable;
            _likeButton.interactable = editable;
            _dislikeButton.interactable = editable;
#endif
            _commentInput.interactable = editable;
            _likeOutline.SetActive(_vote == 1);
            _dislikeOutline.SetActive(_vote == -1);
            UpdateClearButton();
        }

        void UpdateClearButton()
        {
#if GODOT
            var wasActive = _clearButton.Visible;
            _clearButton.SetActive(!string.IsNullOrEmpty(_commentInput.text));
            var tint = _commentInput.interactable ? Colors.White : s_disabledTint;
            var isSettled = tint == _clearTint;
            _clearTint = tint;
            if (!wasActive || !_clearButton.Visible)
            {
                // A Selectable applies its state immediately when it is enabled.
                _clearFade?.Kill();
                _clearButton.Modulate = tint;
            }
            else if (!isSettled)
            {
                _clearFade?.Kill();
                _clearFade = _panel.CreateTween();
                _clearFade.TweenProperty(_clearButton, "modulate", tint, TintDuration);
            }
#else
            _clearButton.gameObject.SetActive(!string.IsNullOrEmpty(_commentInput.text));
            _clearButton.interactable = _commentInput.interactable;
#endif
        }

        public void ClearComment()
        {
            if (!_commentInput.interactable) return;
            _commentInput.text = "";
            FocusComment();
        }

        void FocusComment()
        {
#if GODOT
            _commentInput.Focus();
#else
            if (!_commentInput.interactable || _commentInput.isFocused) return;
            _commentInput.Select();
            _commentInput.ActivateInputField();
            _commentInput.MoveTextEnd(false);
#endif
        }

        private void OnDisable()
        {
            _actions.CancelAll();
        }

        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            _actions.CancelAll();
        }

        /// <inheritdoc/>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            // Track each region even while loading so an existing hold cannot vote on becoming ready.
            var like = context.TryConsume(_actions.Like, UiTrigger.Pressed);
            var dislike = context.TryConsume(_actions.Dislike, UiTrigger.Pressed);
            if (!IsOpen || IsBusy)
            {
                return;
            }
            if (like)
            {
                SelectVote(1);
            }
            else if (dislike)
            {
                SelectVote(-1);
            }
            if (context.TryConsume(_actions.Clear, UiTrigger.Pressed))
            {
                ClearComment();
            }
            else if (context.TryConsume(_actions.Focus, UiTrigger.Pressed))
            {
                FocusComment();
            }
        }

#if GODOT
        /// <summary>Cancels the transition and all requests when leaving the result scene.</summary>
        public void Dispose()
        {
            _actions.CancelAll();
            _lifetime.Cancel();
            _fade?.Kill();
            _clearFade?.Kill();
            _lifetime.Dispose();
        }
#else
        void OnDestroy()
        {
            _fade.TryCancel();
            if (_clearButton != null)
            {
                _clearButton.onClick.RemoveListener(ClearComment);
            }
        }
#endif
    }
}
