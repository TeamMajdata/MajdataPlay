using Cysharp.Threading.Tasks;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
#else
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
#endif

#nullable enable
namespace MajdataPlay.Scenes.TotalResult
{
#if GODOT
    /// <summary>Renders one stage with the original fields and unplayed result policy.</summary>
    internal sealed class DanSongCoverDisplayer
    {
        /// <summary>Gets the converted stage root, hidden until bound.</summary>
        internal Control gameObject { get; }

        /// <summary>Serialized difficulty palette from the source database.</summary>
        private readonly Color[] _colors;

        /// <summary>Song and artist labels from the stage row.</summary>
        private readonly SceneText _titleDisplayer, _artistDisplayer;

        /// <summary>Stage percentage and difficulty labels.</summary>
        private readonly SceneText _achievementDisplayer, _levelDisplayer;

        /// <summary>Jacket texture and two difficulty decorations.</summary>
        private readonly SceneImage _coverDisplayer, _levelColorDisplayer, _levelRingColorDisplayer;

        /// <summary>Source loading animation for a pending jacket.</summary>
        private readonly Control _loadingIndicator;

        /// <summary>Resolves the authored stage controls.</summary>
        /// <param name="row">A child of the original SongDisplayers container.</param>
        /// <param name="colors">The source level color lookup table.</param>
        internal DanSongCoverDisplayer(Control row, Color[] colors)
        {
            gameObject = row;
            _colors = colors;
            _titleDisplayer = new SceneText(row.GetNode<Label>("Title"));
            _artistDisplayer = new SceneText(row.GetNode<Label>("Artist"));
            _achievementDisplayer = new SceneText(row.GetNode<Label>("Achievement"));
            var cover = row.GetNode<Control>("EmbeddedSongCoverDisplayer");
            _levelDisplayer = new SceneText(cover.GetNode<Label>("LevelCircle/Level"));
            _levelColorDisplayer = new SceneImage(cover.GetNode<TextureRect>("LevelCircle"));
            _levelRingColorDisplayer = new SceneImage(cover.GetNode<TextureRect>("BG/LevelColor"));
            _coverDisplayer = new SceneImage(cover.GetNode<TextureRect>("CoverImage"));
            _loadingIndicator = cover.GetNode<Control>("LoadingPrefab");
        }
#else
    internal class DanSongCoverDisplayer : MajBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("titleDisplayer")]
        TextMeshProUGUI _titleDisplayer = null!;

        [SerializeField]
        [FormerlySerializedAs("artistDisplayer")]
        TextMeshProUGUI _artistDisplayer = null!;

        [SerializeField]
        [FormerlySerializedAs("achievementDisplayer")]
        TextMeshProUGUI _achievementDisplayer = null!;

        [SerializeField]
        [FormerlySerializedAs("levelDisplayer")]
        TextMeshProUGUI _levelDisplayer = null!;

        [SerializeField]
        [FormerlySerializedAs("coverDisplayer")]
        Image _coverDisplayer = null!;

        [SerializeField]
        [FormerlySerializedAs("levelColorDisplayer")]
        Image _levelColorDisplayer = null!;

        [SerializeField]
        [FormerlySerializedAs("levelRingColorDisplayer")]
        Image _levelRingColorDisplayer = null!;

        [SerializeField]
        [FormerlySerializedAs("loadingIndicator")]
        GameObject _loadingIndicator = null!;

#endif
        public void SetSongDetail(ISongDetail songDetail, ChartLevel level, GameResult? result, CancellationToken token = default)
        {
#if GODOT
            _levelColorDisplayer.color = _colors[(int)level];
            _levelRingColorDisplayer.color = _colors[(int)level];
            _titleDisplayer.Fit(songDetail.Title);
            _artistDisplayer.Fit(songDetail.Artist);
#else
            _levelColorDisplayer.color = RuntimeDatabase.DifficultyColors[(int)level];
            _levelRingColorDisplayer.color = RuntimeDatabase.DifficultyColors[(int)level];

            _titleDisplayer.text = songDetail.Title;
            _artistDisplayer.text = songDetail.Artist;
#endif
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
#if GODOT
                if (MajEnv.UserSettings.Judge.Mode == JudgeModeOption.Classic)
#else
                if (MajInstances.GameManager.UserSettings.Judge.Mode == JudgeModeOption.Classic)
#endif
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
#if GODOT
            PlayerSession.ObserveSelection(SetCoverAsync(songDetail, token), token);
        }

        /// <summary>Publishes the same compressed jacket used by the List pool.</summary>
        /// <param name="songDetail">The stage's original song.</param>
        /// <param name="token">Cancelled on departure from the total results panel.</param>
        /// <returns>Completion of the stage cover request.</returns>
        private async Task SetCoverAsync(ISongDetail songDetail, CancellationToken token)
        {
#else
            SetCoverAsync(songDetail, token).Forget();
        }

        async UniTask SetCoverAsync(ISongDetail songDetail, CancellationToken token = default)
        {
            await UniTask.SwitchToMainThread(token);
#endif
            _coverDisplayer.sprite = null!;
            _loadingIndicator.SetActive(true);
#if GODOT
            var cover = await PlayerSession.Instance.LoadCoverAsync(songDetail, 0, token);
            token.ThrowIfCancellationRequested();
#else
            var cover = await songDetail.GetCoverAsync(true, token: token);
            await UniTask.SwitchToMainThread(token);
#endif
            _coverDisplayer.sprite = cover;
            _loadingIndicator.SetActive(false);
        }
    }
}
