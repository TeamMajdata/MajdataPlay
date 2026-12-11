#nullable enable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MajdataPlay.FFmpeg
{
    /// <summary>
    /// Supplies a camera's final display color to <see cref="FFmpegCameraCapturer"/> for a render pipeline that does not execute
    /// Core RP's <see cref="CameraCaptureBridge"/> actions, once a host registers it with <see cref="FFmpegCaptureBridges"/>.
    /// </summary>
    /// <remarks>
    /// The capturer calls every member on the Unity main thread, including from render pipeline callbacks, so the members must
    /// return quickly. An action stays added until the capturer removes it from the same bridge, even if the bridge is
    /// unregistered in the meantime. The pipeline executes each added action with the camera's final color target and a command
    /// buffer that runs after the camera has rendered.
    /// </remarks>
    public interface IFFmpegCaptureBridge
    {
        /// <summary>Gets whether this bridge supplies the display color of cameras rendered by a pipeline.</summary>
        /// <param name="pipeline">The active render pipeline asset; never null, because the Built-in pipeline needs no bridge.</param>
        /// <returns>True when this bridge, rather than Core RP's <see cref="CameraCaptureBridge"/>, serves the pipeline.</returns>
        bool Supports(RenderPipelineAsset pipeline);

        /// <summary>Adds a capture action for a camera; adding an action that is already added has no effect.</summary>
        /// <param name="camera">The live camera whose final display color is captured.</param>
        /// <param name="action">The callback that records capture commands for the camera's color target.</param>
        /// <exception cref="ArgumentNullException">The camera is null or destroyed, or the action is null.</exception>
        void AddCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action);

        /// <summary>Removes a capture action that <see cref="AddCaptureAction"/> added.</summary>
        /// <param name="camera">
        /// The camera reference the action was added for. The camera may have been destroyed since, so an implementation must
        /// not use Unity's null comparison to skip the removal.
        /// </param>
        /// <param name="action">The callback to remove; an action that is not added is ignored.</param>
        void RemoveCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action);
    }
}
