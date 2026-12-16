using Cysharp.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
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
    public class OnlineInteractionSender : MonoBehaviour
    {
        /// <summary>The immediate score-submit action on the D4 and A3 sensors.</summary>
        private readonly UiActionBinding _submitInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.D4, SensorArea.A3);

        /// <summary>The frame number of the last dispatched input frame.</summary>
        private ulong _lastInputFrame;

        /// <summary>The input generation of the last dispatched input frame.</summary>
        private uint _lastInputGeneration;

        /// <summary>Whether an input frame has been dispatched to this component.</summary>
        private bool _hasInputFrame;

        [SerializeField]
        [FormerlySerializedAs("scoreUploadIndicator")]
        private ScoreUploadIndicator _scoreUploadIndicator;

        private OnlineSongDetail? _onlineDetail;
        private OnlineMaiScore? _score;

        private bool _isLocalOrGuest = false;
        private bool _isInited = false;
        private bool _isScorePosted = false;

        private readonly AsyncLock _sendScoreLock = new();
        private readonly CancellationTokenSource _cts = new();

        /// <summary>Prepares one online score for manual submission within this component's lifetime.</summary>
        /// <param name="song">The chart that was played.</param>
        /// <param name="score">The online submission, or null for a local chart.</param>
        public void Init(ISongDetail song, OnlineMaiScore? score)
        {
            if (song is not OnlineSongDetail onlineDetail)
            {
                _isLocalOrGuest = true;
                return;
            }

            var serverInfo = onlineDetail.ServerInfo;
            if (serverInfo is null || serverInfo.RuntimeConfig.AuthMethod == NetAuthMethodOption.None)
            {
                _isLocalOrGuest = true;
                return;
            }
            _isInited = true;
            _score = score;
            _onlineDetail = onlineDetail;
        }
        /// <summary>Cancels the pending submit input when the result screen is disabled.</summary>
        internal void CancelInput()
        {
            _submitInput.Cancel();
            _hasInputFrame = false;
        }

        /// <summary>Processes the published frame for the manual score-submit gesture.</summary>
        /// <param name="frame">The published input frame.</param>
        internal void OnPreUpdate(in UiInputFrame frame)
        {
            if (!_isInited || _onlineDetail is null || _isLocalOrGuest || !frame.IsValid)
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
            if (!_isScorePosted && !MajInstances.GameManager.SystemSettings.Mod.IsAnyModActive() &&
                _submitInput.Sample(frame).PressedThisFrame)
            {
                _ = SendScoreAsync();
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
                    var rsp = await Online.MaiChart.PostScoreAsync(_onlineDetail, _score, token);
                    await UniTask.SwitchToMainThread();

                    if (rsp.IsSuccessfully)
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
