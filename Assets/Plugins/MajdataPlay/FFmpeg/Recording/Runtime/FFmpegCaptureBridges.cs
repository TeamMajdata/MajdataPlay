#nullable enable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MajdataPlay.FFmpeg
{
    /// <summary>Holds the capture bridges that hosts register for their own scriptable render pipelines.</summary>
    /// <remarks>
    /// <see cref="FFmpegCameraCapturer"/> records a scriptable pipeline's display output through the first registered bridge
    /// whose <see cref="IFFmpegCaptureBridge.Supports"/> accepts the active pipeline asset, and through Core RP's
    /// <see cref="CameraCaptureBridge"/> when no registered bridge does, as URP and HDRP require. The Built-in pipeline uses no
    /// bridge. A host registers its bridges before it records, for example from a
    /// <see cref="RuntimeInitializeOnLoadMethodAttribute"/> method with <see cref="RuntimeInitializeLoadType.SubsystemRegistration"/>.
    /// Registration changes take effect when a capturer next selects its route, before each render of its camera; an action
    /// that is already added is always removed from the bridge that added it.
    /// </remarks>
    public static class FFmpegCaptureBridges
    {
        /// <summary>Guards replacement of <see cref="s_bridges"/>.</summary>
        private static readonly object s_gate = new object();
        /// <summary>Stores the registered bridges in registration order; replaced, never modified, so readers need no lock.</summary>
        private static IFFmpegCaptureBridge[] s_bridges = Array.Empty<IFFmpegCaptureBridge>();

        /// <summary>Gets the bridge that serves pipelines no registered bridge supports, Core RP's <see cref="CameraCaptureBridge"/>.</summary>
        internal static IFFmpegCaptureBridge Core { get; } = new CoreCaptureBridge();

        /// <summary>Registers a bridge after the bridges that are already registered; registering it again has no effect.</summary>
        /// <param name="bridge">The bridge to register.</param>
        /// <exception cref="ArgumentNullException">The bridge is null.</exception>
        public static void Register(IFFmpegCaptureBridge bridge)
        {
            if (bridge == null)
            {
                throw new ArgumentNullException(nameof(bridge));
            }

            lock (s_gate)
            {
                var previous = s_bridges;
                if (Array.IndexOf(previous, bridge) >= 0)
                {
                    return;
                }

                var next = new IFFmpegCaptureBridge[previous.Length + 1];
                Array.Copy(previous, next, previous.Length);
                next[previous.Length] = bridge;
                s_bridges = next;
            }
        }

        /// <summary>Unregisters a bridge; a bridge that is not registered is ignored.</summary>
        /// <param name="bridge">The bridge to unregister.</param>
        /// <remarks>Capturers move an action that the bridge still holds to another bridge when they next select their route.</remarks>
        /// <exception cref="ArgumentNullException">The bridge is null.</exception>
        public static void Unregister(IFFmpegCaptureBridge bridge)
        {
            if (bridge == null)
            {
                throw new ArgumentNullException(nameof(bridge));
            }

            lock (s_gate)
            {
                var previous = s_bridges;
                var index = Array.IndexOf(previous, bridge);
                if (index < 0)
                {
                    return;
                }

                var next = new IFFmpegCaptureBridge[previous.Length - 1];
                Array.Copy(previous, 0, next, 0, index);
                Array.Copy(previous, index + 1, next, index, next.Length - index);
                s_bridges = next;
            }
        }

        /// <summary>Selects the bridge that supplies display color for a pipeline, without allocating.</summary>
        /// <param name="pipeline">The active render pipeline asset, or null for the Built-in pipeline.</param>
        /// <returns>
        /// The first registered bridge that supports the pipeline, otherwise <see cref="Core"/>; null for the Built-in pipeline.
        /// </returns>
        internal static IFFmpegCaptureBridge? Resolve(RenderPipelineAsset? pipeline)
        {
            if (pipeline is null)
            {
                return null;
            }

            var bridges = s_bridges;
            for (var i = 0; i < bridges.Length; i++)
            {
                if (bridges[i].Supports(pipeline))
                {
                    return bridges[i];
                }
            }

            return Core;
        }

        /// <summary>Supplies display color through Core RP's <see cref="CameraCaptureBridge"/>, which URP and HDRP execute.</summary>
        private sealed class CoreCaptureBridge : IFFmpegCaptureBridge
        {
            /// <summary>Accepts every scriptable pipeline; registered bridges are asked first.</summary>
            /// <param name="pipeline">The active render pipeline asset.</param>
            /// <returns>Always true.</returns>
            public bool Supports(RenderPipelineAsset pipeline)
            {
                return true;
            }

            /// <summary>Adds the action to Core RP's capture actions of the camera.</summary>
            /// <param name="camera">The live camera whose final display color is captured.</param>
            /// <param name="action">The callback that records capture commands.</param>
            public void AddCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action)
            {
                CameraCaptureBridge.AddCaptureAction(camera, action);
            }

            /// <summary>Removes the action from Core RP's capture actions of the camera.</summary>
            /// <param name="camera">The camera the action was added for; Core RP's own null guard handles a destroyed camera.</param>
            /// <param name="action">The callback to remove.</param>
            public void RemoveCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action)
            {
                CameraCaptureBridge.RemoveCaptureAction(camera, action);
            }
        }
    }
}
