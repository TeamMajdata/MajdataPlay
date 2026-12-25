#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using System;
#else
using Cysharp.Threading.Tasks;
using LitMotion;
using MajdataPlay.Drawing;
#endif
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings.Runtime;
#if !GODOT
using MajdataPlay.Threading;
using MajdataPlay.Utils;
#endif
using System.Threading;
using System.Threading.Tasks;
#if !GODOT
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
#endif
#nullable enable
namespace MajdataPlay.Scenes.List
{
    /// <summary>Updates settled-song information, preview, favorites and the decorative background without owning foreground cover visuals.</summary>
#if GODOT
    internal sealed class CenterCoverDisplayer : IDisposable
    {
        /// <summary>Original color table and cover loading service of the active List.</summary>
        private readonly ListScene _owner;

        /// <summary>Publishes the selection to host logs after its first unobscured frame.</summary>
        private bool _selectionChanged;

        /// <summary>The original center cover root.</summary>
        private readonly Control _root;

        /// <summary>Sub-display graph container.</summary>
        private readonly Control _graph;

        /// <summary>Source radar container.</summary>
        private readonly Control _radarPanel;

        /// <summary>Metadata block that becomes visible for a settled song.</summary>
        private readonly Control _timing;

        /// <summary>Local best score panel.</summary>
        private readonly MaiScoreDisplayer _scoreDisplayer;

        /// <summary>Original chart metadata controller.</summary>
        private readonly ChartMetadataDisplayer _metadataDisplayer;

        /// <summary>Chart density controller backed by the shared texture cache.</summary>
        private readonly ChartVisualDisplayer _chartAnalyzer;

        /// <summary>Current chart radar and its six displayed axes.</summary>
        private readonly MajRadarDisplayer _majRadar;

        /// <summary>Online chart reactions for the settled selection.</summary>
        private readonly OnlineInfoDisplayer _onlineInfoDisplayer;

        /// <summary>The original remote leaderboard.</summary>
        private readonly OnlineScoreRankDisplayer _onlineScoreRankDisplayer;

        /// <summary>Preview scheduled for the selected song.</summary>
        private readonly PreviewSoundPlayer _previewPlayer;

        /// <summary>Favorite interaction shared with the source input controller.</summary>
        private readonly FavoriteAdder _favoriteAdder;

        /// <summary>Texture and tint binding for the decorative background.</summary>
        private readonly SceneImage _bgSongCoverDisplayer;
#else
    public class CenterCoverDisplayer : MajBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("scoreDisplayer")]
        private MaiScoreDisplayer _scoreDisplayer;

        [SerializeField]
        [FormerlySerializedAs("metadataDisplayer")]
        private ChartMetadataDisplayer _metadataDisplayer;

        [SerializeField]
        [FormerlySerializedAs("chartAnalyzer")]
        private ChartVisualDisplayer _chartAnalyzer;

        [SerializeField]
        [FormerlySerializedAs("majRadar")]
        private MajRadarDisplayer _majRadar;

        [SerializeField]
        [FormerlySerializedAs("onlineInfoDisplayer")]
        private OnlineInfoDisplayer _onlineInfoDisplayer;

        [SerializeField]
        [FormerlySerializedAs("onlineScoreRankDisplayer")]
        private OnlineScoreRankDisplayer _onlineScoreRankDisplayer;

        [SerializeField]
        [FormerlySerializedAs("previewPlayer")]
        private PreviewSoundPlayer _previewPlayer;

        [SerializeField]
        [FormerlySerializedAs("favoriteAdder")]
        private FavoriteAdder _favoriteAdder;

        [SerializeField]
        [FormerlySerializedAs("bgSongCoverDisplayer")]
        private Image _bgSongCoverDisplayer;

#endif
        private int _diff = 0;

        private ISongDetail? _currentSongDetail = null;

#if GODOT
        /// <summary>Original favorite group hidden during motion.</summary>
        private readonly Control _favoriteRoot;

        /// <summary>Converted favorite state sprite.</summary>
        private readonly TextureRect _heart;

        /// <summary>The full-width cover in the source Background panel.</summary>
        private readonly TextureRect _bgSongCoverTransform;

        /// <summary>Original background position before the fade-in offset.</summary>
        private readonly Vector2 _backgroundOrigin;

        /// <summary>Current background translation and fade.</summary>
        private Tween? _bgSongCoverAnim;
#else
        private GameObject? _favoriteRoot;
        private RectTransform _bgSongCoverTransform;

