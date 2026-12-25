#if !UNITY_OPENHARMONY || UNITY_EDITOR
#nullable enable
using MajdataPlay.FFmpeg;
using MajdataPlay.Rendering;
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MajdataPlay.Recording
{
    /// <summary>Lets <see cref="FFmpegCameraCapturer"/> record the display output of cameras rendered by MRP.</summary>
    /// <remarks>
    /// MRP does not execute Core RP's capture actions and neither MRP nor the FFmpeg plugin references the other, so the game
    /// connects them: this bridge forwards the capturer's actions to <see cref="MajCameraCaptureBridge"/> while a
    /// <see cref="MajRenderPipelineAsset"/> is active. <see cref="Install"/> registers it with <see cref="FFmpegCaptureBridges"/>
    /// before any scene or FFmpeg component runs, and again after every Editor domain reload; registering it twice has no effect.
    /// </remarks>
    internal sealed class MajRenderPipelineFFmpegCaptureBridge : IFFmpegTextureCaptureBridge
    {
        /// <summary>Gets the bridge that <see cref="Install"/> registers.</summary>
        internal static MajRenderPipelineFFmpegCaptureBridge Instance { get; } = new();

        /// <summary>Registers <see cref="Instance"/> as a capture bridge of the FFmpeg plugin.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        internal static void Install()
        {
            FFmpegCaptureBridges.Register(Instance);
        }

        /// <summary>Gets whether MRP renders with a pipeline asset.</summary>
        /// <param name="pipeline">The active render pipeline asset.</param>
        /// <returns>True for a <see cref="MajRenderPipelineAsset"/>.</returns>
        public bool Supports(RenderPipelineAsset pipeline)
        {
            return pipeline is MajRenderPipelineAsset;
        }

        /// <summary>Adds the action to MRP's capture actions of the camera.</summary>
        /// <param name="camera">The live camera whose resolved display color is captured.</param>
        /// <param name="action">The callback that records capture commands.</param>
        /// <exception cref="ArgumentNullException">The camera is null or destroyed, or the action is null.</exception>
        public void AddCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action)
        {
            MajCameraCaptureBridge.AddCaptureAction(camera, action);
        }

        /// <summary>Exposes MRP's resolved color directly to native camera capture.</summary>
        /// <param name="camera">The main display camera.</param>
        /// <param name="action">Receives the resolved texture before the final copy.</param>
        /// <exception cref="ArgumentNullException">The camera or action is null.</exception>
        public void AddTextureCaptureAction(Camera camera, Action<RenderTexture, CommandBuffer> action)
        {
            MajCameraCaptureBridge.AddTextureCaptureAction(camera, action);
        }

        /// <summary>Detaches the previously registered native capture action.</summary>
        /// <param name="camera">The original camera reference, including a destroyed camera.</param>
        /// <param name="action">The exact callback to remove.</param>
        public void RemoveTextureCaptureAction(Camera camera, Action<RenderTexture, CommandBuffer> action)
        {
            MajCameraCaptureBridge.RemoveTextureCaptureAction(camera, action);
        }

        /// <summary>Removes the action from MRP's capture actions of the camera, also after the camera was destroyed.</summary>
        /// <param name="camera">The camera reference the action was added for.</param>
        /// <param name="action">The callback to remove.</param>
        public void RemoveCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action)
        {
            MajCameraCaptureBridge.RemoveCaptureAction(camera, action);
        }
    }
}
#endif
