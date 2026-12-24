#nullable enable
#if UNITY_ANDROID && !UNITY_EDITOR
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
using MajdataPlay.IO.Storage;
using MajdataPlay.Recording.Android;
using MajdataPlay.Rendering;
using MajdataPlay.Settings;
using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace MajdataPlay.Recording
{
    /// <summary>Negotiates Android hardware input before starting a single audio and video timeline.</summary>
    public sealed partial class FFmpegRecorder
    {
        /// <summary>Owns the provisional or confirmed Surface session until graphics and output have been retired.</summary>
        private AndroidSurfaceCapture? _surface;
        /// <summary>Cancels camera probing on stop, owner destruction or disposal.</summary>
        private CancellationTokenSource? _preparing;
        /// <summary>Tracks whether the original camera capturer needs to be drained after failed startup.</summary>
        private bool _cameraStarted;
        /// <summary>Tracks the exact failure that the MediaCodec worker already logged for this take.</summary>
        private Exception? _reportedCameraFailure;

        /// <summary>Checks whether the camera worker already reported this startup exception.</summary>
        /// <param name="failure">The exception observed by the startup caller.</param>
        /// <returns>True only when the worker published the same fault to both task completions.</returns>
        internal bool HasReportedCameraFailure(Exception failure)
        {
            return ReferenceEquals(_reportedCameraFailure, failure);
        }

        /// <summary>Chooses a hardware transport without changing the requested codec, dimensions or rate.</summary>
        /// <param name="path">Private video-only temporary output path.</param>
        /// <returns>Completion when video and audio are running.</returns>
        /// <exception cref="NotSupportedException">Neither allowed hardware input can open.</exception>
        /// <exception cref="OperationCanceledException">The camera or recorder was stopped.</exception>
        private async Task StartAndroidVideoAsync(string path)
        {
            _reportedCameraFailure = null;
            var camera = _capturer.TargetCamera != null ? _capturer.TargetCamera : _capturer.GetComponent<Camera>();
            if (camera == null || !_capturer.isActiveAndEnabled || !_capturer.CanStartRecording)
            {
                throw new InvalidOperationException("The Android recorder needs an available camera.");
            }
            var options = _capturer.Options;
            AndroidCapturePolicy.RequireHardware(options);
            var mode = MajEnv.SystemSettings.Encoding.AndroidCaptureMode;
            var pipelineSupported = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan
                && GraphicsSettings.currentRenderPipeline is MajRenderPipelineAsset;
            var targetsMainDisplay = pipelineSupported && camera.targetTexture == null && camera.targetDisplay == 0;
            var cameraSupported = targetsMainDisplay && camera.cameraType == CameraType.Game
                && !camera.stereoEnabled && _capturer.ReadbackOrientation != CameraReadbackOrientation.TopFirst;
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(camera.GetCancellationTokenOnDestroy(),
                _capturer.destroyCancellationToken);
            _preparing = lifetime;
            try
            {
                var token = lifetime.Token;
                if (AndroidCapturePolicy.TrySurface(mode, options.Format, cameraSupported)
                    && await TryStartSurfaceAsync(camera, options, mode, path, token))
                {
                    return;
                }

                token.ThrowIfCancellationRequested();
                AndroidCapturePolicy.RequireHardware(options);
                var bufferComponent = AndroidCapturePolicy.RequireComponent(FFmpegMediaCodec.EncoderQuery, options, false);
                MajDebug.LogInfo(nameof(FFmpegRecorder), $"{mode}: MediaCodec hardware buffer input {bufferComponent}.");
                _cameraStarted = true;
                await StartCameraAsync(path, token);
                token.ThrowIfCancellationRequested();
            }
            finally
            {
                _preparing = null;
            }
        }

        /// <summary>Runs one provisional take with the same audio and video clocks used after confirmation.</summary>
        /// <param name="camera">Camera providing the resolved MRP texture.</param>
        /// <param name="options">Fixed hardware encoding settings.</param>
        /// <param name="mode">Whether the caller permits a hardware buffer retry.</param>
        /// <param name="path">Video file owned by this take.</param>
        /// <param name="token">Cancels setup and prevents a late retry.</param>
        /// <returns>True for a confirmed Surface, false after a safe rollback in Auto mode.</returns>
        /// <exception cref="NotSupportedException">A forced Surface failed or teardown did not complete.</exception>
        /// <exception cref="OperationCanceledException">The owner stopped recording during setup.</exception>
        /// <exception cref="System.IO.IOException">The provisional file could not be written or removed.</exception>
        private async Task<bool> TryStartSurfaceAsync(Camera camera, EncoderOptions options,
            AndroidCaptureModeOption mode, string path, CancellationToken token)
        {
            string component;
            try
            {
                component = AndroidCapturePolicy.RequireComponent(FFmpegMediaCodec.EncoderQuery, options, true);
                _surface = camera.gameObject.AddComponent<AndroidSurfaceCapture>();
                await _surface.OpenAsync(camera, options, component, path, token);
            }
            catch (Exception error) when (AndroidCapturePolicy.CanRetrySurface(mode, error))
            {
                await DiscardSurfaceAsync(path, error, token);
                return false;
            }

            // The audio ring retains the provisional samples. Its drain worker
            // starts only after confirmation, so a retry cannot append stale PCM.
            token.ThrowIfCancellationRequested();
            _surface.StartClock();
            _audioRecorder.Start();
            try
            {
                await _surface.ConfirmOutputAsync(component, options.FrameRate, token);
                return true;
            }
            catch (Exception error) when (AndroidCapturePolicy.CanRetrySurface(mode, error))
            {
                _audioRecorder.Stop();
                await DiscardSurfaceAsync(path, error, token);
                return false;
            }
        }

        /// <summary>Retires the provisional session and removes its private file before the one hardware retry.</summary>
        /// <param name="path">Video path reserved for the active recording.</param>
        /// <param name="error">Original cause of the rejected Surface.</param>
        /// <param name="token">Cancels the retry but never interrupts cleanup.</param>
        /// <returns>Completion after the GPU, packet writer and file are released.</returns>
        /// <exception cref="NotSupportedException">The graphics session could not be safely retired.</exception>
        /// <exception cref="OperationCanceledException">The owner stopped recording.</exception>
        /// <exception cref="System.IO.IOException">The provisional file could not be written or removed.</exception>
        private async Task DiscardSurfaceAsync(string path, Exception error, CancellationToken token)
        {
            if (_surface is not null)
            {
                var created = _surface.CreatedOutput;
                await StopAndroidVideoAsync(discard: true);
                if (created)
                {
                    await Task.Run(() => FileSystem.File.Open(path).Delete());
                }
            }
            token.ThrowIfCancellationRequested();
            MajDebug.LogWarning(nameof(FFmpegRecorder),
                $"Vulkan surface unavailable. {error.Message} Trying MediaCodec buffer input.");
        }

        /// <summary>Stops only the producer owning the current video and waits until it releases its stream.</summary>
        /// <param name="discard">Whether the provisional video was rejected before the take started.</param>
        /// <returns>Video drain and release completion.</returns>
        private Task StopAndroidVideoAsync(bool discard = false)
        {
            var surface = _surface;
            _surface = null;
            if (surface is not null)
            {
                return surface.StopAsync(discard);
            }
            _cameraStarted = false;
            return _capturer.StopRecordingAsync();
        }

        /// <summary>Releases the failed startup before temporary paths are removed, preserving the original exception.</summary>
        /// <param name="startupError">The failure already being propagated to the caller.</param>
        /// <returns>Completion of all pending video cleanup.</returns>
        private async Task RollBackAndroidStartAsync(Exception startupError)
        {
            if (_surface is null && !_cameraStarted)
            {
                return;
            }
            var closingCamera = _cameraStarted;
            try
            {
                await StopAndroidVideoAsync(discard: true);
            }
            catch (Exception cleanupError)
            {
                // Ready and Completion carry the same worker failure. StopRecordingAsync
                // awaits Completion even when startup failed before the first frame.
                if (closingCamera && ReferenceEquals(startupError, cleanupError))
                {
                    _reportedCameraFailure = startupError;
                }
                else if (!AndroidCapturePolicy.IsRepeatedStartupFailure(startupError, cleanupError))
                {
                    MajDebug.LogWarning(nameof(FFmpegRecorder), $"Android recording cleanup failed: {cleanupError.Message}");
                }
            }
        }
    }
}
#endif