        private MotionHandle _bgSongCoverAnim;

#endif
        private CancellationTokenSource _cts = new();
        private CancellationTokenSource _ctsOnLevelChanged = new();

        private readonly ListConfig _listConfig = MajEnv.RuntimeConfig?.List ?? new();

        private const float BG_COVER_FADE_IN_DURATION_SEC = 0.3f;
        
#if GODOT
        /// <summary>Binds the serialized Unity references to their resolved scene counterparts.</summary>
        /// <param name="owner">The List scene providing input and artwork lifetimes.</param>
        /// <param name="favorite">The active favorite gesture and collection binding.</param>
        internal CenterCoverDisplayer(ListScene owner, FavoriteAdder favorite)
        {
            _owner = owner;
            _favoriteAdder = favorite;
            var canvas = owner.GetNode<Control>("CanvasTemplate");
            _root = canvas.GetNode<Control>("Main_Display/CoverList/CenterCoverDisplayer");
            _favoriteRoot = _root.GetNode<Control>("Favorite");
            _heart = _favoriteRoot.GetNode<TextureRect>("icon");
            _bgSongCoverTransform = canvas.GetNode<TextureRect>("Main_Display/Background/SongCover");
            _bgSongCoverDisplayer = new SceneImage(_bgSongCoverTransform);
            _backgroundOrigin = _bgSongCoverTransform.Position;
            _scoreDisplayer = new MaiScoreDisplayer(_root.GetNode<Control>("MaiScoreDisplayer"));
            var metadata = _root.GetNode<Control>("ChartMetadataDisplayer");
            _timing = metadata.GetNode<Control>("InfoB");
            _metadataDisplayer = new ChartMetadataDisplayer(metadata);
            _graph = canvas.GetNode<Control>("Sub_Display/ChartVisualDisplayer");
            _chartAnalyzer = new ChartVisualDisplayer(_graph.GetNode<TextureRect>("Graph"));
            _radarPanel = canvas.GetNode<Control>("Sub_Display/MajRadar");
            _majRadar = new MajRadarDisplayer(_radarPanel);
            _onlineInfoDisplayer = new OnlineInfoDisplayer(_root.GetNode<Control>("OnlineInfoDisplayer"));
            _onlineScoreRankDisplayer = new OnlineScoreRankDisplayer(canvas.GetNode<Control>("Sub_Display/OnlineScoreRankDisplayer"));
            _previewPlayer = new PreviewSoundPlayer(canvas.GetNode("Main_Display/PreviewPlayer"));
            SetDifficulty((int)_listConfig.SelectedDiff);
        }

        /// <summary>Applies completed original controller tasks once per active selection frame.</summary>
        internal void LateUpdate()
        {
            if (_cts.IsCancellationRequested)
            {
                return;
            }
            _metadataDisplayer.LateUpdate();
            _chartAnalyzer.LateUpdate();
            _majRadar.LateUpdate();
            _onlineScoreRankDisplayer.LateUpdate();
            if (_selectionChanged && _currentSongDetail != null && !PlayerSession.Instance.IsTransitionVisible)
            {
                _selectionChanged = false;
                GD.Print($"[List] {_currentSongDetail.Title} {(ChartLevel)_diff} {_currentSongDetail.Levels[_diff]}");
            }
        }

