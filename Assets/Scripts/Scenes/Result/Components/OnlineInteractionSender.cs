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
using UnityEngine;
using UnityEngine.Serialization;
#nullable enable
namespace MajdataPlay.Scenes.Result.Components
{
    public class OnlineInteractionSender : MonoBehaviour, IUiInputHandler
    {
        /// <summary>The immediate score-submit action on the D4 and A3 sensors.</summary>
        private readonly UiActionBinding _submitInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.D4, SensorArea.A3);

        [SerializeField]
        [FormerlySerializedAs("scoreUploadIndicator")]
        private ScoreUploadIndicator _scoreUploadIndicator;

        private OnlineSongDetail? _onlineDetail;
        private MaiScore? _score;

        /// <summary>The difficulty played, retained for older score routes.</summary>
        private ChartLevel _level;

        /// <summary>The play's IO events, kept so that a manual retry sends them again, or null without a complete recording.</summary>
        private ReadOnlyMemory<InputRecord>? _inputRecords;

        private bool _isLocalOrGuest = false;
        private bool _isInited = false;
        private bool _isScorePosted = false;

        private readonly AsyncLock _sendScoreLock = new();
        private readonly CancellationTokenSource _cts = new();

        /// <summary>Prepares one online score for manual submission within this component's lifetime.</summary>
        /// <param name="song">The chart that was played.</param>
        /// <param name="score">The online submission, or null for a local chart.</param>
        /// <param name="level">The played difficulty, independent of later UI selection.</param>
        /// <param name="inputRecords">The play's IO events sent with the score, or null when there is no complete recording.</param>
        public void Init(ISongDetail song, MaiScore? score, ChartLevel level, ReadOnlyMemory<InputRecord>? inputRecords)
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
            _inputRecords = inputRecords;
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
            if (!MajInstances.GameManager.SystemSettings.Mod.IsAnyModActive() &&
                context.TryConsume(_submitInput, UiTrigger.Pressed))
            {
                SendScoreAsync(_cts.Token).AsUniTask().Forget();
            }
        }

        private void OnDestroy()
        {
            _submitInput.Cancel();
            _cts.Cancel();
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
                    await UniTask.SwitchToMainThread();
                    _scoreUploadIndicator.SetUploading();
                    _scoreUploadIndicator.SetText("MAJTEXT_SCORE_SENDING".i18n());
                    await UniTask.SwitchToThreadPool();
                    MajdataNet.Client.ApiResult rsp;
                    try
                    {
                        rsp = await _onlineDetail.Activity.SubmitScoreAsync(_score, _level, _inputRecords, token);
                    }
                    catch (Exception e) when (e is ArgumentException or FormatException)
                    {
                        MajDebug.LogWarning("Network", "[Result] The score or its chart identifier is invalid.");
                        await UniTask.SwitchToMainThread(token);
                        _scoreUploadIndicator.SetError();
                        _scoreUploadIndicator.SetText("MAJTEXT_SCORE_FAILED".i18n());
                        return;
                    }
                    await UniTask.SwitchToMainThread(token);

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
