using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.Net;
#if GODOT
using MajdataPlay.GodotPlayer;
using Godot;
#endif
using MajdataNet.Client.Models;
using System;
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
    internal sealed class OnlineInfoDisplayer
    {
        /// <summary>The exported interaction container.</summary>
        private readonly Control GameObject;

        /// <summary>Server counters in the order shown by the source scene.</summary>
        private readonly SceneText _likeCountDisplayer, _playCountDisplayer, _commentCountDisplayer;

        /// <summary>The current live comment and author.</summary>
        private readonly SceneText _commentTextDisplayer;

        /// <summary>Panel shown during comment rotation.</summary>
        private readonly Control _commentBox;

        /// <summary>The icon reflecting the current vote.</summary>
        private readonly SceneImage _thumbUpImage;

        /// <summary>Vote colors serialized by the original component.</summary>
        private readonly Color _thumbUpGoldColor, _thumbUpGreenColor, _thumbUpNormalColor;

        /// <summary>Connects the original activity fetcher to the exported hierarchy.</summary>
        /// <param name="root">The interaction and comment container.</param>
        internal OnlineInfoDisplayer(Control root)
        {
            GameObject = root;
            var counts = root.GetNode<Control>("OnlineInteraction");
            _likeCountDisplayer = new SceneText(counts.GetNode<Label>("Thumb/Text"));
            _playCountDisplayer = new SceneText(counts.GetNode<Label>("Play/Text"));
            _commentCountDisplayer = new SceneText(counts.GetNode<Label>("Comment/Text"));
            _commentBox = root.GetNode<Control>("CommentBox");
            _commentTextDisplayer = new SceneText(_commentBox.GetNode<Label>("Comment"));
            _thumbUpImage = new SceneImage(counts.GetNode<TextureRect>("Thumb"));
            _thumbUpGoldColor = root.GetMeta("thumbUpGoldColor").AsColor();
            _thumbUpGreenColor = root.GetMeta("thumbUpGreenColor").AsColor();
            _thumbUpNormalColor = root.GetMeta("thumbUpNormalColor").AsColor();
            root.Hide();
        }
#else
    public class OnlineInfoDisplayer : MajComponent
    {
        [SerializeField]
        [FormerlySerializedAs("likeCountDisplayer")]
        TextMeshProUGUI _likeCountDisplayer;

        [SerializeField]
        [FormerlySerializedAs("playCountDisplayer")]
        TextMeshProUGUI _playCountDisplayer;

        [SerializeField]
        [FormerlySerializedAs("commentCountDisplayer")]
        TextMeshProUGUI _commentCountDisplayer;

        [SerializeField]
        [FormerlySerializedAs("commentTextDisplayer")]
        TextMeshProUGUI _commentTextDisplayer;

        [SerializeField]
        [FormerlySerializedAs("commentBox")]
        GameObject _commentBox;

        [SerializeField]
        [FormerlySerializedAs("thumbUpImage")]
        Image _thumbUpImage;

        [SerializeField]
        [FormerlySerializedAs("thumbUpGoldColor")]
        Color _thumbUpGoldColor;

        [SerializeField]
        [FormerlySerializedAs("thumbUpGreenColor")]
        Color _thumbUpGreenColor;

        [SerializeField]
        [FormerlySerializedAs("thumbUpNormalColor")]
        Color _thumbUpNormalColor;


#endif
        /// <summary>Shows the online counts and comments of a song, or hides the displayer for a local song.</summary>
        /// <param name="songDetail">The selected song.</param>
        /// <param name="loadDelayMS">The delay before the requests, so quickly skipped songs send none.</param>
        /// <param name="token">The token canceling the requests and the comment rotation, for example when another song is selected.</param>
        public void SetSongDetail(ISongDetail songDetail, int loadDelayMS = 0, CancellationToken token = default)
        {
            if (!songDetail.IsOnline)
            {
                GameObject.SetActive(false);
                return;
            }
            GameObject.SetActive(true);
            _likeCountDisplayer.text = "--";
            _playCountDisplayer.text = "--";
            _commentCountDisplayer.text = "--";
            _commentBox.SetActive(false);
#if GODOT
            var operation = RefreshContentAsync((OnlineSongDetail)songDetail, loadDelayMS, token);
            PlayerSession.Instance.TrackSelectionTask(operation.AsTask(), token);
#else
            _ = RefreshContentAsync((OnlineSongDetail)songDetail, loadDelayMS, token);
#endif
        }
        /// <summary>
        /// Shows the score, plays and comment count of a song, then rotates its live top-level comments in the
        /// <see cref="CommentSort.Best"/> order, five seconds each.
        /// </summary>
        /// <param name="detail">The online song.</param>
        /// <param name="loadDelayMS">The delay before the requests.</param>
        /// <param name="token">The token canceling the requests and the rotation.</param>
        /// <returns>A task that completes when every comment was shown or a request failed.</returns>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was canceled.</exception>
        async ValueTask RefreshContentAsync(OnlineSongDetail detail, int loadDelayMS, CancellationToken token = default)
        {
            await UniTask.SwitchToThreadPool();
            await Task.Delay(loadDelayMS, token);
            var summary = await RequestAsync(() => detail.Activity.GetSummaryAsync(token), token);

#if GODOT
            await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
            await UniTask.SwitchToMainThread(token);
#endif
            if (summary is not InteractionSummary counts)
            {
                return;
            }
            _likeCountDisplayer.text = counts.Score.ToString();
            _playCountDisplayer.text = counts.Plays.ToString();
            _commentCountDisplayer.text = counts.Comments.ToString();

            if (counts.MyVote > 0)
            {
                _thumbUpImage.color = _thumbUpGreenColor;
            }
            else if (counts.Score > 5)
            {
                _thumbUpImage.color = _thumbUpGoldColor;
            }
            else
            {
                _thumbUpImage.color = _thumbUpNormalColor;
            }

            if (counts.Comments == 0)
            {
                return;
            }
            var page = await RequestAsync(() => detail.Activity.GetCommentsAsync(token: token), token);
#if GODOT
            await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
#else
            await UniTask.SwitchToMainThread(token);
#endif
            if (page is not CommentPage comments)
            {
                return;
            }
            _commentBox.SetActive(true);
            foreach (var comment in comments.Items)
            {
                // A deleted comment with replies stays in the thread as a placeholder without author or text.
                if (comment.Deleted || comment.Removed)
                {
                    continue;
                }
                var text = comment.Author + $"{"MAJTEXT_SAY".i18n()}\n" + comment.Body + "\n";
                _commentTextDisplayer.text = text;
#if GODOT
                await Task.Delay(5000, token);
#else
                await UniTask.Delay(5000, cancellationToken: token);
#endif
                token.ThrowIfCancellationRequested();
            }
            _commentBox.SetActive(false);
        }
        /// <summary>Runs an online request on the thread pool and logs its failures other than cancellation.</summary>
        /// <typeparam name="T">The type of the response.</typeparam>
        /// <param name="request">The request.</param>
        /// <param name="token">The token canceling the request.</param>
        /// <returns>The response, or null when the request failed or was canceled.</returns>
        async ValueTask<T?> RequestAsync<T>(Func<ValueTask<T?>> request, CancellationToken token) where T : class
        {
            try
            {
                await UniTask.SwitchToThreadPool();
                var response = await request();
                token.ThrowIfCancellationRequested();
                return response;
            }
            catch (Exception ex)
            {
                if (ex is HttpException e)
                {
                    if (e.ErrorCode != HttpErrorCode.Canceled)
                    {
                        MajDebug.LogException(ex);
                    }
                }
                else if (ex is not OperationCanceledException)
                {
                    MajDebug.LogException(ex);
                }
            }
            return null;
        }
    }
}