        /// <summary>Retires the selection and its engine-specific resources.</summary>
        public void Dispose()
#else
        protected override void Awake()
        {
            base.Awake();

            SetDifficulty((int)_listConfig.SelectedDiff);

            _favoriteRoot = transform.Find("Favorite")?.gameObject;
            _bgSongCoverTransform = _bgSongCoverDisplayer.GetComponent<RectTransform>();
        }
        private void OnDestroy()
#endif
        {
            _cts.Cancel();
            _ctsOnLevelChanged.Cancel();
            _bgSongCoverAnim.TryCancel();
            _cts.Dispose();
            _ctsOnLevelChanged.Dispose();
#if GODOT
            _onlineScoreRankDisplayer.Dispose();
            _previewPlayer.Dispose();
            _majRadar.Dispose();
#endif
        }
#if !GODOT
        private void OnDisable()
        {
            _cts.Cancel();
            _ctsOnLevelChanged.Cancel();
            _bgSongCoverAnim.TryCancel();
        }

#endif
        /// <summary>Updates the selected chart's information and cabinet lights without replacing cover graphics.</summary>
        /// <param name="i">The selected chart difficulty index.</param>
        public void SetDifficulty(int i)
        {
#if GODOT
            if (_currentSongDetail != null && _diff == i)
            {
                return;
            }
#endif
            _ctsOnLevelChanged.Cancel();
            _ctsOnLevelChanged.Dispose();
            _ctsOnLevelChanged = new();
            _diff = i;
#if !GODOT || GODOT_PC
#if GODOT
            var colors = _owner.DifficultyColors;
#else
            var colors = RuntimeDatabase.DifficultyColors;
#endif
            if (i + 1 < colors.Length)
            {
                CabinetLed.SetButtonLight(colors[i + 1], 0);
            }
            else
            {
                CabinetLed.SetButtonLight(colors[0], 0);
            }
            if (i - 1 >= 0)
            {
                CabinetLed.SetButtonLight(colors[i - 1], 7);
            }
            else
            {
                CabinetLed.SetButtonLight(colors[6], 7);
            }
#endif
            UpdateMetadataAndScoreDisplayer(false);
            
        }
        /// <summary>Updates selected-song services and reloads requests cancelled while the same song was scrolling.</summary>
        /// <param name="detail">The settled selected song.</param>
        /// <param name="loadDelayMS">The delay used for uncached cover and information requests.</param>
        public void SetSongDetail(ISongDetail detail, int loadDelayMS = 0)
        {
            if(detail == _currentSongDetail && !_cts.IsCancellationRequested)
            {
                return;
            }
            _cts.Cancel();
            _ctsOnLevelChanged.Cancel();
            _cts.Dispose();
            _ctsOnLevelChanged.Dispose();
            _cts = new();
            _ctsOnLevelChanged = new();
            _currentSongDetail = detail;
            
            UpdateMetadataAndScoreDisplayer(true, loadDelayMS);
#if GODOT
            if (detail.IsOnline || !string.IsNullOrEmpty(detail.TrackPath))
            {
                PlayerSession.Instance.TrackSelectionTask(_previewPlayer.PlayPreviewSound(detail, 1000, _cts.Token),
                    _cts.Token, $"[{nameof(PreviewSoundPlayer)}]Load song preview");
            }
            _favoriteAdder.SetSong(detail);
            RefreshFavorite();
            PlayerSession.Instance.TrackSelectionTask(SetCoverAsync(detail, loadDelayMS, _cts.Token), _cts.Token,
                $"[{nameof(CenterCoverDisplayer)}]Load song cover");
#else
            _previewPlayer.PlayPreviewSound(detail, 1000, _cts.Token);
            _favoriteAdder.SetSong(detail);
            ListManager.AllBackgroundTasks.Add(SetCoverAsync(detail, loadDelayMS, _cts.Token)
                                               .Register($"[{nameof(CenterCoverDisplayer)}]Load song cover"));
#endif
        }
#if GODOT
        /// <summary>Swaps the two authored sprites after a favorite change without restarting the preview.</summary>
        internal void RefreshFavorite()
        {
            var key = _favoriteAdder.IsFavorite ? "remove_icon" : "add_icon";
            _heart.Texture = _heart.GetMeta(key).As<Texture2D>();
        }
#endif
        /// <summary>Controls settled-selection details without taking ownership of any foreground cover visuals.</summary>
        /// <param name="visible">Whether the settled song's favorite control and asynchronous details are visible.</param>
        public void SetSelectionDetailsVisible(bool visible)
        {
            if (!visible)
            {
#if GODOT
                _favoriteAdder.Hide();
                _previewPlayer.Stop();
#endif
                _onlineScoreRankDisplayer.Hide();
                _cts.Cancel();
                _ctsOnLevelChanged.Cancel();
                _bgSongCoverAnim.TryCancel();
            }
#if GODOT
            _graph.Visible = visible;
            _timing.Visible = visible;
            _radarPanel.Visible = visible;
#endif
            _favoriteRoot?.SetActive(visible);
        }
        public void SetActive(bool state)
        {
#if GODOT
            _root.SetActive(state);
            if (!state)
            {
                SetSelectionDetailsVisible(false);
                _bgSongCoverDisplayer.sprite = null;
            }
#else
            gameObject.SetActive(state);
            if(!state)
            {
                _bgSongCoverDisplayer.sprite = SpriteLoader.EmptySprite;
            }
#endif
        }
        /// <summary>Refreshes chart details for every selection change and reloads song-wide information only when needed.</summary>
        /// <param name="songChanged">Whether the selected song changed, requiring its online information to reload.</param>
        /// <param name="loadDelayMS">The delay before requesting uncached chart and song information.</param>
        private void UpdateMetadataAndScoreDisplayer(bool songChanged, int loadDelayMS = 0)
        {
            if(_currentSongDetail is null)
            {
                return;
            }
#if GODOT
            _selectionChanged = true;
#endif
            var cancellationToken = _cts.Token;

            if(songChanged)
            {
                _onlineInfoDisplayer.SetSongDetail(_currentSongDetail, loadDelayMS, cancellationToken);
            }

            // Selection cancellation also cancels the current level source. A difficulty
            // change may replace that source while the selection is already cancelled.
            var cancellationTokenOnLevelChanged = _cts.IsCancellationRequested
                ? cancellationToken : _ctsOnLevelChanged.Token;
            _metadataDisplayer.SetMetadataFromSongDetail(_currentSongDetail, (ChartLevel)_diff, loadDelayMS, cancellationTokenOnLevelChanged);
            _chartAnalyzer.SetSongDeatil(_currentSongDetail, (ChartLevel)_diff, 0, null, loadDelayMS, cancellationTokenOnLevelChanged);
            _majRadar.SetRadarFromSongDetail(_currentSongDetail, (ChartLevel)_diff, loadDelayMS, cancellationTokenOnLevelChanged);
            _onlineScoreRankDisplayer.SetSongDetail(_currentSongDetail, (ChartLevel)_diff, loadDelayMS, cancellationTokenOnLevelChanged);
            _scoreDisplayer.SetScore(_currentSongDetail, (ChartLevel)_diff);
        }
        private void UpdateBGSongCoverAnim(float progress)
        {
            const float MaxFadeInAlpha = 0.3f;
            const float CoverEndYPos = 0;
            const float CoverStartYPos = -100f;

#if GODOT
            var y = Mathf.Lerp(CoverStartYPos, CoverEndYPos, progress);
            _bgSongCoverTransform.Position = _backgroundOrigin - new Vector2(0f, y);
#else
            var nP = Vector3.Lerp(new Vector3(0, CoverStartYPos), new(0, CoverEndYPos), progress);
#endif
            var nAlpha = Mathf.Lerp(0, MaxFadeInAlpha, progress);

            _bgSongCoverDisplayer.color = new Color(1, 1, 1, nAlpha);
#if !GODOT
            _bgSongCoverTransform.anchoredPosition = nP;
#endif
        }

