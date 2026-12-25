#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.FFmpeg;
using MajdataPlay.FFmpeg.Internal;
#if GODOT_ANDROID
using MajdataPlay.FFmpeg.Interop;
using MajdataPlay.Recording.Android;
#endif
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Feeds the rendered Godot viewport to the original bounded FFmpeg encoder session.</summary>
    public sealed class PlayerCapture
    {
        /// <summary>The frame capacity serialized on FFmpegCameraCapturer.</summary>
        private readonly int _bufferedFrameLimit;

        /// <summary>Root viewport containing both source displays.</summary>
        private readonly Viewport _viewport;

        /// <summary>Clock shared with the PCM consumed by the original audio worker, or null when recording only the picture.</summary>
        private readonly IAudioRecorder? _audio;

        /// <summary>The monotonic time origin used by the original BASS recording DSP.</summary>
        private long _startTimestamp;

        /// <summary>Original jitter-tolerant timestamp allocator.</summary>
        private readonly CaptureFrameTimeline _timeline = new();

        /// <summary>The current background encoder, owning all recording buffers.</summary>
        private VideoEncodeSession? _session;

        /// <summary>Asynchronous readbacks, or null on the Compatibility renderer.</summary>
        private ViewportReadback? _readback;

        /// <summary>Unique display output retained while an encoder needs frames from an obscured window.</summary>
        private RefCounted? _output;

        /// <summary>Gets the original options configured by Recorder.</summary>
        internal EncoderOptions Options { get; } = new();

        /// <summary>Gets the width of an encoded frame.</summary>
        internal int Width => Options.Width;

        /// <summary>Gets the height of an encoded frame.</summary>
        internal int Height => Options.Height;

        /// <summary>Gets the selected frame rate.</summary>
        internal int FrameRate => Options.FrameRate;

        /// <summary>Gets the encoder selected by MajFFmpeg after its platform probes.</summary>
        internal string? EncoderName => _session?.EncoderName;

        /// <summary>Gets the active hardware or software encoder category.</summary>
        internal VideoEncoderType? EncoderType => _session?.EncoderType;

        /// <summary>Gets whether there is no capture session pending finalization.</summary>
        internal bool CanStartRecording => _session == null;

        /// <summary>Gets whether capture accepts new frames.</summary>
        internal bool IsRecording => _audio?.IsRecording != false && _session is { Finished: false, Error: null };

        /// <summary>Gets the failure of the active session, or null.</summary>
        internal Exception? Error => _session?.Error;

        /// <summary>Gets the number of frames written by the active session.</summary>
        internal long EncodedFrames => _session?.EncodedFrames ?? 0;

        /// <summary>Starts the audio recorder once video capture has a common time origin.</summary>
        internal event Action<PlayerCapture>? Started;

        /// <summary>Binds the application's own viewport without opening any camera device.</summary>
        /// <param name="viewport">The active player viewport.</param>
        /// <param name="audio">Mixer capture installed by the shared recording controller, or null to record only the picture.</param>
        /// <param name="bufferedFrameLimit">The number of frames reserved for the encoder, from one to eight.</param>
        internal PlayerCapture(Viewport viewport, IAudioRecorder? audio, int bufferedFrameLimit = 6)
        {
            _bufferedFrameLimit = bufferedFrameLimit;
            _audio = audio;
            _viewport = viewport;
        }

        /// <summary>Opens a temporary video stream before subscribing to completed frames.</summary>
        /// <param name="path">Video path supplied by the original recorder.</param>
        /// <param name="token">Cancellation of the recording startup.</param>
        /// <returns>The encoder preparation and audio-start task.</returns>
        /// <exception cref="InvalidOperationException">Capture is active or no renderer is available.</exception>
        /// <exception cref="OperationCanceledException">Recording was cancelled.</exception>
        /// <exception cref="NotSupportedException">Android cannot provide the selected hardware path.</exception>
        internal async Task StartRecordingAsync(string path, CancellationToken token)
        {
            if (!CanStartRecording || DisplayServer.GetName() == "headless")
            {
                throw new InvalidOperationException("Recording requires an idle, rendered viewport.");
            }
            token.ThrowIfCancellationRequested();
#if GODOT_ANDROID
            // Godot viewport readback supplies CPU pixels. It cannot be passed
            // to the Unity render pipeline's Vulkan surface capture bridge.
            var mode = MajEnv.SystemSettings.Encoding.AndroidCaptureMode;
            AndroidCapturePolicy.TrySurface(mode, Options.Format, vulkanCamera: false);
            var component = AndroidCapturePolicy.RequireComponent(FFmpegMediaCodec.EncoderQuery, Options, surface: false);
            VulkanVideoInterop.InitializeAndroid();
            MajDebug.LogInfo("FFmpeg", $"[Capturer] Using {component} for hardware buffer input.");
#endif
            _timeline.Reset();
            var session = new VideoEncodeSession(path, Options, _bufferedFrameLimit, token);
            _session = session;
            try
            {
                await session.Ready;
                token.ThrowIfCancellationRequested();
                if (session.Error is { } failure)
                {
                    throw failure;
                }
                _readback = ViewportReadback.TryCreate(_viewport, session, Width, Height, _bufferedFrameLimit);
                MajDebug.LogInfo(nameof(PlayerCapture), $"Asynchronous GPU readback: {_readback != null}.");
                // Godot can skip all draw callbacks when the last window is occluded.
                // The encoder is a separate consumer and continues until StopRecordingAsync.
                _output = new RefCounted();
                DisplayServer.RegisterAdditionalOutput(_output);
                RenderingServer.FramePostDraw += OnFrame;
                _startTimestamp = Stopwatch.GetTimestamp();
                Started?.Invoke(this);
            }
            catch
            {
                await StopRecordingAsync();
                throw;
            }
        }

        /// <summary>Submits one RGBA frame when the original capture timeline requests it.</summary>
        private void OnFrame()
        {
            var session = _session;
            if (session == null || !session.CanAcceptFrames)
            {
                return;
            }
            var elapsed = _audio is MixerCapture mixer
                ? mixer.Position
                : Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;
            if (!_timeline.TryAssign(elapsed * FrameRate, out var index))
            {
                return;
            }
            var frame = session.TryReserve(index, false);
            if (frame == null)
            {
                return;
            }
            if (_readback != null)
            {
                _readback.Request(frame);
            }
            else
            {
                ReadImmediately(session, frame);
            }
        }

        /// <summary>Waits for the pixels on the Compatibility renderer, which has no asynchronous readback.</summary>
        /// <param name="session">Encoder owning the reservation.</param>
        /// <param name="frame">Reserved buffer to fill.</param>
        private void ReadImmediately(VideoEncodeSession session, VideoEncodeSession.CaptureFrame frame)
        {
            var filled = false;
            try
            {
                using var image = _viewport.GetTexture().GetImage();
                if (image.GetWidth() != Width || image.GetHeight() != Height)
                {
                    image.Resize(Width, Height, Image.Interpolation.Bilinear);
                }
                if (image.GetFormat() != Image.Format.Rgba8)
                {
                    image.Convert(Image.Format.Rgba8);
                }
                image.GetData().AsSpan().CopyTo(frame.Pixels);
                filled = true;
            }
            catch (Exception error)
            {
                session.Fail(error);
            }
            finally
            {
                session.CompleteReadback(frame, filled);
            }
        }

        /// <summary>Detaches from the viewport and drains all previously reserved frames.</summary>
        /// <returns>A task that completes after the video trailer is written.</returns>
        internal async Task StopRecordingAsync()
        {
            if (_session is not { } session)
            {
                return;
            }
            if (_output != null)
            {
                RenderingServer.FramePostDraw -= OnFrame;
            }
            session.Stop();
            try
            {
                await session.Completion;
                MajDebug.LogInfo(nameof(PlayerCapture), $"Encoded {session.EncodedFrames} frames, {_timeline.SourceGapFrames} source gaps.");
            }
            finally
            {
                // A failed encoder does not wait for its readbacks, but the GPU still owns their targets.
                if (_readback is { } readback)
                {
                    await readback.CloseAsync();
                }
                _readback = null;
                // Outstanding readbacks only complete while an obscured window continues to draw.
                if (_output is { } output)
                {
                    _output = null;
                    DisplayServer.UnregisterAdditionalOutput(output);
                    output.Dispose();
                }
                _session = null;
            }
        }
    }
}
