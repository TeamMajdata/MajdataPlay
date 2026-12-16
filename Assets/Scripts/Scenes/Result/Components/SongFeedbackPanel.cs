using System;
using System.Net;
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Scenes.Result.Components
{
    public sealed class SongFeedbackPanel : MonoBehaviour
    {
        /// <summary>The held like sensor.</summary>
        private readonly UiActionBinding _likeInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.C);

        /// <summary>The merged dislike sensor region.</summary>
        private readonly UiActionBinding _dislikeInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.B2, SensorArea.B3, SensorArea.E3);

        /// <summary>The comment clear sensor.</summary>
        private readonly UiActionBinding _clearInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.A3);

        /// <summary>The comment focus sensor region.</summary>
        private readonly UiActionBinding _focusInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.B4, SensorArea.B5, SensorArea.E4, SensorArea.E5, SensorArea.E6, SensorArea.D4);

        /// <summary>The frame number of the last dispatched input frame.</summary>
        private ulong _lastInputFrame;

        /// <summary>The input generation of the last dispatched input frame.</summary>
        private uint _lastInputGeneration;

        /// <summary>Whether an input frame has been dispatched to this panel.</summary>
        private bool _hasInputFrame;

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
        bool _likeHeld;
        bool _dislikeHeld;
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
                && _song.ServerInfo.RuntimeConfig.IsLoggedIn
                && _song.ServerInfo.RuntimeConfig.AuthMethod != NetAuthMethodOption.None;
            if (_canSend)
            {
                // Ratings belong to the song/chart ID, shared by all its difficulties.
                // Capture this before saving the current result increments PlayCount.
                var history = ScoreManager.GetSongScores(song);
                IsFirstPlay = history.Easy.PlayCount == 0 && history.Basic.PlayCount == 0
                    && history.Advance.PlayCount == 0 && history.Expert.PlayCount == 0
                    && history.Master.PlayCount == 0 && history.ReMaster.PlayCount == 0
                    && history.UTAGE.PlayCount == 0;
            }
            SetVisible(false);
            if (!_canSend)
            {
                return;
            }
            // A server without GET maichart/{chartId}/interactsum has no votes or comments to show, so reading the
            // counts is also the check for the API; the counts are then reused when the panel opens.
            await LoadInteractionAsync();
            if (this == null)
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
            }
            finally
            {
                _fade.TryCancel();
                IsBusy = false;
                if (this != null) RefreshControls();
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
            _scoreCanvasGroup.alpha = alpha;
            _scoreIndicatorsCanvasGroup.alpha = alpha;
        }

        public void SetVisible(bool visible)
        {
            _panel.SetActive(visible);
            _songResult.SetActive(!visible);
            _scoreIndicators.SetActive(!visible);
            _feedbackEntry.SetActive(!visible && IsAvailable && !IsFirstPlay);
            _feedbackEntryLabel.text = "MAJTEXT_FEEDBACK_OPEN".i18n();
            SetScoreAlpha(1);
            _feedbackCanvasGroup.alpha = 1;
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
                var response = await Online.MaiChart.GetInteractSummaryAsync(_song!, token, forceRefresh: true);
                await UniTask.SwitchToMainThread(token);
                if (response is not MajNetChartInteractSummary summary)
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
                await UniTask.SwitchToMainThread();
                if (this != null) _status.text = "MAJTEXT_FEEDBACK_LOAD_FAILED".i18n();
                MajDebug.LogException(e);
            }
            finally
            {
                await UniTask.SwitchToMainThread();
                _loading = false;
                if (this != null) RefreshControls();
            }
        }

        public void SelectVote(int vote)
        {
            if (IsBusy || _loading || !_loaded || !_canSend || (vote != 1 && vote != -1)) return;
            _vote = _vote == vote ? 0 : vote;
            RefreshControls();
        }

        void UpdateVoteSensors(bool likeHeld, bool dislikeHeld)
        {
            var likePressed = likeHeld && !_likeHeld;
            var dislikePressed = dislikeHeld && !_dislikeHeld;
            _likeHeld = likeHeld;
            _dislikeHeld = dislikeHeld;

            // Keep tracking held contacts while hidden/loading so enabling feedback cannot vote.
            if (!IsOpen || IsBusy || _loading) return;
            if (likePressed) SelectVote(1);
            else if (dislikePressed) SelectVote(-1);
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
                    var response = await Online.MaiChart.VoteAsync(_song!, vote, token);
                    await UniTask.SwitchToMainThread(token);
                    if (!response.IsSuccessfully)
                    {
                        ShowFailure(response.StatusCode);
                        return false;
                    }
                    _submittedVote = vote;
                    _isVoteUnconfirmed = false;
                }
                if (comment.Length != 0)
                {
                    var response = await Online.MaiChart.PostCommentAsync(_song!, comment, token);
                    await UniTask.SwitchToMainThread(token);
                    if (!response.IsSuccessfully)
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
                await UniTask.SwitchToMainThread();
                if (this != null) ShowFailure(null);
                MajDebug.LogException(e);
                return false;
            }
            finally
            {
                await UniTask.SwitchToMainThread();
                IsBusy = false;
                if (this != null)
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
            _feedbackCanvasGroup.interactable = editable;
            _feedbackCanvasGroup.blocksRaycasts = editable;
            _likeButton.interactable = editable;
            _dislikeButton.interactable = editable;
            _commentInput.interactable = editable;
            _likeOutline.SetActive(_vote == 1);
            _dislikeOutline.SetActive(_vote == -1);
            UpdateClearButton();
        }

        void UpdateClearButton()
        {
            _clearButton.gameObject.SetActive(!string.IsNullOrEmpty(_commentInput.text));
            _clearButton.interactable = _commentInput.interactable;
        }

        public void ClearComment()
        {
            if (!_commentInput.interactable) return;
            _commentInput.text = "";
            FocusComment();
        }

        void FocusComment()
        {
            if (!_commentInput.interactable || _commentInput.isFocused) return;
            _commentInput.Select();
            _commentInput.ActivateInputField();
            _commentInput.MoveTextEnd(false);
        }

        /// <summary>Cancels the panel's input bindings, treating held contacts as old until they release.</summary>
        internal void CancelInput()
        {
            _likeInput.Cancel();
            _dislikeInput.Cancel();
            _clearInput.Cancel();
            _focusInput.Cancel();
            _hasInputFrame = false;
            _likeHeld = InputManager.CheckSensorStatusInThisFrame(SensorArea.C, SwitchStatus.On);
            _dislikeHeld =
                InputManager.CheckSensorStatusInThisFrame(SensorArea.B2, SwitchStatus.On) ||
                InputManager.CheckSensorStatusInThisFrame(SensorArea.B3, SwitchStatus.On) ||
                InputManager.CheckSensorStatusInThisFrame(SensorArea.E3, SwitchStatus.On);
        }

        /// <summary>Processes the published frame for vote, clear and focus actions.</summary>
        /// <param name="frame">The published input frame.</param>
        internal void OnPreUpdate(in UiInputFrame frame)
        {
            if (!frame.IsValid)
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

            // Mouse and touchscreen presses already enter this same sensor pipeline.
            // Merge the entire dislike region before detecting its press edge.
            // Cancelled bindings hide old held contacts until they release, which also resynchronizes
            // these two held trackers without a special skipped frame.
            UpdateVoteSensors(_likeInput.Sample(frame).IsPressed, _dislikeInput.Sample(frame).IsPressed);
            if (!IsOpen || IsBusy)
            {
                return;
            }
            // A3 here is the touch sensor over the input's clear icon, not cabinet button 3.
            if (_clearInput.Sample(frame).PressedThisFrame)
            {
                ClearComment();
            }
            else if (_focusInput.Sample(frame).PressedThisFrame)
            {
                FocusComment();
            }
        }

        void OnDestroy()
        {
            _fade.TryCancel();
            _likeInput.Cancel();
            _dislikeInput.Cancel();
            _clearInput.Cancel();
            _focusInput.Cancel();
        }
    }
}