        /// <summary>Loads only the decorative background half-cover without owning the pooled foreground cover.</summary>
        /// <param name="detail">The selected song whose cached cover supplies the background.</param>
        /// <param name="loadDelayMS">The delay before requesting an uncached compressed cover.</param>
        /// <param name="token">Cancels background loading when the selected song or scene changes.</param>
        /// <returns>The asynchronous background-image update.</returns>
        /// <exception cref="System.OperationCanceledException">The selected song or scene changes before publication.</exception>
        private async Task SetCoverAsync(ISongDetail detail, int loadDelayMS, CancellationToken token = default)
        {
            _bgSongCoverAnim.TryCancel();
#if GODOT
            _bgSongCoverDisplayer.sprite = null;
            var texture = await PlayerSession.Instance.LoadCoverAsync(detail, loadDelayMS, token);
            token.ThrowIfCancellationRequested();
            _bgSongCoverDisplayer.sprite = texture;
            UpdateBGSongCoverAnim(0f);
            _bgSongCoverAnim = _bgSongCoverTransform.CreateTween();
            _bgSongCoverAnim.TweenMethod(Callable.From<float>(UpdateBGSongCoverAnim), 0f, 1f, BG_COVER_FADE_IN_DURATION_SEC)
                .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
#else
            _bgSongCoverDisplayer.sprite = SpriteLoader.EmptySprite;
            if (!detail.IsCompressedCoverLoaded)
            {
                await Task.Delay(loadDelayMS, token);
            }
            var cover = await detail.GetCoverAsync(true, token: token);
            await UniTask.SwitchToMainThread();
            token.ThrowIfCancellationRequested();
            _bgSongCoverDisplayer.sprite = cover;
            _bgSongCoverAnim = LMotion.Create(0f, 1f, BG_COVER_FADE_IN_DURATION_SEC)
                                      .WithScheduler(MotionScheduler.PostLateUpdate)
                                      .WithEase(Ease.OutQuad)
                                      .Bind(x =>
                                      {
                                          UpdateBGSongCoverAnim(x);
                                      });
#endif
        }
    }
}
