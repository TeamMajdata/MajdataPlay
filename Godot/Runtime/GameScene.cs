#nullable enable
using Cysharp.Threading.Tasks;
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Recording;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.List;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using MajdataPlay.Numerics;
using MajdataPlay.Timer;
using MajdataPlay.Utils.OffsetAnalysis;
using MajOffset;
using MajSimai;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Runs the selected chart against the audio device clock and the shared MajdataPlay counter.</summary>
    public sealed partial class GameScene : Node
    {
        /// <summary>Routes manual start, note reservations and gameplay shortcuts through the source root.</summary>
        private readonly GamePlayManager _manager = new();

        /// <summary>The Unity song details container.</summary>
        private const string Info = "CanvasTemplate/Sub_Display/Static/ChartInfo";

        /// <summary>The original secondary display's score controls.</summary>
        private const string Hud = "CanvasTemplate/Sub_Display/Dynamic";

        /// <summary>Source notes shared with the local chart editor transport.</summary>
        private NotePlayback _playback = null!;

        /// <summary>The recorder component on the original secondary canvas.</summary>
        private RecorderStatusDisplayer _recorder = null!;

        /// <summary>Gets the original counters of the active queue entry.</summary>
        internal ObjectCounter Counter => _playback.Counter;

        /// <summary>Gets the current audio clock in chart seconds.</summary>
        public float Seconds { get; private set; }

        /// <summary>Gets the effective player and course modifiers.</summary>
        internal GameModInfo Mods { get; private set; }

        /// <summary>The queue owning this chart, its practice range and completed scores.</summary>
        private GameInfo _round = null!;

        /// <summary>The original file position where playback starts.</summary>
        private float _start;

        /// <summary>Device and per-chart audio timing correction.</summary>
        private float _audioOffset;

        /// <summary>Device display timing applied after the speed transformation.</summary>
        private float _displayOffset;

        /// <summary>Gets the playable duration in chart seconds for both audio backends.</summary>
        internal float AudioLength => _duration;

        /// <summary>
        /// Gets the length shown by the time display and the chart graph. The source divides by the user's speed
        /// even when a course overrides it.
        /// </summary>
        private float DisplayLength => _duration * Mods.PlaybackSpeed / MajEnv.SystemSettings.Mod.PlaybackSpeed;

        /// <summary>Gets whether the source controller has requested an exit or a practice restart.</summary>
        internal bool IsLeaving => _finishing;

        /// <summary>Gets the source control that appears after the final note of a long track.</summary>
        internal Control SkipControl { get; private set; } = null!;

        /// <summary>Current exit fade and effect delay.</summary>
        private Task? _exitTask;

        /// <summary>Whether the prepared round has started its clock.</summary>
        private bool _playing;

        /// <summary>Prevents recording results twice during a transition.</summary>
        private bool _finishing;

        /// <summary>Cancels the transition when the scene closes.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>Cancels pending chart reads and BASS decoding once the player leaves the round.</summary>
        private readonly CancellationTokenSource _loading = new();

        /// <summary>Drives gameplay from the Godot mixer rather than the rendering rate.</summary>
        private AudioStreamPlayer _player = null!;

        /// <summary>Gets the source timestamp of the presented movie frame, or minus one while unavailable.</summary>
        public double VideoPosition => _background?.VideoPosition ?? -1;

        /// <summary>Owns the original cover, movie and brightness of the main display.</summary>
        private BGManager _background = null!;

        /// <summary>Shows the selected skin behind the upper display.</summary>
        private LoadSubBg? _subBackground;

        /// <summary>Title of the center display, which appears with the music.</summary>
        private InfoHeaderAnimator _infoHeader = null!;

        /// <summary>Seconds until the title of a score display fades out, or null when it stays.</summary>
        private double? _headerFadeOut;

#if DEBUG && GODOT_PC
        /// <summary>Gets the current colors of the eight button lights.</summary>
        public Color[] ButtonLights
        {
            get
            {
                var colors = new Color[DummyLedRenderer.RingColors.Length];
                for (var i = 0; i < colors.Length; i++)
                {
                    colors[i] = DummyLedRenderer.RingColors[i].Value;
                }
                return colors;
            }
        }
#endif

        /// <summary>Counts from the opening of the scene, the origin of the mv_wait command.</summary>
        private readonly MajTimer _timer = MajTimeline.CreateTimer();

        /// <summary>First movie position requested by the chart, in seconds.</summary>
        private float _videoSeek;

        /// <summary>Earliest movie start after opening the scene, in seconds.</summary>
        private float _videoWait;

        /// <summary>Whether the movie waits for the requested delay.</summary>
        private bool _videoPending;

        /// <summary>Whether the lead-in fade has reached the configured brightness.</summary>
        private bool _backgroundReady;

        /// <summary>The active game-over, full combo or all-perfect movie.</summary>
        private VideoSurface? _effect;

        /// <summary>Effect time independent of the original song transport after stopping.</summary>
        private double _effectTime;

        /// <summary>Draws the live notes in the original playfield.</summary>
        private Playfield _field = null!;

        /// <summary>Observed task for chart and track preparation.</summary>
        private Task<byte[]?>? _load;

        /// <summary>The source mask must finish opening before either audio clock starts.</summary>
        private Task? _opening;

        /// <summary>Borrowed audio sample from the shared song cache, optionally wrapped by a per-play pre-roll.</summary>
        private AudioSampleWrap? _music;

        /// <summary>The configured lead-in, extended by the native pre-roll when available.</summary>
        private float _leadIn;

        /// <summary>Gets the source chart time presented by the active audio backend.</summary>
        public double MusicPosition => _music?.CurrentSec ?? _player.GetPlaybackPosition();

        /// <summary>Gets whether the current track has started on its owning audio device.</summary>
        public bool IsMusicPlaying => _music?.IsPlaying ?? _player.Playing;

        /// <summary>Gets the independent answer stream's source position, or NaN when playing frame-driven sounds.</summary>
        public double AnswerPosition => _playback.Sounds?.AnswerTrack?.CurrentSec ?? double.NaN;

        /// <summary>Gets whether a BASS music channel has a valid native reference.</summary>
        public bool HasNativeAudio => _music != null;

        /// <summary>Gets whether a scheduled answer track accompanies this play.</summary>
        public bool HasAnswerTrack => _playback.Sounds?.AnswerTrack != null;


        /// <summary>Audio position corresponding to the last buffer queued by Godot.</summary>
        private float _latency;

        /// <summary>Gets the converted ErrText label shared by loading messages and playback diagnostics.</summary>
        internal Label StatusLabel => _status;

        /// <summary>Gets the source background player's time, including the zero cursor of a still background.</summary>
        internal double BackgroundTime => _background.CurrentSec;

        /// <summary>Timestamp of the mixer start on the source unscaled timeline.</summary>
        private double? _startedAt;

        /// <summary>Timestamp where the count-in gives way to the track.</summary>
        private double _startAt;

        /// <summary>Whether audio is mixed without an independent hardware device clock.</summary>
        private bool _virtualMixer;

        /// <summary>Previous mixer sample for detecting explicit transport seeks.</summary>
        private double? _lastHeard;

        /// <summary>Playback end reported by the audio mixer.</summary>
        private bool _ended;

        /// <summary>The duration of the decoded track in seconds.</summary>
        private float _duration;

        /// <summary>The last whole second sent to the command-line playback trace.</summary>
        private int _lastSecond = -1;

        /// <summary>Original chart time and progress formatter.</summary>
        private TimeDisplayer _time = null!;

        /// <summary>Original sub-display metadata controller.</summary>
        private ChartInfoDisplayer _chartInfo = null!;

        /// <summary>The converted chart error display.</summary>
        private Label _status = null!;

        /// <summary>Progress of the active original online chart transfer.</summary>
        private readonly NetProgress _download = new();

        /// <summary>Localized loading label for the active resource.</summary>
        private string? _downloadLabel;

        /// <summary>Previous fraction shown on the source label and cabinet LEDs.</summary>
        private float _downloadFraction;

        /// <summary>Begins loading the selected chart, keeping all Godot object access on the main thread.</summary>
        public override void _Ready()
        {
            var session = PlayerSession.Instance;
            session.Enter(this);
            if (session.Round?.Current is not ISongDetail song)
            {
                SetProcess(false);
                Callable.From(() => session.Switch(MajScenes.Title)).CallDeferred();
                return;
            }
            MajInstances.AudioManager.StopSFX("bgm_select.mp3");
#if GODOT_PC
            if (MajEnv.SystemSettings.Common.HideCursorInGame)
            {
                Input.MouseMode = Input.MouseModeEnum.Hidden;
            }
#endif
            _round = session.Round;
            var history = ScoreManager.GetScore(song, MajEnv.RuntimeConfig.List.SelectedDiff).Acc;
            var user = MajEnv.UserSettings;
            var system = MajEnv.SystemSettings;
            Mods = new GameModInfo(system.Mod, user.Game);
            if (_round.IsDanMode)
            {
                Mods = GameplayChart.WithDanSettings(Mods, _round.DanInfo!);
            }
            (_audioOffset, _displayOffset) = GameplayChart.GetOffsets(user, system, _round.ChartSettings);
            _player = GetNode<AudioStreamPlayer>("NoteAudioManager");
            _player.Finished += OnTrackEnded;
            _player.VolumeLinear = Math.Clamp(user.Volume.Track + _round.ChartSettings.TrackVolumeOffset, 0, 2);
            _field = GetNode<Playfield>("Notes");
            _background = new BGManager(GetNode<Control>("CanvasTemplate/Main_Display/Background"));
            _background.SetBrightness(0);
            _time = new TimeDisplayer(GetNode<Control>(Hud + "/Time"));
            _status = GetNode<Label>("CanvasTemplate/Sub_Cover/ErrText");
            _playback = new NotePlayback(_field, _player, Mods, _round);
            _manager.Initialize(this, _round, _playback, history);
            UiInputRouter.Register(_manager, this);
            _status.Text = string.Empty;
            _status.Show();
            ChartDisplay.HidePreview(GetNode<Control>("CanvasTemplate/Sub_Display/Static/ChartAnalyzer"));
            var indicators = GetNode<Control>("CanvasTemplate/Sub_Display/Static/Indicators");
#if GODOT_PC
            indicators.GetNode<Control>("Pause").Hide();
#endif
            _recorder = new RecorderStatusDisplayer(indicators.GetNode<TextureRect>("RecorderStateDisplayer"));
            _subBackground = new LoadSubBg(GetNode<TextureRect>("CanvasTemplate/Sub_Display/Static/BG"));
            SkipControl = GetNode<Control>("CanvasTemplate/Main_Display/SkipBtn");
            SkipControl.Hide();
            var level = (int)_round.CurrentLevel;
            _chartInfo = new ChartInfoDisplayer(GetNode<Control>(Info));
            _chartInfo.SetMetadata(song, _round.CurrentLevel);
            var color = GetMeta("difficulty_colors").AsColorArray()[level];
            GetNode<Control>(Info + "/EmbeddedSongCoverDisplayer/LevelCircle").SelfModulate = color;
            GetNode<Control>(Info + "/EmbeddedSongCoverDisplayer/BG/LevelColor").SelfModulate = color;
            _infoHeader = new InfoHeaderAnimator(GetNode<Control>("CanvasTemplate/Main_Display/CenterInfoDisplayer/Header"), this);
            Counter.BindDisplay(this, history, Mods.AutoPlay != AutoplayModeOption.Disable);
            _load = PrepareAsync(song, level, _loading.Token);
        }

        /// <summary>Shows the current preparation step unless the player is already leaving.</summary>
        /// <param name="message">Localized loading message.</param>
        private void ShowLoading(string message)
        {
            if (!_finishing)
            {
                PlayerSession.Instance.SetLoadingText(message);
            }
        }

        /// <summary>Resets progress as GamePlayManager advances to another resource.</summary>
        /// <param name="key">Original localized download label key.</param>
        private void BeginDownload(string key)
        {
            _download.Reset();
            _downloadFraction = 0;
            _downloadLabel = PlayerSession.Instance.Text(key) + "...";
            ShowLoading(_downloadLabel);
        }

        /// <summary>Samples the source transfer without touching scene controls from a network thread.</summary>
        private void DisplayDownload()
        {
            if (_downloadLabel == null)
            {
                return;
            }
            var percent = Math.Clamp(_download.Percent, 0, 1);
#if GODOT_PC
            _manager.LedRingLoadingUpdate(percent, _downloadFraction);
#endif
            _downloadFraction = percent;
            ShowLoading($"{_downloadLabel}\n{percent * 100:F2}%");
        }

        /// <summary>Loads an online round in the source manager's track, chart, image and movie order.</summary>
        /// <param name="song">Selected entry in the original online chart cache.</param>
        /// <param name="token">Cancelled when leaving the gameplay scene.</param>
        /// <returns>Completion of every download.</returns>
        /// <exception cref="OperationCanceledException">The player left during preparation.</exception>
        /// <exception cref="HttpException">A requested resource could not be retrieved.</exception>
        private async Task LoadOnlineAsync(OnlineSongDetail song, CancellationToken token)
        {
            BeginDownload("MAJTEXT_DOWNLOADING_AUDIO_TRACK");
            if (AudioManager.UsesGodotMixer)
            {
                await song.GetTrackPathAsync(_download, token);
            }
            else
            {
                await song.GetAudioTrackAsync(_download, token).AsTask();
            }
            token.ThrowIfCancellationRequested();
            BeginDownload("MAJTEXT_DOWNLOADING_MAIDATA");
            await song.GetMaidataAsync(false, _download, token);
            token.ThrowIfCancellationRequested();
            BeginDownload("MAJTEXT_DOWNLOADING_PICTURE");
            await song.GetCoverPathAsync(true, _download, token);
            token.ThrowIfCancellationRequested();
            if (!_round.ChartSettings.DisableVideoBG && !MajEnv.UserSettings.Game.SkipVideoDownload)
            {
                BeginDownload("MAJTEXT_DOWNLOADING_VIDEO");
                await song.GetVideoPathAsync(_download, token);
                token.ThrowIfCancellationRequested();
            }
            _downloadLabel = null;
            ShowLoading(string.Empty);
        }

        /// <summary>Opens the track with the backend selected for this device.</summary>
        /// <param name="song">The selected chart.</param>
        /// <param name="token">The loading lifetime token.</param>
        /// <returns>PCM for the engine mixer, or null when the shared BASS service owns playback.</returns>
        /// <exception cref="OperationCanceledException">The player left during preparation.</exception>
        /// <exception cref="InvalidAudioTrackException">The track cannot be decoded.</exception>
        private async Task<byte[]?> LoadTrackAsync(ISongDetail song, CancellationToken token)
        {
            if (AudioManager.UsesGodotMixer)
            {
                var pcm = Array.Empty<byte>();
                try
                {
                    pcm = await Task.Run(() => TrackDecoder.Decode(song.TrackPath, token, Mods.PlaybackSpeed), token);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    MajDebug.LogError(nameof(TrackDecoder), error);
                }
                token.ThrowIfCancellationRequested();
                if (pcm.Length == 0)
                {
                    throw new InvalidAudioTrackException("Failed to decode audio track", string.Empty);
                }
                _duration = pcm.Length / (4f * TrackDecoder.SampleRate);
                return pcm;
            }
            var sample = await song.GetAudioTrackAsync(token: token).AsTask();
            token.ThrowIfCancellationRequested();
            if (sample is null || sample.IsEmpty)
            {
                throw new InvalidAudioTrackException("Failed to decode audio track", string.Empty);
            }
            _music = sample;
            _music.SetVolume(_player.VolumeLinear);
            _music.Speed = Mods.PlaybackSpeed;
            _music.IsLoop = false;
            _music.CurrentSec = 0;
            _duration = (float)(_music.Length.TotalSeconds / Mods.PlaybackSpeed);
            return null;
        }

        /// <summary>Selects the original cover or movie and keeps it dark until the lead-in.</summary>
        /// <param name="song">The selected chart with its downloaded resources.</param>
        /// <param name="token">The loading lifetime token.</param>
        /// <returns>Completion of the first movie frame or the cover fallback.</returns>
        private async Task InitBackgroundAsync(ISongDetail song, CancellationToken token)
        {
            if (MajEnv.UserSettings.Game.BackgroundDim < 1f)
            {
                var isNeed2DownloadVideo = song is OnlineSongDetail { IsVideoLoaded: false };
                var cover = await PlayerSession.Instance.ReadCoverAsync(song, token);
                var skipVideo = _round.ChartSettings.DisableVideoBG
                    || (MajEnv.UserSettings.Game.SkipVideoDownload && isNeed2DownloadVideo);
                if (skipVideo || string.IsNullOrEmpty(song.VideoPath))
                {
                    _background.SetBackgroundPic(cover);
                }
                else
                {
                    await _background.SetMovieAsync(song.VideoPath, cover);
                }
            }
            _background.SetBrightness(0f);
        }

        /// <summary>Loads an independent set of timings so a retry cannot accumulate the chart offset.</summary>
        /// <param name="song">The selected local chart directory.</param>
        /// <param name="level">The selected MajSimai chart slot.</param>
        /// <param name="token">The scene lifetime token.</param>
        /// <returns>The decoded track, ready for the Godot mixer.</returns>
        /// <exception cref="OperationCanceledException">The scene was closed.</exception>
        /// <exception cref="EmptyChartException">The selected slot has no playable notes.</exception>
        /// <exception cref="InvalidAudioTrackException">The track cannot be decoded.</exception>
        /// <exception cref="InvalidSimaiMarkupException">The chart contains a syntax error.</exception>
        private async Task<byte[]?> PrepareAsync(ISongDetail song, int level, CancellationToken token)
        {
            if (song is OnlineSongDetail online)
            {
                await LoadOnlineAsync(online, token);
            }
            _chartInfo.SetCover(await PlayerSession.Instance.ReadCoverAsync(song, token));
            var pcm = await LoadTrackAsync(song, token);
            await InitBackgroundAsync(song, token);
            token.ThrowIfCancellationRequested();
            ShowLoading("MAJTEXT_DESERIALIZATION".i18n() + "...");
            var file = await song.GetMaidataAsync(true, token: token);
            token.ThrowIfCancellationRequested();
            var content = file.Charts[level].Fumen;
            if (string.IsNullOrEmpty(content))
            {
                throw new EmptyChartException();
            }
            var mirror = MajEnv.UserSettings.Game.Mirror;
            if (mirror != MirrorOption.Off)
            {
                content = SimaiMirror.NoteMirrorHandle(content, mirror);
            }
            var chart = await SimaiParser.ParseChartAsync(song.Levels[level], song.Designers[level], content);
            token.ThrowIfCancellationRequested();
            (_videoSeek, _videoWait) = GameplayChart.GetVideoTiming(file.Commands);
            if (_round.IsPracticeMode && _round.TimeRange is Range<double> range)
            {
                chart = chart.Clamp(new Range<double>(range.Start - file.Offset, range.End - file.Offset));
                _start = (float)Math.Max(0, range.Start - 3);
            }
            if (MajEnv.UserSettings.Judge.AutoAdjustAudioOffset)
            {
                var source = _music as IPcmSource ?? new TrackDecoder(song.TrackPath);
                var analysis = await OffsetAnalysisService.AnalyzeAndStoreAsync(song, level, _round.ChartSettings, source, token).AsTask();
                token.ThrowIfCancellationRequested();
                if (analysis != null && analysis.Confidence != OffsetConfidence.Unreliable)
                {
                    _audioOffset += (float)(analysis.DeltaMilliseconds / 1000);
                }
            }
            chart = GameplayChart.ApplyModifiers(chart, Mods, file.Offset + _audioOffset, _displayOffset);
            var graph = GetNode<TextureRect>("CanvasTemplate/Sub_Display/Static/ChartAnalyzer/Graph");
            ChartDisplay.Bind(graph, chart, _audioOffset, DisplayLength);
            var clock = file.Commands.FirstOrDefault(x => x.Prefix == "clock_count");
            var count = int.TryParse(clock.Value, out var clocks) ? clocks : 4;
            await LoadNotesAsync(chart, _round.IsPracticeMode ? 0 : count, token);
#if GODOT_PC
            CabinetLed.SetAllLight(LedColor.white);
#endif
            var sounds = _playback.Sounds;
            _leadIn = GameplayChart.GetLeadIn(MajEnv.UserSettings.Game.LeadInTime,
                sounds.FirstClockTiming, _playback.FirstNoteAppearTiming);
            var preRoll = 0f;
            if (_music != null && !_round.IsPracticeMode && Mods.PlaybackSpeed == 1f)
            {
                var sample = AudioManager.TryCreatePreRollMusic(_music, _leadIn + GameplayChart.PreRollMargin);
                if (sample is PreRollAudioSample wrapped)
                {
                    _music = wrapped;
                    _music.SetVolume(_player.VolumeLinear);
                    preRoll = (float)wrapped.PreRollSeconds;
                    _leadIn = preRoll;
                }
            }
            await sounds.BuildAnswerTrack(preRoll);
            token.ThrowIfCancellationRequested();
            var pending = ListManager.WaitForBackgroundTaskSuspendAsync();
            if (!pending.IsCompleted)
            {
                ShowLoading(PlayerSession.Instance.Text("MAJTEXT_WAITING_FOR_BACKGROUND_TASKS_SUSPEND") + "...");
                while (!pending.IsCompleted)
                {
                    await PlayerSession.Instance.NextFrameAsync(token);
                }
                GC.Collect();
                await Task.Delay(2000, token);
            }
            ListManager.ObserveBackgroundFailure(pending);
            token.ThrowIfCancellationRequested();
            if (Recorder.IsEnabled)
            {
                ShowLoading(PlayerSession.Instance.Text("MAJTEXT_WAITING_FOR_RECORDER") + "...");
                var filename = $"{song.Title}_{song.Designers[level]}";
#if GODOT_ANDROID
                try
                {
                    await Recorder.StartRecordAsync(filename);
                }
                catch (Exception error) when (MajEnv.SystemSettings.Common.RecordMode == RecordModeOption.FFmpeg)
                {
                    var output = Recording.Android.AndroidCapturePolicy.IsOutputUnavailable(error);
                    if (!output && !Recording.Android.AndroidCapturePolicy.IsHardwareUnavailable(error))
                    {
                        throw;
                    }
                    var key = output ? "MAJTEXT_RECORDING_SAVE_FAILED" : "MAJTEXT_ERR_HARDWARE_RECORDING";
                    MajDebug.LogError(nameof(Recorder), $"Cannot start Android hardware recording: {error.Message}");
                    PlayerSession.Instance.SetLoadingText(key.i18n(), Colors.Red);
                    await Task.Delay(1500, token);
                }
#else
                await Recorder.StartRecordAsync(filename);
#endif
                token.ThrowIfCancellationRequested();
            }
            ShowLoading("Loading...");
            GC.Collect();
            await Task.Delay(1000, token);
            if (MajEnv.UserSettings.Game.ManualStartGame)
            {
                ShowLoading("MAJTEXT_GAME_PRESS_4TH_BUTTON_TO_CONTINUE".i18n() + "...");
                _manager.WaitingForManualStart = true;
                while (_manager.WaitingForManualStart)
                {
                    await PlayerSession.Instance.NextFrameAsync(token);
                }
                ShowLoading("Loading...");
            }
            return pcm;
        }

        /// <summary>Loads the notes while the canvas and the button ring show the progress.</summary>
        /// <param name="chart">The chart after the user's modifiers.</param>
        /// <param name="clockCount">Count-in length, or zero in practice mode.</param>
        /// <param name="token">The loading lifetime token.</param>
        /// <returns>Completion of the note pools and the answer schedule.</returns>
        /// <exception cref="OperationCanceledException">The player left during preparation.</exception>
        /// <exception cref="InvalidSimaiMarkupException">A note or slide path could not be created.</exception>
        private async Task LoadNotesAsync(SimaiChart chart, int clockCount, CancellationToken token)
        {
            var session = PlayerSession.Instance;
            var loading = _playback.LoadAsync(chart, clockCount, token, _music);
            var lastPercent = 0f;
            while (!loading.IsCompleted)
            {
                var progress = _playback.LoadProgress;
                var percent = (float)Math.Clamp(progress, 0, 1);
                ShowLoading(GameplayChart.GetLoadingText(progress));
#if GODOT_PC
                _manager.LedRingLoadingUpdate(percent, lastPercent);
#endif
                lastPercent = percent;
                await session.NextFrameAsync(CancellationToken.None);
            }
#if GODOT_PC
            if (loading.IsCanceled)
            {
                CabinetLed.SetAllLight(LedColor.white);
            }
#endif
            if (loading.Exception is { InnerException: { } error })
            {
                if (!_finishing)
                {
                    session.SetLoadingText(GameplayChart.GetLoadFailureText(error), Colors.Red);
                }
#if GODOT_PC
                CabinetLed.SetAllLight(LedColor.red);
#endif
                MajDebug.LogException(loading.Exception);
            }
            await loading;
            ShowLoading(GameplayChart.GetLoadingText(1));
            await session.NextFrameAsync(token);
        }

        /// <summary>Starts real mixer playback after the loaders complete successfully.</summary>
        /// <param name="pcm">Engine mixer PCM or null when the shared BASS service owns playback.</param>
        private void Play(byte[]? pcm)
        {
            if (pcm != null)
            {
                _player.Stream = TrackDecoder.CreateStream(pcm);
                _duration = (float)_player.Stream.GetLength();
                _latency = (float)AudioServer.GetOutputLatency();
                _virtualMixer = AudioServer.GetDriverName() == "Dummy";
            }
            var now = MajTimeline.UnscaledTime.TotalSeconds;
            if (_round.IsPracticeMode)
            {
                // The source seeks into the track without waiting for the lead-in.
                _leadIn = 0;
                Seconds = _start / Mods.PlaybackSpeed;
            }
            else
            {
                Seconds = -_leadIn;
            }
            _startAt = now + _leadIn;
            if (_music is PreRollAudioSample)
            {
                StartNativeMusic(now, -_leadIn);
            }
            _status.Text = string.Empty;
            Counter.OnLateUpdate();
            if (pcm != null)
            {
                GD.Print($"[Game] {Counter.NoteSum} notes, {_duration:F3}s, {pcm.Length / 4} stereo frames, {AudioServer.GetDriverName()}");
            }
            else
            {
                GD.Print($"[Game] {Counter.NoteSum} notes, {_duration:F3}s, {_music!.GetType().Name}, answer={HasAnswerTrack}");
            }
        }

        /// <summary>Starts the original music and answer channels from the same source sample time.</summary>
        /// <param name="now">The paired monotonic time at the play request.</param>
        /// <param name="sourcePosition">Original track position, including any negative pre-roll.</param>
        private void StartNativeMusic(double now, double sourcePosition)
        {
            _startedAt = now;
            _manager.BindNativeMusic(_music!, _playback.Sounds, now, _start / Mods.PlaybackSpeed);
            _music!.CurrentSec = sourcePosition;
            _music.Play();
            _playback.Sounds.SeekAnswerTrack(sourcePosition, Mods.PlaybackSpeed);
            _playback.Sounds.PlayAnswerTrack();
        }

        /// <summary>Uses the original continuous clock to follow the native device's audible position.</summary>
        /// <param name="now">The same unscaled time as the input frame.</param>
        private void AdvanceNativeMusic(double now)
        {
            var music = _music!;
            var speed = Mods.PlaybackSpeed;
            if (!_startedAt.HasValue)
            {
                StartNativeMusic(now, _start);
                _startAt = now - _start / speed;
                if (_round.IsPracticeMode)
                {
                    music.SetVolume(0);
                    CreateTween().TweenMethod(Callable.From<float>(music.SetVolume), 0f, _player.VolumeLinear, 3);
                }
            }
            Seconds = _manager.AudioTimeUpdate(now, (float)(now - _startAt), out var available);
            if (Seconds >= 0 && !music.IsPlaying && !available)
            {
                OnTrackEnded();
            }
        }

        /// <summary>Stops all synchronized playback channels before a scene change or retry.</summary>
        private void StopMusic()
        {
            _player?.Stop();
            _music?.Stop();
            _playback?.Sounds?.StopAnswerTrack();
        }

        /// <summary>Uses the audio clock until the last buffer, then allows outstanding judgment windows to expire.</summary>
        private void OnTrackEnded()
        {
            _ended = true;
            GD.Print($"[Game] Audio finished at {Seconds:F3}s");
        }

        /// <summary>Advances loading, the chart clock and the live note window for one rendered frame.</summary>
        /// <param name="delta">Elapsed seconds since the last rendered frame.</param>
        public override void _Process(double delta)
        {
            _recorder.OnLateUpdate();
            if (_effect != null)
            {
                _effect.Display(_effectTime);
                _effectTime += SceneTiming.LimitDelta(delta);
            }
            if (_finishing)
            {
                UpdateEnding(delta);
                return;
            }
            if (!_playing)
            {
                UpdateLoading();
                return;
            }
            var previous = Seconds;
            AdvanceClock(delta);
            UpdateBackground(Seconds - previous);
            UpdateInfoHeader(delta);
            _time.OnPreUpdate(Seconds, DisplayLength);
            _playback.Update(Seconds, DisplayLength);
            if (_lastSecond != (int)Seconds)
            {
                _lastSecond = (int)Seconds;
                if (OS.IsStdOutVerbose())
                {
                    GD.Print(FormattableString.Invariant($"[AudioClock] {Seconds:R}"));
                }
            }
            if (!Counter.IsGameOver)
            {
                UiInputRouter.Dispatch(InputManager.CurrentUiFrame);
            }
            if (!_finishing)
            {
                _manager.OnLateUpdate();
            }
            ObserveTransition();
        }

        /// <summary>Keeps the judgment effects and the background movie running after the chart has ended.</summary>
        /// <param name="delta">Elapsed seconds since the last rendered frame.</param>
        private void UpdateEnding(double delta)
        {
            // The source starts its result delay at the chart duration. The native device
            // may still be draining the final buffer, without a Godot Finished signal.
            if (_manager.State == GamePlayStatus.WaitForEnd && !_ended && _music != null)
            {
                AdvanceNativeMusic(MajTimeline.UnscaledTime.TotalSeconds);
            }
            if (_playing)
            {
                UpdateBackground(delta);
                UpdateInfoHeader(delta);
                _playback.UpdateEffects();
            }
            ObserveTransition();
        }

        /// <summary>Returns to the song list when the pending scene transition has failed.</summary>
        private void ObserveTransition()
        {
            if (_exitTask?.Exception is not { } failure)
            {
                return;
            }
            MajDebug.LogError(nameof(GameScene), $"Transition failed. {failure.GetBaseException()}");
            _exitTask = null;
            _finishing = true;
            PlayerSession.Instance.Switch(MajScenes.List, false);
        }

        /// <summary>Waits for the chart, the manual start and the opening motion while accepting gameplay shortcuts.</summary>
        private void UpdateLoading()
        {
            UiInputRouter.Dispatch(InputManager.CurrentUiFrame);
            if (_finishing || _load == null)
            {
                return;
            }
            if (!_load.IsCompleted)
            {
                DisplayDownload();
                return;
            }
            try
            {
                var pcm = _load.GetAwaiter().GetResult();
                if (_opening == null)
                {
                    PlayerSession.Instance.SetLoadingText(string.Empty);
                    _opening = PlayerSession.Instance.FadeOutAsync();
                }
                if (!_opening.IsCompleted)
                {
                    return;
                }
                _opening.GetAwaiter().GetResult();
                Play(pcm);
                _manager.State = GamePlayStatus.Running;
                _playing = true;
            }
            catch (OperationCanceledException error)
            {
                MajDebug.LogWarning(error);
            }
            catch (Exception error)
            {
                ShowFailure(error);
            }
            _load = null;
        }

        /// <summary>Displays the original loading error and leaves only for an empty chart or an OBS failure.</summary>
        /// <param name="error">Exception thrown while preparing the round.</param>
        private void ShowFailure(Exception error)
        {
            var failure = new ChartLoadFailure(error);
            if (failure.ReturnsToList)
            {
                InputManager.ClearAllSubscriber();
            }
            PlayerSession.Instance.SetLoadingText(failure.Message, Colors.Red);
            if (failure.ReturnsToList)
            {
                ScheduleExit(MajScenes.List, 1000, 500);
                return;
            }
            MajDebug.LogError(nameof(GameScene), error);
        }

        /// <summary>Samples the clock of the active audio backend.</summary>
        /// <param name="delta">Elapsed seconds since the last rendered frame.</param>
        private void AdvanceClock(double delta)
        {
            var now = MajTimeline.UnscaledTime.TotalSeconds;
            if (_ended)
            {
                Seconds += (float)delta;
            }
            else if (!_startedAt.HasValue && now < _startAt)
            {
                Seconds = (float)(now - _startAt);
            }
            else if (_music != null)
            {
                AdvanceNativeMusic(now);
            }
            else
            {
                var initial = _start / Mods.PlaybackSpeed;
                if (!_startedAt.HasValue)
                {
                    _player.Play(initial);
                    _startedAt = now;
                    if (_round.IsPracticeMode)
                    {
                        var volume = _player.VolumeLinear;
                        _player.VolumeLinear = 0;
                        CreateTween().TweenProperty(_player, "volume_linear", volume, 3);
                    }
                }
                var heard = _player.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix() - _latency;
                var fallback = now - _startedAt.Value + initial;
                // A virtual mixer can produce samples much slower than real time under load.
                // In that case its sample cursor is the only advancing playback reference.
                if (_virtualMixer)
                {
                    // Interpolation inside a simulated mix can overshoot the next published sample.
                    // Keep the wall input monotonic so that interval is never integrated twice.
                    heard = Math.Max(_lastHeard ?? initial, heard);
                }
                var clockTime = _virtualMixer ? _startedAt.Value + heard - initial : now;
                if (_lastHeard.HasValue && heard - _lastHeard.Value - delta > 1)
                {
                    // The source clock rejects discontinuities. A Godot transport seek starts a new clock segment.
                    _manager.Clock.Reset(clockTime, heard, heard);
                }
                _lastHeard = heard;
                Seconds = (float)_manager.Clock.TickFromPlaybackStart(clockTime, fallback, initial, _startedAt, heard);
                _manager.UpdateHostDiagnostics((float)(heard - Seconds), _latency, Seconds);
            }
        }

        /// <summary>Applies the lead-in fade and movie start of the source manager, then advances the movie.</summary>
        /// <param name="elapsed">Playback seconds since the previous frame.</param>
        private void UpdateBackground(double elapsed)
        {
            _background.Advance(elapsed);
            var brightness = 1 - MajEnv.UserSettings.Game.BackgroundDim;
            if (!_backgroundReady && Seconds < 0 && !_round.IsPracticeMode)
            {
                var fade = GameplayChart.GetBackgroundFade(Seconds, _playback.Sounds.FirstClockTiming);
                _background.SetBrightness(fade * brightness);
                return;
            }
            if (!_backgroundReady)
            {
                _backgroundReady = true;
                _videoPending = true;
                _background.SetBrightness(brightness);
                ShowInfoHeader();
            }
            if (_videoPending && _timer.ElapsedSecondsAsFloat >= _videoWait)
            {
                _videoPending = false;
                var position = GameplayChart.GetVideoStart(_start, _videoSeek, Mods.PlaybackSpeed);
                MajDebug.LogDebug(nameof(GameScene), $"Start playing video at {position}s");
                _background.PlayVideo(position, Mods.PlaybackSpeed);
            }
            if (_background.IsVideoEnded)
            {
                _background.SetBrightness(0);
            }
        }

        /// <summary>Opens the title of the center display with the music and schedules the end of a score title.</summary>
        private void ShowInfoHeader()
        {
            MajDebug.LogInfo($"Chart playback speed: {Mods.PlaybackSpeed}x");
            _infoHeader.FadeIn();
            if (!_round.IsDanMode && GameplayChart.HidesInfoHeader(MajEnv.UserSettings.Display.BGInfo))
            {
                _headerFadeOut = _round.IsPracticeMode ? 0 : 3;
            }
        }

        /// <summary>Advances the title of the center display and its delayed end.</summary>
        /// <param name="delta">Elapsed seconds since the last rendered frame.</param>
        private void UpdateInfoHeader(double delta)
        {
            if (_headerFadeOut.HasValue && !_loading.IsCancellationRequested)
            {
                _headerFadeOut -= delta;
                if (_headerFadeOut <= 0)
                {
                    _headerFadeOut = null;
                    _infoHeader.FadeOut();
                }
            }
            _infoHeader.Update(delta);
        }

        /// <summary>Starts the result transition requested by the original end-of-track logic.</summary>
        /// <param name="delayMilliseconds">Time to display the current field or combo animation.</param>
        internal void FinishTrack(int delayMilliseconds)
        {
            ScheduleExit(MajScenes.Result, delayMilliseconds);
        }

        /// <summary>Applies the scene and transport changes requested by the source FnController.</summary>
        /// <param name="action">Recognized gameplay command.</param>
        /// <param name="enforced">Whether the configured rank or combo target was lost.</param>
        internal void PerformShortcut(FnController.FnAction action, bool enforced)
        {
            var session = PlayerSession.Instance;
            var target = MajScenes.List;
            var delay = 0;
            switch (action)
            {
                case FnController.FnAction.FastPractice:
                    if (_duration <= 0)
                    {
                        return;
                    }
                    var length = _duration * Mods.PlaybackSpeed;
                    var range = GameplayChart.GetFastPracticeRange(Seconds, Mods.PlaybackSpeed, length);
                    session.Round = _round.CreatePractice(range);
                    target = MajScenes.Practice;
                    break;
                case FnController.FnAction.TrackSkip:
                case FnController.FnAction.QuickTrackSkip:
                    if (_round.IsPracticeMode)
                    {
                        session.Round = _round.CreatePractice(_round.TimeRange);
                        target = MajScenes.Practice;
                        delay = action == FnController.FnAction.QuickTrackSkip ? 500 : 2000;
                    }
                    break;
                case FnController.FnAction.FastRetry:
                    target = MajScenes.Game;
                    delay = 400;
                    break;
                default:
                    return;
            }
            var isPlayerRetry = action == FnController.FnAction.FastRetry && !enforced;
            if (isPlayerRetry)
            {
                GD.Print("[Game] FastRetry enforced=False");
                _exitTask ??= RetryAsync();
                return;
            }
            _videoPending = false;
            _loading.Cancel();
            StopMusic();
            _playback.Sounds?.Clear();
            GD.Print($"[Game] {action} enforced={enforced}");
            if (!enforced)
            {
                ScheduleExit(target, 0, delay);
                return;
            }
            PlayGameOver();
            if (action == FnController.FnAction.FastRetry)
            {
                _finishing = true;
                _exitTask = RestartAfterFailureAsync();
                return;
            }
            ScheduleExit(target, 5000, delay);
        }

        /// <summary>Closes the canvas over the running chart, then reloads it like the source FastRetry.</summary>
        /// <returns>The transition task observed by the process loop.</returns>
        private async Task RetryAsync()
        {
            var token = _lifetime.Token;
            await PlayerSession.Instance.FadeInAsync();
            token.ThrowIfCancellationRequested();
            _finishing = true;
            _loading.Cancel();
            await FinishRecordingAsync(token);
            await Task.Delay(400, token);
            ClearResources();
            PlayerSession.Instance.Switch(MajScenes.Game, false);
        }

        /// <summary>Stops the recorder and keeps the canvas closed until its output has been saved.</summary>
        /// <param name="token">The scene lifetime token.</param>
        /// <returns>Completion of the recording, including a failed one.</returns>
        /// <exception cref="OperationCanceledException">The application is closing.</exception>
        private static async Task FinishRecordingAsync(CancellationToken token)
        {
            var session = PlayerSession.Instance;
            var saving = Recorder.StopRecordAsync();
            while (!saving.IsCompleted)
            {
                session.SetLoadingText(session.Text("MAJTEXT_WAITING_FOR_RECORDER") + "...");
                await session.NextFrameAsync(token);
            }
            session.SetLoadingText(string.Empty);
            if (saving.Exception != null)
            {
                MajDebug.LogWarning(nameof(Recorder), session.Text("MAJTEXT_RECORDING_SAVE_FAILED"));
            }
        }

        /// <summary>Releases what the source controller drops before it opens the next scene.</summary>
        private void ClearResources()
        {
            _playback.Sounds?.Clear();
            _loading.Cancel();
            InputManager.ClearAllSubscriber();
            PlayerSession.Instance.SetLoadingText(string.Empty);
            GC.Collect();
        }

        /// <summary>Shows the failed round before reloading it without waiting for the closing motion.</summary>
        /// <returns>The transition task observed by the process loop.</returns>
        private async Task RestartAfterFailureAsync()
        {
            var token = _lifetime.Token;
            await Task.Delay(5000, token);
            _ = PlayerSession.Instance.FadeInAsync();
            await Task.Delay(400, token);
            ClearResources();
            PlayerSession.Instance.Switch(MajScenes.Game, false);
        }

        /// <summary>Starts the source movie when Unity would activate its LoadVideoFromSA object.</summary>
        /// <param name="name">Serialized effect name.</param>
        private void PlayEffect(string name)
        {
            _effect?.Dispose();
            _effectTime = 0;
            _effect = VideoSurface.PlayEffect(GetNode<TextureRect>("Effects/" + name));
        }

        /// <summary>Resizes a playing movie after the user changes the output display.</summary>
        internal void RefreshEffect()
        {
            _effect?.PositionEffect();
        }

        /// <summary>Begins the same game-over effect and sample as the Unity gameplay controller.</summary>
        private void PlayGameOver()
        {
            PlayEffect("GameOverEffect");
            MajInstances.AudioManager.PlaySFX("GameOver.wav");
        }

        /// <summary>Stops judgment and owns the transition through the next scene.</summary>
        /// <param name="target">The scene chosen by the gameplay controller.</param>
        /// <param name="before">Effect time in milliseconds before closing the canvas.</param>
        /// <param name="after">Wait in milliseconds with the canvas closed.</param>
        private void ScheduleExit(MajScenes target, int before, int after = 0)
        {
            _finishing = true;
            _exitTask ??= ExitAsync(target, before, after);
        }

        /// <summary>Waits for the original effect and fade durations before leaving the round.</summary>
        /// <param name="target">Destination scene.</param>
        /// <param name="before">Delay before the fade in milliseconds.</param>
        /// <param name="after">Delay after the fade in milliseconds.</param>
        /// <returns>The transition task observed by the process loop.</returns>
        private async Task ExitAsync(MajScenes target, int before, int after)
        {
            var token = _lifetime.Token;
            var session = PlayerSession.Instance;
            await Task.Delay(before, token);
            await session.FadeInAsync();
            await Task.Delay(after, token);
            token.ThrowIfCancellationRequested();
            ClearResources();
            if (target is MajScenes.Result or MajScenes.TotalResult)
            {
                // The result screen stops the recorder, so the take includes the score.
                for (var frame = 0; frame < 5; frame++)
                {
                    await session.NextFrameAsync(token);
                }
                session.Switch(target);
                return;
            }
            await session.NextFrameAsync(token);
            await FinishRecordingAsync(token);
            session.Switch(target, false);
        }

        /// <summary>Checks the original statistics just before the game controller snapshots this stage.</summary>
        [System.Diagnostics.Conditional("DEBUG")]
        internal void ValidateJudgments()
        {
#if DEBUG
            var snapshot = Counter.CaptureDebugInfo();
            foreach (var problem in snapshot.FindInconsistencies())
            {
                MajDebug.LogError(nameof(ObjectCounter), problem);
            }
            if (OS.IsStdOutVerbose())
            {
                GD.Print($"[ObjectCounter] Judged {snapshot.JudgeStats.TotalJudgedCount}/{snapshot.NoteSum} DX={snapshot.DXScore}/{snapshot.TotalDXScore}");
            }
#endif
        }

        /// <summary>Plays the original game-over effect and returns to the course summary.</summary>
        internal void EndCourse()
        {
            _videoPending = false;
            StopMusic();
            _playback.Sounds.Clear();
            PlayGameOver();
            ScheduleExit(MajScenes.TotalResult, 5000);
        }

        /// <summary>Fades out both playback channels before advancing the original practice queue.</summary>
        /// <param name="delayMilliseconds">Delay selected by the shared controller for this combo state.</param>
        internal void AdvancePractice(int delayMilliseconds)
        {
            var session = PlayerSession.Instance;
            _finishing = true;
            if (_exitTask != null)
            {
                return;
            }
            var transition = CreateTween();
            transition.TweenInterval(delayMilliseconds / 1000.0);
            transition.TweenCallback(Callable.From(ClearResources));
            if (_music == null)
            {
                transition.TweenProperty(_player, "volume_linear", 0f, 1);
            }
            else
            {
                transition.TweenMethod(Callable.From<float>(_music.SetVolume), _player.VolumeLinear, 0f, 1);
            }
            transition.TweenCallback(Callable.From(StopMusic));
            transition.TweenInterval(0.2);
            transition.TweenCallback(Callable.From(() =>
            {
                if (_round.NextRound())
                {
                    session.Switch(MajScenes.Game, false);
                    return;
                }
                session.Switch(MajScenes.Result);
            }));
        }

        /// <summary>Activates the converted combo effect with its original sound and light program.</summary>
        /// <param name="result">The source score calculated after the final note.</param>
        internal void PlayComboEffect(GameResult result)
        {
            if (result.ComboState == ComboState.None)
            {
                return;
            }
#if GODOT_PC
            GamePlayManager.SetComboLights(result.ComboState);
#endif
            switch (result.ComboState)
            {
                case ComboState.APPlus:
                case ComboState.AP:
                    PlayEffect("AllPerfectEffect");
                    MajInstances.AudioManager.PlaySFX("bgm_explosion.mp3");
                    break;
                case ComboState.FCPlus:
                case ComboState.FC:
                    PlayEffect("FullComboEffect");
                    MajInstances.AudioManager.PlaySFX("bgm_explosion.mp3");
                    break;
            }
        }

        /// <summary>Stops the mixer and returns rented note buffers on every exit path.</summary>
        public override void _ExitTree()
        {
            _manager.State = GamePlayStatus.Ended;
            UiInputRouter.Unregister(_manager);
            _time?.Dispose();
#if GODOT_PC
            Input.MouseMode = Input.MouseModeEnum.Visible;
#endif
            _loading.Cancel();
            _loading.Dispose();
            _lifetime.Cancel();
            _lifetime.Dispose();
            _effect?.Dispose();
            _subBackground?.Dispose();
            _background?.Dispose();
            StopMusic();
            _playback?.Dispose();
            if (_music is PreRollAudioSample preRoll)
            {
                preRoll.Dispose();
            }
            _music = null;
            if (_player != null)
            {
                _player.Finished -= OnTrackEnded;
                var stream = _player.Stream;
                _player.Stop();
                _player.Stream = null;
                stream?.Dispose();
            }
        }
    }
}
