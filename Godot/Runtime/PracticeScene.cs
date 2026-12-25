#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Practice;
using MajSimai;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Binds the original practice controller to the selected song and the converted practice display.</summary>
    public sealed partial class PracticeScene : Node
    {
        /// <summary>Lifetime of the source chart and preview decoder.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>The pending chart and preview load.</summary>
        private Task? _loading;

        /// <summary>Owns the original speed and range controls.</summary>
        private PracticeManager? _controller;

        /// <summary>Starts decoding after the converted practice controls enter the tree.</summary>
        public override void _Ready()
        {
            var session = PlayerSession.Instance;
            session.Enter(this);
            var panel = GetNode<Control>("CanvasTemplate/Main_Display");
            ChartDisplay.HidePreview(panel.GetNode("Image/ChartAnalyzer"));
            _loading = LoadAsync(panel, session.Round, _lifetime.Token);
        }

        /// <summary>Loads the selected chart and wraps its original song file in a seekable preview.</summary>
        /// <param name="panel">The converted main panel.</param>
        /// <param name="info">Current practice round.</param>
        /// <param name="token">Cancelled when this scene closes.</param>
        /// <returns>A task completing when all source controls are ready for input.</returns>
        /// <exception cref="InvalidOperationException">No practice chart is selected.</exception>
        /// <exception cref="OperationCanceledException">The scene was closed while loading.</exception>
        private async Task LoadAsync(Control panel, GameInfo? info, CancellationToken token)
        {
            if (info?.Current is not ISongDetail song)
            {
                throw new InvalidOperationException("No practice chart selected.");
            }
            var file = await song.GetMaidataAsync(true, token: token);
            var level = (int)info.CurrentLevel;
            var content = file.Charts[level].Fumen;
            if (string.IsNullOrEmpty(content))
            {
                throw new InvalidOperationException("The selected practice chart is empty.");
            }
            var chart = await SimaiParser.ParseChartAsync(song.Levels[level], song.Designers[level], content);
            AudioSampleWrap preview;
            if (AudioManager.UsesGodotMixer)
            {
                var track = song is OnlineSongDetail online
                    ? await online.GetTrackPathAsync(null, token)
                    : song.TrackPath;
                preview = await GodotAudioSample.LoadAsync(this, track, token);
            }
            else
            {
                preview = await song.GetAudioTrackAsync(token: token).AsTask();
            }
            token.ThrowIfCancellationRequested();
            var graph = panel.GetNode<TextureRect>("Image/ChartAnalyzer");
            try
            {
                ChartDisplay.Bind(graph, chart, 0, (float)preview.Length.TotalSeconds);
                _controller = new PracticeManager(panel, info, preview, file);
                UiInputRouter.Register(_controller, this);
            }
            catch
            {
                if (preview is GodotAudioSample)
                {
                    preview.Dispose();
                }
                throw;
            }
        }

        /// <summary>Observes the preview load and dispatches shared input actions.</summary>
        /// <param name="delta">Time since the preceding frame.</param>
        public override void _Process(double delta)
        {
            if (_loading != null)
            {
                if (!_loading.IsCompleted)
                {
                    return;
                }
                if (_loading.Exception != null)
                {
                    GD.PushError($"[Practice] {_loading.Exception.GetBaseException()}");
                    PlayerSession.Instance.Switch(MajScenes.List, false);
                    return;
                }
                _loading = null;
                _ = PlayerSession.Instance.FadeOutAsync();
            }
            if (_controller != null)
            {
                if (IsInsideTree())
                {
                    _controller.Update();
                }
            }
        }

        /// <summary>Stops preview playback and cancels pending work on scene exit.</summary>
        public override void _ExitTree()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            if (_controller != null)
            {
                UiInputRouter.Unregister(_controller);
                _controller.Dispose();
            }
        }
    }
}
