#nullable enable
using Godot;
using MajdataPlay.FFmpeg;
using MajdataPlay.Recording;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Hosts the video player and camera capturer of FFmpegTest on the decoder and encoder used by the game.</summary>
    /// <remarks>
    /// The exported properties are the serialized fields of both Unity components. In the editor, the FFmpegTest debugger tab
    /// provides the actions of their inspectors.
    /// </remarks>
    public sealed partial class FFmpegTestScene : Node
    {
        /// <summary>Seconds between two status messages to the debugger.</summary>
        private const double StatusInterval = 0.1;

        /// <summary>Gets or sets the local movie to open.</summary>
        [ExportGroup("FFmpegVideoPlayer")]
        [Export]
        public string Source { get; set; } = string.Empty;

        /// <summary>Gets or sets whether playback starts with the scene.</summary>
        [Export]
        public bool PlayOnAwake { get; set; }

        /// <summary>Gets or sets whether the movie restarts at its end.</summary>
        [Export]
        public bool Loop { get; set; }

        /// <summary>Gets or sets the playback rate.</summary>
        [Export(PropertyHint.Range, "0.0625,16")]
        public float PlaybackRate { get; set; } = 1;

        /// <summary>Gets or sets the number of decoded frames buffered for presentation.</summary>
        [Export(PropertyHint.Range, "1,8")]
        public int BufferedFrameLimit { get; set; } = 3;

        /// <summary>Gets or sets the timeout for blocking input operations in seconds.</summary>
        [Export(PropertyHint.Range, "1,60,or_greater")]
        public int IOTimeoutSeconds { get; set; } = 15;

        /// <summary>Gets or sets whether hardware decoding is preferred.</summary>
        [Export]
        public bool PreferHardwareDecoding { get; set; } = true;

        /// <summary>Gets or sets the preference for native texture sharing. Godot always uses the CPU upload fallback.</summary>
        [Export]
        public bool PreferNativeTextures { get; set; } = true;

        /// <summary>Gets or sets whether native GPU frames are required, which reports an error in Godot.</summary>
        [Export]
        public bool RequireHardwareDecoding { get; set; }

        /// <summary>Gets or sets the width of a recording.</summary>
        [ExportGroup("FFmpegCameraCapturer")]
        [Export]
        public int Width { get; set; } = 1920;

        /// <summary>Gets or sets the height of a recording.</summary>
        [Export]
        public int Height { get; set; } = 1080;

        /// <summary>Gets or sets the frame rate of a recording.</summary>
        [Export]
        public int FrameRate { get; set; } = 60;

        /// <summary>Gets or sets the preferred encoder backend.</summary>
        [Export]
        public VideoEncoderType PreferredEncoderType { get; set; } = VideoEncoderType.Software;

        /// <summary>Gets or sets the software encoder thread limit.</summary>
        [Export]
        public int MaximumSoftwareThreads { get; set; } = 8;

        /// <summary>Gets or sets the video format.</summary>
        [Export]
        public VideoEncodingFormat Format { get; set; } = VideoEncodingFormat.H264;

        /// <summary>Gets or sets the target bit rate in bits per second.</summary>
        [Export]
        public long BitRate { get; set; } = 8000000;

        /// <summary>Gets or sets the maximum bit rate in bits per second.</summary>
        [Export]
        public long MaximumBitRate { get; set; } = 16000000;

        /// <summary>Gets or sets the rate control mode.</summary>
        [Export]
        public VideoRateControlMode RateControlMode { get; set; } = VideoRateControlMode.VBR;

        /// <summary>Gets or sets the number of frames reserved for the encoder.</summary>
        [Export(PropertyHint.Range, "1,8")]
        public int CaptureFrameLimit { get; set; } = 6;

        /// <summary>Gets whether the first frame of the movie is visible.</summary>
        public bool IsPrepared { get; private set; }

        /// <summary>Gets whether the movie is playing.</summary>
        public bool IsPlaying { get; private set; }

        /// <summary>Gets the playback position in seconds.</summary>
        public double TimeSeconds { get; private set; }

        /// <summary>Gets the movie length in seconds, or zero while unknown.</summary>
        public double LengthSeconds => _movie?.Duration ?? 0;

        /// <summary>Gets whether a recording accepts frames.</summary>
        public bool IsRecording => _capture?.IsRecording == true;

        /// <summary>Gets the last playback or recording failure, or an empty string.</summary>
        public string LastError { get; private set; } = string.Empty;

        /// <summary>The converted RawImage.</summary>
        private TextureRect _surface = null!;

        /// <summary>The open movie, or null.</summary>
        private VideoSurface? _movie;

        /// <summary>The active recording, or null.</summary>
        private PlayerCapture? _capture;

        /// <summary>Cancels a recording when the scene closes.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>Whether playback starts once the first frame is visible.</summary>
        private bool _playWhenReady;

        /// <summary>Whether playback has reached the end of the movie.</summary>
        private bool _ended;

#if TOOLS
        /// <summary>Handles the actions of the FFmpegTest debugger tab.</summary>
        private Callable _debugger;

        /// <summary>Seconds since the last status message.</summary>
        private double _statusAge;
#endif

        /// <summary>Applies the source canvas scale and starts playback when requested.</summary>
        public override void _Ready()
        {
            var window = GetWindow();
            window.ContentScaleSize = GetMeta("reference_size").AsVector2I();
            window.ContentScaleAspect = Window.ContentScaleAspectEnum.KeepWidth;
            _surface = GetNode<TextureRect>("Canvas/FFmpeg");
            // Unity installs the opener before any scene. This scene runs without Init, which does it in the player.
            FileSystemFFmpegOutputFileOpener.Install();
#if TOOLS
            if (EngineDebugger.IsActive())
            {
                _debugger = Callable.From<string, Godot.Collections.Array, bool>(OnDebuggerMessage);
                EngineDebugger.RegisterMessageCapture("ffmpeg_test", _debugger);
            }
#endif
            if (PlayOnAwake && !string.IsNullOrWhiteSpace(Source))
            {
                Play();
            }
        }

        /// <summary>Presents the due frame and handles the end of the movie.</summary>
        /// <param name="delta">Time since the previous frame.</param>
        public override void _Process(double delta)
        {
            UpdateMovie(delta);
            if (_capture is { CanStartRecording: false, Error: { } failure })
            {
                Fail(failure);
                StopRecording();
            }
#if TOOLS
            SendStatus(delta);
#endif
        }

        /// <summary>Releases the movie and finishes an active recording.</summary>
        public override void _ExitTree()
        {
#if TOOLS
            if (EngineDebugger.IsActive())
            {
                EngineDebugger.UnregisterMessageCapture("ffmpeg_test");
            }
#endif
            Close();
            StopRecording();
            _lifetime.Cancel();
        }

        /// <summary>Opens the movie and shows its first frame.</summary>
        public void Preload()
        {
            if (_movie != null)
            {
                return;
            }
            LastError = string.Empty;
            try
            {
                if (string.IsNullOrWhiteSpace(Source))
                {
                    throw new InvalidOperationException("Set Url before preparing video.");
                }
                if (RequireHardwareDecoding)
                {
                    throw new NotSupportedException("Native GPU video playback is unavailable.");
                }
                _movie = new VideoSurface(_surface, Source, PreferHardwareDecoding, IOTimeoutSeconds, BufferedFrameLimit);
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        /// <summary>Starts or resumes playback. A finished movie starts again.</summary>
        public void Play()
        {
            Preload();
            if (_movie == null)
            {
                return;
            }
            if (!IsPrepared)
            {
                _playWhenReady = true;
                return;
            }
            if (_ended)
            {
                _ended = false;
                TimeSeconds = 0;
            }
            IsPlaying = true;
        }

        /// <summary>Pauses playback.</summary>
        public void Pause()
        {
            _playWhenReady = false;
            IsPlaying = false;
            _movie?.Pause();
        }

        /// <summary>Stops playback and returns to the first frame.</summary>
        public void Stop()
        {
            if (!IsPrepared)
            {
                Close();
                return;
            }
            Pause();
            _ended = false;
            TimeSeconds = 0;
            _movie!.Display(0);
            _movie.Pause();
        }

        /// <summary>Closes the movie and releases its frames.</summary>
        public void Close()
        {
            _movie?.Dispose();
            _movie = null;
            _playWhenReady = false;
            _ended = false;
            IsPlaying = false;
            IsPrepared = false;
            TimeSeconds = 0;
        }

        /// <summary>Records the window to a new video file until StopRecording is called.</summary>
        /// <param name="path">The local output path, whose extension selects the container.</param>
        public void StartRecording(string path)
        {
            if (_capture != null)
            {
                return;
            }
            LastError = string.Empty;
            var capture = new PlayerCapture(GetWindow(), null, CaptureFrameLimit);
            var options = capture.Options;
            options.Width = Width;
            options.Height = Height;
            options.FrameRate = FrameRate;
            options.PreferredEncoderType = PreferredEncoderType;
            options.MaximumSoftwareThreads = MaximumSoftwareThreads;
            options.Format = Format;
            options.BitRate = BitRate;
            options.MaximumBitRate = MaximumBitRate;
            options.RateControlMode = RateControlMode;
            _capture = capture;
            _ = StartAsync(capture, path);
        }

        /// <summary>Finishes the active recording in the background.</summary>
        public void StopRecording()
        {
            if (_capture is not { } capture)
            {
                return;
            }
            _capture = null;
            _ = FinishAsync(capture);
        }

        /// <summary>Opens the encoder and reports a failure to start it.</summary>
        /// <param name="capture">The recording to start.</param>
        /// <param name="path">The local output path.</param>
        /// <returns>The startup task.</returns>
        private async Task StartAsync(PlayerCapture capture, string path)
        {
            try
            {
                await capture.StartRecordingAsync(path, _lifetime.Token);
            }
            catch (Exception error)
            {
                if (_capture == capture)
                {
                    _capture = null;
                }
                Fail(error);
            }
        }

        /// <summary>Drains the encoder and reports a failure to write the file.</summary>
        /// <param name="capture">The recording to finish.</param>
        /// <returns>The finalization task.</returns>
        private async Task FinishAsync(PlayerCapture capture)
        {
            try
            {
                await capture.StopRecordingAsync();
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        /// <summary>Advances the open movie by one frame.</summary>
        /// <param name="delta">Time since the previous frame.</param>
        private void UpdateMovie(double delta)
        {
            if (_movie is not { } movie)
            {
                return;
            }
            if (!IsPrepared)
            {
                try
                {
                    IsPrepared = movie.PresentFirst();
                }
                catch (Exception failure)
                {
                    Close();
                    Fail(failure);
                    return;
                }
                if (IsPrepared && _playWhenReady)
                {
                    _playWhenReady = false;
                    Play();
                }
                return;
            }
            if (!IsPlaying)
            {
                return;
            }
            TimeSeconds += delta * PlaybackRate;
            movie.Display(TimeSeconds);
            if (movie.Error is { } error)
            {
                Close();
                Fail(error);
                return;
            }
            var finished = movie.EndOfStream && TimeSeconds >= movie.Duration;
            if (!finished)
            {
                return;
            }
            if (Loop)
            {
                TimeSeconds = 0;
                return;
            }
            Pause();
            TimeSeconds = movie.Duration;
            _ended = true;
        }

        /// <summary>Reports a failure to the console and keeps it for the debugger.</summary>
        /// <param name="error">The playback or recording failure.</param>
        private void Fail(Exception error)
        {
            LastError = error.Message;
            // The game log is only open after Init.
            GD.PushError($"[FFmpegTest] {error.Message}");
        }

#if TOOLS
        /// <summary>Runs an action of the FFmpegTest debugger tab.</summary>
        /// <param name="message">The action name without its capture prefix.</param>
        /// <param name="data">The arguments of the action.</param>
        /// <returns>Whether the action is known.</returns>
        private bool OnDebuggerMessage(string message, Godot.Collections.Array data)
        {
            switch (message)
            {
                case "preload":
                    Preload();
                    return true;
                case "play":
                    Play();
                    return true;
                case "pause":
                    Pause();
                    return true;
                case "stop":
                    Stop();
                    return true;
                case "close":
                    Close();
                    return true;
                case "start_recording":
                    StartRecording(data[0].AsString());
                    return true;
                case "stop_recording":
                    StopRecording();
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Sends the current state to the FFmpegTest debugger tab.</summary>
        /// <param name="delta">Time since the previous frame.</param>
        private void SendStatus(double delta)
        {
            _statusAge += delta;
            if (_statusAge < StatusInterval || !EngineDebugger.IsActive())
            {
                return;
            }
            _statusAge = 0;
            var status = new Godot.Collections.Array
            {
                IsPrepared, IsPlaying, TimeSeconds, LengthSeconds, IsRecording, _capture?.EncodedFrames ?? 0, LastError
            };
            EngineDebugger.SendMessage("ffmpeg_test:status", status);
        }
#endif
    }
}
