using Cysharp.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Diagnostics;
using System;
using MajdataPlay.Scenes.Result.Components.Indicators;
using Nito.AsyncEx;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
#if GODOT
using MajdataPlay.GodotPlayer;
#else
using UnityEngine;
using UnityEngine.Serialization;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Result.Components
{
#if GODOT
    internal sealed class OnlineInteractionSender : IDisposable, IUiInputHandler
#else
    public class OnlineInteractionSender : MonoBehaviour, IUiInputHandler
#endif
    {
        /// <summary>The immediate score-submit action on the D4 and A3 sensors.</summary>
        private readonly UiActionBinding _submitInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.D4, SensorArea.A3);

#if GODOT
        /// <summary>Initializes the converted indicator for this result.</summary>
        /// <param name="indicator">The scene's upload indicator.</param>
        internal OnlineInteractionSender(ScoreUploadIndicator indicator)
        {
            _scoreUploadIndicator = indicator;
        }

        /// <summary>The current automatic or manual submission observed before advancing.</summary>
        internal Task Pending { get; private set; } = Task.CompletedTask;
#else
        [SerializeField]
        [FormerlySerializedAs("scoreUploadIndicator")]
#endif
        private ScoreUploadIndicator _scoreUploadIndicator;

        private OnlineSongDetail? _onlineDetail;
        private MaiScore? _score;

        /// <summary>The difficulty played, retained for older score routes.</summary>
        private ChartLevel _level;

        private bool _isLocalOrGuest = false;
        private bool _isInited = false;
        private bool _isScorePosted = false;

        private readonly AsyncLock _sendScoreLock = new();
        private readonly CancellationTokenSource _cts = new();

        /// <summary>Prepares one online score for manual submission within this component's lifetime.</summary>
        /// <param name="song">The chart that was played.</param>
        /// <param name="score">The online submission, or null for a local chart.</param>
        /// <param name="level">The played difficulty, independent of later UI selection.</param>
        public void Init(ISongDetail song, MaiScore? score, ChartLevel level)
        {
            if (song is not OnlineSongDetail onlineDetail)
            {
                _isLocalOrGuest = true;
                return;
            }

            var serverInfo = onlineDetail.ServerInfo;
            if (serverInfo is null || !MajEnv.Online.HasSignInMethod(serverInfo))
            {
                _isLocalOrGuest = true;
                return;
            }
            _isInited = true;
            _score = score;
            _level = level;
            _onlineDetail = onlineDetail;
        }

        private void OnDisable()
        {
            _submitInput.Cancel();
        }

        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            _submitInput.Cancel();
        }

        /// <inheritdoc/>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            if (!_isInited || _onlineDetail is null || _isLocalOrGuest || _isScorePosted)
            {
                return;
            }
#if GODOT
            if (!MajEnv.SystemSettings.Mod.IsAnyModActive() && Pending.IsCompleted &&
#else
            if (!MajInstances.GameManager.SystemSettings.Mod.IsAnyModActive() &&
#endif
                context.TryConsume(_submitInput, UiTrigger.Pressed))
            {
#if GODOT
                Pending = SendScoreAsync(_cts.Token);
                PlayerSession.Instance.TrackSelectionTask(Pending, _cts.Token);
#else
                SendScoreAsync(_cts.Token).AsUniTask().Forget();
#endif
            }
        }

#if GODOT
        /// <summary>Cancels pending interaction on leaving the source screen.</summary>
        public void Dispose()
#else
        private void OnDestroy()
#endif
        {
            _submitInput.Cancel();
            _cts.Cancel();
#if GODOT
            _cts.Dispose();
#endif
        }

        public async Task SendScoreAsync(CancellationToken token = default)
        {
            if (!_isInited || _onlineDetail is null || _score is null || _isScorePosted || _isLocalOrGuest)
            {
                return;
            }
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token, _cts.Token);
            token = cts.Token;
            await using (UniTask.ReturnToCurrentSynchronizationContext())
            {
                using (await _sendScoreLock.LockAsync(token))
                {
                    if (_isScorePosted)
                    {
                        return;
                    }
#if GODOT
                    await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
                    await UniTask.SwitchToMainThread();
#endif
                    _scoreUploadIndicator.SetUploading();
                    _scoreUploadIndicator.SetText("MAJTEXT_SCORE_SENDING".i18n());
                    await UniTask.SwitchToThreadPool();
                    MajdataNet.Client.ApiResult rsp;
                    try
                    {
                        rsp = await _onlineDetail.Activity.SubmitScoreAsync(_score, _level, token);
                    }
                    catch (Exception e) when (e is ArgumentException or FormatException)
                    {
                        MajDebug.LogWarning("Network", "[Result] The score or its chart identifier is invalid.");
#if GODOT
                        await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
                        await UniTask.SwitchToMainThread(token);
#endif
                        _scoreUploadIndicator.SetError();
                        _scoreUploadIndicator.SetText("MAJTEXT_SCORE_FAILED".i18n());
                        return;
                    }
#if GODOT
                    await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
                    await UniTask.SwitchToMainThread(token);
#endif

                    if (rsp.IsSuccess)
                    {
                        _scoreUploadIndicator.SetText("MAJTEXT_SCORE_SENDED".i18n());
                        _scoreUploadIndicator.SetSuccess();
                        _isScorePosted = true;
                    }
                    else
                    {
                        _scoreUploadIndicator.SetError();
                        if (rsp.StatusCode is HttpStatusCode.Unauthorized)
                        {
                            _scoreUploadIndicator.SetText("MAJTEXT_LOGIN_SESSION_EXPIRED".i18n());
                        }
                        else
                        {
                            _scoreUploadIndicator.SetText("MAJTEXT_SCORE_FAILED".i18n());
                        }
                    }
                }
            }
        }
    }
}
