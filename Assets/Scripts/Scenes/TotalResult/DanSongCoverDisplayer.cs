using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.Drawing;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace MajdataPlay.Scenes.TotalResult
{
    internal class DanSongCoverDisplayer : MajBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("titleDisplayer")]
        TextMeshProUGUI _titleDisplayer;

        [SerializeField]
        [FormerlySerializedAs("artistDisplayer")]
        TextMeshProUGUI _artistDisplayer;

        [SerializeField]
        [FormerlySerializedAs("achievementDisplayer")]
        TextMeshProUGUI _achievementDisplayer;

        [SerializeField]
        [FormerlySerializedAs("levelDisplayer")]
        TextMeshProUGUI _levelDisplayer;

        [SerializeField]
        [FormerlySerializedAs("coverDisplayer")]
        Image _coverDisplayer;

        [SerializeField]
        [FormerlySerializedAs("levelColorDisplayer")]
        Image _levelColorDisplayer;

        [SerializeField]
        [FormerlySerializedAs("levelRingColorDisplayer")]
        Image _levelRingColorDisplayer;

        [SerializeField]
        [FormerlySerializedAs("loadingIndicator")]
        GameObject _loadingIndicator;

        /// <summary>Delays an uncached cover request, matching the settle delay the song list waits before loading.</summary>
        private const int CoverLoadDelayMilliseconds = 250;

        /// <summary>Cancels the cover request of a replaced binding or of this destroyed displayer.</summary>
        private CancellationTokenSource _cts = new();

        /// <summary>Cancels a cover request that outlives this displayer.</summary>
        void OnDestroy()
        {
            _cts.Cancel();
            _cts.Dispose();
        }

        /// <summary>Binds one song's result and loads its compressed cover the way the song list does.</summary>
        /// <param name="songDetail">The song represented by this row.</param>
        /// <param name="level">The chart level the dan course plays for that song.</param>
        /// <param name="result">The round result, or null when the round has no result.</param>
        /// <param name="token">Cancels the cover request with the owning scene.</param>
        public void SetSongDetail(ISongDetail songDetail, ChartLevel level, GameResult? result, CancellationToken token = default)
        {
            _levelColorDisplayer.color = RuntimeDatabase.DifficultyColors[(int)level];
            _levelRingColorDisplayer.color = RuntimeDatabase.DifficultyColors[(int)level];

            _titleDisplayer.text = songDetail.Title;
            _artistDisplayer.text = songDetail.Artist;
            var levelText = songDetail.Levels[(int)level];
            if(string.IsNullOrEmpty(levelText))
            {
                _levelDisplayer.text = "-";
            }
            else
            {
                _levelDisplayer.text = levelText;
            }


            if (result is GameResult gameResult)
            {
                if (MajInstances.GameManager.UserSettings.Judge.Mode == JudgeModeOption.Classic)
                {
                    _achievementDisplayer.text = $"{gameResult.Acc.Classic:F2}%";
                }
                else
                {
                    _achievementDisplayer.text = $"{gameResult.Acc.DX:F4}%";
                }
            }
            else
            {
                _achievementDisplayer.text = $"---.----%";
            }
            // The shared empty sprite keeps the image transparent instead of showing the default white quad
            // while the cover is requested, and stays visible when the request fails.
            _coverDisplayer.sprite = SpriteLoader.EmptySprite;
            _cts.Cancel();
            _cts.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            LoadCoverAsync(songDetail, _cts.Token).Forget();
        }

        /// <summary>
        /// Loads the compressed cover away from the main thread and publishes it only while this row still owns the
        /// request, so a replaced binding or a destroyed displayer leaves the placeholder and hides the indicator.
        /// </summary>
        /// <param name="songDetail">The song whose compressed cover is requested.</param>
        /// <param name="token">Cancels a replaced binding or a destroyed displayer.</param>
        /// <returns>The asynchronous cover publication.</returns>
        async UniTask LoadCoverAsync(ISongDetail songDetail, CancellationToken token = default)
        {
            _loadingIndicator.SetActive(true);
            try
            {
                if (!songDetail.IsCompressedCoverLoaded)
                {
                    await Task.Delay(CoverLoadDelayMilliseconds, token);
                }
                var cover = await songDetail.GetCoverAsync(true, token: token);
                if (token.IsCancellationRequested)
                {
                    return;
                }
                await UniTask.SwitchToMainThread();
                token.ThrowIfCancellationRequested();
                _coverDisplayer.sprite = cover;
            }
            catch (OperationCanceledException)
            {
                // Leaving the scene or rebinding this row cancels the request; the placeholder stays.
            }
            catch (Exception exception)
            {
                MajDebug.LogError(nameof(DanSongCoverDisplayer), $"Failed to load the cover of '{songDetail.Hash}': {exception}");
            }
            finally
            {
                if (!token.IsCancellationRequested && _loadingIndicator != null)
                {
                    _loadingIndicator.SetActive(false);
                }
            }
        }
    }
}
