#nullable enable
#if UNITY_ANDROID && !UNITY_EDITOR
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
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
        /// <summary>Owns a surface session only for recordings that passed the Vulkan startup probe.</summary>
        private AndroidSurfaceCapture? _surface;
        /// <summary>Cancels camera probing on stop, owner destruction or disposal.</summary>
        private CancellationTokenSource? _preparing;
        /// <summary>Tracks whether the original camera capturer needs to be drained after failed startup.</summary>
        private bool _cameraStarted;

        /// <summary>Chooses a hardware transport without changing the requested codec, dimensions or rate.</summary>
        /// <param name="path">Private video-only temporary output path.</param>
        /// <returns>Completion when video and audio are running.</returns>
        /// <exception cref="NotSupportedException">Neither allowed hardware input can open.</exception>
        /// <exception cref="OperationCanceledException">The camera or recorder was stopped.</exception>
        private async Task StartAndroidVideoAsync(string path)
        {
            var camera = _capturer.TargetCamera != null ? _capturer.TargetCamera : _capturer.GetComponent<Camera>();
            if (camera == null || !_capturer.isActiveAndEnabled || !_capturer.CanStartRecording)
            {
                throw new InvalidOperationException("The Android recorder needs an available camera.");
            }
            var options = _capturer.Options;
            AndroidCapturePolicy.RequireHardware(options);
            var mode = MajEnv.SystemSettings.Encoding.AndroidCaptureMode;
            var cameraSupported = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan
                && GraphicsSettings.currentRenderPipeline is MajRenderPipelineAsset
                && camera.targetTexture == null && camera.targetDisplay == 0 && camera.cameraType == CameraType.Game
                && !camera.stereoEnabled && _capturer.ReadbackOrientation != CameraReadbackOrientation.TopFirst;
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(camera.GetCancellationTokenOnDestroy(),
                _capturer.destroyCancellationToken);
            _preparing = lifetime;
            try
            {
                var token = lifetime.Token;
                if (AndroidCapturePolicy.TrySurface(mode, options.Format, cameraSupported))
                {
                    try
                    {
                        var component = AndroidCapturePolicy.RequireComponent(FFmpegMediaCodec.EncoderQuery, options, true);
                        _surface = camera.gameObject.AddComponent<AndroidSurfaceCapture>();
                        await _surface.OpenAsync(camera, options, component, path, token);
                    }
                    catch (Exception error) when (mode == AndroidCaptureModeOption.Auto && IsSurfaceUnavailable(error))
                    {
                        if (_surface is not null)
                        {
                            var created = _surface.CreatedOutput;
                            await StopAndroidVideoAsync();
                            if (created)
                            {
                                DeleteTemporaryFile(path);
                            }
                        }
                        token.ThrowIfCancellationRequested();
                        MajDebug.LogWarning(nameof(FFmpegRecorder), $"Vulkan surface unavailable ({error.Message}). Trying MediaCodec buffer input.");
                    }
                    if (_surface is not null)
                    {
                        token.ThrowIfCancellationRequested();
                        _surface.StartClock();
                        _audioRecorder.Start();
                        return;
                    }
                }

                token.ThrowIfCancellationRequested();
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

        /// <summary>Restricts retries to unsupported surface initialization, never file, cancellation or runtime failures.</summary>
        /// <param name="error">Failure before the common recording clock started.</param>
        /// <returns>True if the original hardware capture path may be tried.</returns>
        private static bool IsSurfaceUnavailable(Exception error)
        {
            return error is NotSupportedException || error is DllNotFoundException || error is EntryPointNotFoundException
                || error is BadImageFormatException || error is AndroidJavaException;
        }

        /// <summary>Stops only the producer owning the current video and waits until it releases its stream.</summary>
        /// <returns>Video drain and release completion.</returns>
        private Task StopAndroidVideoAsync()
        {
            var surface = _surface;
            _surface = null;
            if (surface is not null)
            {
                return surface.StopAsync();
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
            try
            {
                await StopAndroidVideoAsync();
            }
            catch (Exception cleanupError)
            {
                // Ready and Completion carry the same worker failure. StopRecordingAsync
                // awaits Completion even when startup failed before the first frame.
                if (!ReferenceEquals(startupError, cleanupError)
                    && !(startupError is OperationCanceledException && cleanupError is OperationCanceledException))
                {
                    MajDebug.LogWarning(nameof(FFmpegRecorder), $"Android recording cleanup failed: {cleanupError.Message}");
                }
            }
        }
    }
}
#endif
