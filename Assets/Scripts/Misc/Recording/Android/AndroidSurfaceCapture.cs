#nullable enable
#if UNITY_ANDROID && !UNITY_EDITOR
using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
using MajdataPlay.Rendering;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace MajdataPlay.Recording.Android
{
    /// <summary>Submits resolved MRP colors to a MediaCodec input surface without CPU readback.</summary>
    /// <remarks>All Unity calls are made on the main thread. Only encoder startup and drain use workers.</remarks>
    [DefaultExecutionOrder(-32000)]
    internal sealed class AndroidSurfaceCapture : MonoBehaviour
    {
        /// <summary>Limits startup waits for a camera that cannot supply a resolved target.</summary>
        private const double ProbeTimeoutSeconds = 3;
        /// <summary>Bounds how long a missing render event can delay the end of a song.</summary>
        private const double ReleaseTimeoutSeconds = 5;
        /// <summary>Measures elapsed time from the audio start.</summary>
        private readonly Stopwatch _clock = new Stopwatch();
        /// <summary>Camera supplying resolved colors to the encoder.</summary>
        private Camera _camera = null!;
        /// <summary>The output file owned until all native callbacks have finished.</summary>
        private SurfaceEncoder? _encoder;
        /// <summary>Selects frames and assigns timestamps on the audio clock.</summary>
        private SurfaceClock _timeline = null!;
        /// <summary>Identifies a borrowed MRP texture without retaining its contents.</summary>
        private RenderTexture? _source;
        /// <summary>Cached handle, reacquired when MRP replaces the resolved color.</summary>
        private IntPtr _texture;
        /// <summary>Unity render event callback in the preloaded Android library.</summary>
        private IntPtr _callback;
        /// <summary>First of two reserved rendering event identifiers.</summary>
        private int _event;
        /// <summary>Required input width in pixels.</summary>
        private int _width;
        /// <summary>Required input height in pixels.</summary>
        private int _height;
        /// <summary>Native generation published to capture callbacks after opening completes.</summary>
        private int _session;
        /// <summary>Whether the resolved image has been queued for a metadata-only inspection.</summary>
        private bool _probeSent;
        /// <summary>Whether this component still owns its camera registration.</summary>
        private bool _registered;
        /// <summary>Reason for a rejected source or interrupted capture.</summary>
        private string? _failure;
        /// <summary>Discards repeat renders of one display frame.</summary>
        private int _lastFrame = -1;
        /// <summary>Identifies the early timing sample for this render.</summary>
        private int _startFrame = -1;
        /// <summary>Elapsed seconds before the frame's variable gameplay workload.</summary>
        private double _frameTime;
        /// <summary>Number of camera renders accepted by the timeline, including busy inputs.</summary>
        private int _selected;
        /// <summary>Number of renders that arrived before their target period.</summary>
        private int _skipped;
        /// <summary>Shared completion for concurrent stop and disposal requests.</summary>
        private Task? _stop;

        /// <summary>Gets whether the surface and its packet worker can accept new input.</summary>
        internal bool Healthy => this != null && _registered && _failure == null && _session > 0
            && SurfaceEncoder.MajSurfaceState(_session) == 1;

        /// <summary>Gets whether this attempt created a new temporary output, including a failed hardware open.</summary>
        internal bool CreatedOutput => _encoder != null;

        /// <summary>Tests camera and swapchain compatibility before starting either recording clock.</summary>
        /// <param name="camera">The main display camera.</param>
        /// <param name="options">Encoder options for the current song.</param>
        /// <param name="component">Hardware component selected by the Android capability query.</param>
        /// <param name="path">New temporary Matroska file.</param>
        /// <param name="token">Cancellation requested by the owning recorder or camera.</param>
        /// <returns>Completion of source inspection and hardware startup.</returns>
        /// <exception cref="NotSupportedException">The device, source texture or encoder is incompatible.</exception>
        /// <exception cref="OperationCanceledException">The recorder or its camera was stopped while preparing.</exception>
        internal async Task OpenAsync(Camera camera, EncoderOptions options, string component, string path, CancellationToken token)
        {
            _camera = camera;
            _width = options.Width;
            _height = options.Height;
            _timeline = new SurfaceClock(options.FrameRate);
            _callback = SurfaceEncoder.MajSurfaceCallback(out _event);
            if (_callback == IntPtr.Zero)
            {
                throw new NotSupportedException("The Vulkan rendering callback is unavailable.");
            }
            // Verify the diagnostic ABI before creating a file or acquiring a native session.
            SurfaceEncoder.FlushDiagnostics();
            MajCameraCaptureBridge.AddTextureCaptureAction(camera, Capture);
            _registered = true;
            // Wait for MRP to resolve at least one frame. Unsupported render scale or a
            // missing camera therefore costs neither a swapchain nor a temporary file.
            var wait = Stopwatch.StartNew();
            while (_texture == IntPtr.Zero)
            {
                CheckProbe(wait, token);
                await Task.Yield();
            }
            CheckProbe(wait, token);
            var encoder = new SurfaceEncoder(path);
            _encoder = encoder;
            try
            {
                await Task.Run(() => encoder.Open(component, options), token);
                _session = encoder.Session;
            }
            finally
            {
                SurfaceEncoder.FlushDiagnostics();
            }
            wait.Restart();
            while (SurfaceEncoder.MajSurfaceState(_session) == 0)
            {
                CheckProbe(wait, token);
                await Task.Yield();
            }
            CheckProbe(wait, token);
            var state = SurfaceEncoder.MajSurfaceState(_session);
            if (state != 1)
            {
                throw new NotSupportedException($"Vulkan source probe failed (native state {state}).");
            }
            SurfaceEncoder.FlushDiagnostics();
        }

        /// <summary>Waits for real camera images to reach the muxer without opening a second encoder.</summary>
        /// <param name="component">Verified hardware component used by the provisional recording.</param>
        /// <param name="frameRate">Requested sampling rate in frames per second.</param>
        /// <param name="token">Cancels the wait on stop, camera destruction or disposal.</param>
        /// <returns>Completion when real output has survived the startup window.</returns>
        /// <exception cref="OperationCanceledException">Capture was canceled or disabled.</exception>
        /// <exception cref="NotSupportedException">The source, GPU or encoder failed the probe.</exception>
        /// <exception cref="System.IO.IOException">The intermediate file could not be written.</exception>
        internal async Task ConfirmOutputAsync(string component, int frameRate, CancellationToken token)
        {
            while (true)
            {
                CheckCamera(token);
                var packets = SurfaceEncoder.MajSurfaceWritten(_session);
                var seconds = _clock.Elapsed.TotalSeconds;
                if (AndroidCapturePolicy.ConfirmSurfaceOutput(frameRate, seconds, packets))
                {
                    if (!Healthy)
                    {
                        throw new NotSupportedException("Vulkan source stopped during output verification.");
                    }
                    SurfaceEncoder.FlushDiagnostics();
                    MajDebug.LogInfo(nameof(AndroidSurfaceCapture), $"Ready {component} {_width}x{_height}@{frameRate},"
                        + $" smoothed timestamps, verified {packets} packets in {seconds * 1000:F1} ms");
                    return;
                }
                await Task.Yield();
            }
        }

        /// <summary>Starts sampling on the main thread immediately before the audio recorder starts.</summary>
        internal void StartClock()
        {
            _startFrame = -1;
            _clock.Restart();
        }

        /// <summary>Checks whether another render can complete the startup probe.</summary>
        /// <param name="wait">Time spent waiting for this probe.</param>
        /// <param name="token">Owner cancellation token.</param>
        /// <exception cref="OperationCanceledException">The owner canceled or the camera disappeared.</exception>
        /// <exception cref="NotSupportedException">The source is unsupported or failed to produce a frame.</exception>
        private void CheckProbe(Stopwatch wait, CancellationToken token)
        {
            CheckCamera(token);
            if (wait.Elapsed.TotalSeconds > ProbeTimeoutSeconds)
            {
                throw new NotSupportedException("No compatible resolved color from MRP.");
            }
        }

        /// <summary>Validates the camera lifetime and any failure reported by a render callback.</summary>
        /// <param name="token">The active startup lifetime.</param>
        /// <exception cref="OperationCanceledException">The owner canceled the recording.</exception>
        /// <exception cref="NotSupportedException">The capture texture changed or is invalid.</exception>
        private void CheckCamera(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (this == null || _camera == null || !_registered)
            {
                throw new OperationCanceledException("The recording camera was disabled.");
            }
            if (_failure != null)
            {
                throw new NotSupportedException(_failure);
            }
        }

        private void Update()
        {
            _frameTime = _clock.Elapsed.TotalSeconds;
            _startFrame = Time.frameCount;
        }

        private void OnDisable()
        {
            if (_registered)
            {
                _failure = "The recording camera was disabled.";
                Unregister();
            }
        }

        /// <summary>Checks whether the camera texture can be submitted without conversion or a resolve.</summary>
        /// <param name="source">The existing camera texture supplied by MRP.</param>
        /// <returns>True for a created, single-sample RGBA8 texture of the configured size.</returns>
        private bool MatchesSurface(RenderTexture source)
        {
            var matchesSize = source.IsCreated() && source.width == _width && source.height == _height;
            return matchesSize && source.graphicsFormat == GraphicsFormat.R8G8B8A8_UNorm && source.antiAliasing == 1;
        }

        /// <summary>Inspects or submits one camera texture from MRP's ordered command stream.</summary>
        /// <param name="source">Resolved color, owned by MRP.</param>
        /// <param name="commands">Commands executed before the final display copy.</param>
        private void Capture(RenderTexture source, CommandBuffer commands)
        {
            var frame = Time.frameCount;
            if (!_registered || frame == _lastFrame || _failure != null)
            {
                return;
            }
            _lastFrame = frame;
            if (source == null || !MatchesSurface(source))
            {
                _failure = $"Surface requires resolved RGBA8 color at {_width}x{_height}.";
                return;
            }
            if (!ReferenceEquals(_source, source))
            {
                _source = source;
                _texture = source.GetNativeTexturePtr();
                if (_texture == IntPtr.Zero)
                {
                    _failure = "The resolved scene color has no native texture.";
                    return;
                }
            }
            if (_session == 0)
            {
                return;
            }
            var timestamp = -1L;
            if (!_clock.IsRunning)
            {
                if (_probeSent)
                {
                    return;
                }
                _probeSent = true;
            }
            else
            {
                var elapsed = frame == _startFrame ? _frameTime : _clock.Elapsed.TotalSeconds;
                if (!_timeline.TrySample(elapsed, out timestamp))
                {
                    _skipped++;
                    return;
                }
                _selected++;
            }
            var request = SurfaceEncoder.MajSurfacePrepare(_session, _texture, timestamp);
            if (request != IntPtr.Zero)
            {
                commands.IssuePluginEventAndData(_callback, _event, request);
            }
        }

        /// <summary>Stops all new render requests before release is scheduled.</summary>
        private void Unregister()
        {
            _clock.Stop();
            if (_registered)
            {
                _registered = false;
                MajCameraCaptureBridge.RemoveTextureCaptureAction(_camera, Capture);
            }
            _source = null;
            _texture = IntPtr.Zero;
        }

        /// <summary>Stops capture once, including after failed preparation.</summary>
        /// <param name="discard">True for a rejected provisional take that will never be published.</param>
        /// <returns>Completion of queue release and encoder drain.</returns>
        internal Task StopAsync(bool discard)
        {
            return _stop ??= StopCoreAsync(discard);
        }

        /// <summary>Flushes a session on Unity's graphics queue, retrying once if a render event gets lost.</summary>
        /// <param name="handle">Generation associated with the submitted commands.</param>
        /// <returns>Completion when the device released the images or native cleanup must take over.</returns>
        private async Task ReleaseGraphicsAsync(int handle)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var state = SurfaceEncoder.MajSurfaceState(handle);
                if (state == 2 || state == AndroidCapturePolicy.SurfaceNoSession)
                {
                    return;
                }
                using (var commands = new CommandBuffer())
                {
                    commands.IssuePluginEventAndData(_callback, _event + 1, new IntPtr(handle));
                    Graphics.ExecuteCommandBuffer(commands);
                }
                var wait = Stopwatch.StartNew();
                do
                {
                    await Task.Yield();
                    state = SurfaceEncoder.MajSurfaceState(handle);
                    if (state == 2 || state == AndroidCapturePolicy.SurfaceNoSession)
                    {
                        return;
                    }
                } while (wait.Elapsed.TotalSeconds < ReleaseTimeoutSeconds / 2);
            }
            MajDebug.LogError(nameof(AndroidSurfaceCapture), "Timed out waiting for the Vulkan recording queue to release.");
        }

        /// <summary>Releases queued graphics work, then drains the packet worker before closing the stream.</summary>
        /// <param name="discard">Whether the startup caller already owns the probe failure.</param>
        /// <returns>Completion of the shutdown including file closure.</returns>
        /// <exception cref="InvalidOperationException">Capture was interrupted or the native stream failed.</exception>
        private async Task StopCoreAsync(bool discard)
        {
            Unregister();
            try
            {
                var encoder = _encoder;
                if (encoder == null)
                {
                    return;
                }
                var unused = _selected == 0;
                int count;
                try
                {
                    if (!unused)
                    {
                        await ReleaseGraphicsAsync(encoder.Session);
                    }
                }
                finally
                {
                    // Even if Unity refuses the event, stop all output callbacks before releasing the stream.
                    count = await Task.Run(() => encoder.Close(unused, discard));
                }
                if (discard)
                {
                    return;
                }
                if (!unused)
                {
                    MajDebug.LogInfo(nameof(AndroidSurfaceCapture), $"Recorded {count} frames, selected={_selected},"
                        + $" gaps={_timeline.SourceGaps}, skippedEarly={_skipped}, busy={_selected - count}, readbacks=0");
                }
                if (!unused && _failure != null)
                {
                    throw new InvalidOperationException(_failure);
                }
            }
            finally
            {
                if (_encoder != null)
                {
                    SurfaceEncoder.FlushDiagnostics();
                }
                if (this != null)
                {
                    Destroy(this);
                }
            }
        }
    }
}
#endif
