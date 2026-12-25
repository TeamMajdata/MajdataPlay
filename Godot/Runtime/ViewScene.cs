#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.View;
using MajdataPlay.Scenes.View.Types;
using MajSimai;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Runs the original local chart editor protocol on the converted landscape View scene.</summary>
    public sealed partial class ViewScene : Node
    {
        /// <summary>The time BGManager allows for preparing the first video frame.</summary>
        private const ulong PreloadTimeoutMilliseconds = 15000;

        /// <summary>Time formatter shared with the Game HUD.</summary>
        private TimeDisplayer _time = null!;

        /// <summary>The original transport, including the editor state and timeline.</summary>
        private ViewManager? _manager;

        /// <summary>Gets the persistent editor service and its loaded media.</summary>
        internal ViewHost Host { get; private set; } = null!;

        /// <summary>Gets the note audio controller prepared for the current editor request.</summary>
        internal NoteAudioManager Sounds => _playback!.Sounds;

        /// <summary>Gets the lifetime of this scene and its queued editor operations.</summary>
        internal CancellationToken Lifetime { get; private set; }

        /// <summary>Gets the current time of the last frame uploaded to the source video surface.</summary>
        public double VideoPosition => _movie?.PresentationTime ?? -1;

        /// <summary>Gets the mixer channel when previewing through the engine.</summary>
        public AudioStreamPlayer? Mixer => (Host.Track as GodotAudioSample)?.Output;

        /// <summary>Gets whether the current editor track is handled by the configured native backend.</summary>
        public bool HasNativeAudio => Host.Track != null && Mixer == null;

#if DEBUG
        /// <summary>Gets the chart time last published to the notes and time bar.</summary>
        public float Seconds => _playback?.Seconds ?? 0;

        /// <summary>Gets the critical judgments of the preview, which the source View canvas does not display.</summary>
        public long CriticalCount => _playback?.Counter.JudgeStats.TotalCriticalCount ?? 0;

        /// <summary>Gets the missed notes of the preview, which the source View canvas does not display.</summary>
        public long MissCount => _playback?.Counter.JudgeStats.TotalMissCount ?? 0;

        /// <summary>Gets which of the original BASS gain modes applies to this channel.</summary>
        public bool NormalizingLoudness => MajEnv.UserSettings.Volume.LoudnessNormalization;

        /// <summary>Gets the current channel gain before the master output is muted.</summary>
        public float SourceVolume => Host.Track?.Volume ?? 0;

        /// <summary>Gets the reference gain measured by the source BASS scanner at unit track volume.</summary>
        public float SourceGain => Host.Track switch
        {
            BassSimpleAudioSample simple when simple.Level.HasLoudness => simple.Level.Gain(NormalizingLoudness),
            BassAudioSample mixer when mixer.Level.HasLoudness => mixer.Level.Gain(NormalizingLoudness),
            _ => float.NaN
        };
#endif

        /// <summary>Gets whether the editor is playing audio on the selected backend.</summary>
        public bool IsMusicPlaying => Host.Track?.IsPlaying == true;

        /// <summary>Gets the current position of the loaded source channel in seconds.</summary>
        public double MusicPosition => Host.Track?.CurrentSec ?? 0;

        /// <summary>Gets the duration reported by the selected backend.</summary>
        public double MusicDuration => Host.Track?.Length.TotalSeconds ?? 0;

        /// <summary>Gets whether the source is accompanied by a sample-aligned answer channel.</summary>
        public bool HasAnswerTrack => _playback?.Sounds?.AnswerTrack != null;

        /// <summary>Gets the answer playback position while a sample-aligned channel exists.</summary>
        public double AnswerPosition => _playback?.Sounds?.AnswerTrack?.CurrentSec ?? double.NaN;

        /// <summary>Lifetime for pending file reads, chart parsing and audio decoding.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>Converted NoteAudioManager transport.</summary>
        private AudioStreamPlayer _player = null!;

        /// <summary>Original landscape playfield and note effects.</summary>
        private Playfield _field = null!;

        /// <summary>Shared chart clock and judgment pipeline.</summary>
        private NotePlayback? _playback;

        /// <summary>Optional source video, driven by the same media cursor as the song.</summary>
        private VideoSurface? _movie;

        /// <summary>The jacket and video canvas beneath the field.</summary>
        private Control _background = null!;

        /// <summary>The original screen-space View controls.</summary>
        private Control _display = null!;

        /// <summary>Loading state from the source View prefab.</summary>
        private Control _loading = null!;

        /// <summary>Loads the original controls and accepts local Majdata editor clients.</summary>
        public override void _Ready()
        {
            PlayerSession.Instance.Enter(this);
            _display = GetNode<Control>("Main_Display");
            _background = GetNode<Control>("Background/BackgroundCanvas");
            _background.ZIndex = -2;
            _background.Scale *= PlayerSession.Instance.PixelsPerUnit;
            _field = GetNode<Playfield>("Notes");
            _field.Hide();
            _player = GetNode<AudioStreamPlayer>("NoteAudioManager");
            Lifetime = _lifetime.Token;
            _loading = _display.GetNode<Control>("LoadingPrefab");
            _loading.Hide();
            _time = new TimeDisplayer(_display.GetNode<Control>("Time"));
            ChartDisplay.HidePreview(_display.GetNode("Time/ChartAnalyzer"));
            SceneControls.Bind(_display.GetNode<Control>("SettingButton"), new SettingButton().OnClick);
            Host = PlayerSession.Instance.EditorView;
            if (Host.Status != Error.Ok)
            {
                GD.PushError($"[View] Cannot open the editor listener ({Host.Status}).");
                SetProcess(false);
                return;
            }
            _manager = new ViewManager(this);
            _ = _manager.Start();
        }

        /// <summary>Transfers an editor channel to the session only after its load has completed.</summary>
        /// <param name="sample">The sample returned by the original audio manager.</param>
        /// <param name="background">The supplied local jacket path.</param>
        /// <param name="movie">The optional video path.</param>
        /// <exception cref="OperationCanceledException">The scene closed during loading.</exception>
        /// <exception cref="InvalidOperationException">The selected backend could not open the track.</exception>
        internal void BindMedia(AudioSampleWrap sample, string background, string? movie)
        {
            try
            {
                Lifetime.ThrowIfCancellationRequested();
                if (sample.IsEmpty)
                {
                    throw new InvalidOperationException("The selected audio backend could not open the editor track.");
                }
                // Every source backend opens a track at unit volume, and the original View never changes it.
                sample.SetVolume(1f);
                Host.Replace(sample, PlayerSession.Texture(background), movie);
            }
            catch
            {
                sample.Dispose();
                throw;
            }
        }

        /// <summary>Applies BGManager's picture layout, fitting the width of the cover and keeping its aspect.</summary>
        /// <param name="picture">The editor cover, or null for the empty background after Stop.</param>
        internal void SetBackgroundPic(Texture2D? picture)
        {
            DisableVideo();
            var cover = _background.GetNode<TextureRect>("Cover");
            cover.Texture = picture;
            cover.Scale = Vector2.One;
            if (picture != null)
            {
                cover.Scale = new Vector2(1, (float)picture.GetHeight() / picture.GetWidth());
            }
        }

        /// <summary>Closes the movie and shows the cover, as BGManager does. A pending preload ends without an effect.</summary>
        internal void DisableVideo()
        {
            _movie?.Dispose();
            _movie = null;
            _background.GetNode<TextureRect>("VideoRenderer").Hide();
            _background.GetNode<TextureRect>("Cover").Show();
        }

        /// <summary>Shows the cover until the first frame of the movie is ready, and keeps it when the movie fails.</summary>
        /// <param name="path">The local movie path.</param>
        /// <param name="fallback">The editor cover, or null for the empty background.</param>
        /// <returns>The preparation of the first frame, which does not start the playback clock.</returns>
        /// <exception cref="OperationCanceledException">The scene closed during preparation.</exception>
        internal async Task SetMovieAsync(string path, Texture2D? fallback)
        {
            SetBackgroundPic(fallback);
            var movie = new VideoSurface(_background, path);
            _movie = movie;
            var started = Time.GetTicksMsec();
            try
            {
                while (!movie.DisplayFirstFrame())
                {
                    if (movie.Error is { } failure)
                    {
                        throw failure;
                    }
                    if (movie.EndOfStream)
                    {
                        throw new InvalidDataException("The input contains no decodable video frames.");
                    }
                    if (Time.GetTicksMsec() - started >= PreloadTimeoutMilliseconds)
                    {
                        throw new TimeoutException();
                    }
                    await PlayerSession.Instance.NextFrameAsync(Lifetime);
                    if (movie != _movie)
                    {
                        // A newer load or a picture change owns the background now.
                        return;
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                if (error is TimeoutException)
                {
                    MajDebug.LogError("MAJTEXT_ERR_VIDEO_PLAYER_PREPARE_TIMEOUT".i18n());
                }
                else
                {
                    MajDebug.LogException(error);
                }
                SetBackgroundPic(fallback);
            }
        }

        /// <summary>Displays the complete song analysis before the source manager applies its range.</summary>
        /// <param name="chart">Unclamped Simai chart.</param>
        /// <param name="length">Duration of the loaded channel in seconds.</param>
        internal void DisplayChart(SimaiChart chart, float length)
        {
            var graph = _display.GetNode<TextureRect>("Time/ChartAnalyzer");
            ChartDisplay.Bind(graph, chart, 0, length);
        }

        /// <summary>Binds the editor's clamped chart to the regular game note controllers.</summary>
        /// <param name="chart">The remaining notes starting at the editor cursor.</param>
        /// <returns>Completion of the note and effect binding.</returns>
        /// <exception cref="OperationCanceledException">The scene closed during loading.</exception>
        internal async Task LoadNotesAsync(SimaiChart chart)
        {
            var mods = new GameModInfo(MajEnv.SystemSettings.Mod, MajEnv.UserSettings.Game);
            _playback = new NotePlayback(_field, _player, mods, null);
            await _playback.LoadAsync(chart, 0, Lifetime);
            Lifetime.ThrowIfCancellationRequested();
        }

        /// <summary>Pauses the optional movie with the source transport.</summary>
        internal void PauseVideo()
        {
            _movie?.Pause();
        }

        /// <summary>Advances the original editor transport and its busy indicator.</summary>
        /// <param name="delta">Elapsed engine time in seconds.</param>
        public override void _Process(double delta)
        {
            _manager?.Update();
            _loading.Visible = ViewManager.Summary.State == ViewStatus.Busy;
        }

        /// <summary>Draws a frame at the time computed by the source editor controller.</summary>
        /// <param name="time">Chart time in seconds after applying the editor offset.</param>
        /// <param name="duration">Full length of the preview track in seconds.</param>
        internal void Display(float time, float duration)
        {
            _movie?.Display(MusicPosition);
            _playback!.Update(time, duration);
            _time.OnPreUpdate(time, duration);
        }

        /// <summary>Releases the playfield while retaining the loaded music for the next request.</summary>
        internal void ClearPlayback()
        {
            Host?.Track?.Stop();
            _movie?.Pause();
            _field.Hide();
            _playback?.Dispose();
            _playback = null;
        }

        /// <summary>Unbinds the current canvas without closing the local editor connection.</summary>
        public override void _ExitTree()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            _time?.Dispose();
            _manager?.Dispose();
            ClearPlayback();
            _movie?.Dispose();
        }
    }
}
