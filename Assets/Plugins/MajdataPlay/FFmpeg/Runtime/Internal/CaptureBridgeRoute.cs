#nullable enable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace MajdataPlay.FFmpeg.Internal
{
    /// <summary>Tracks the single capture bridge that holds a capturer's action, so that it is removed from the bridge that added it.</summary>
    /// <remarks>
    /// Use on the Unity main thread. The route only compares references and never uses Unity's overloaded null comparison; the caller
    /// decides whether a camera is still alive before it asks for a new bridge.
    /// </remarks>
    internal sealed class CaptureBridgeRoute
    {
        /// <summary>Gets the bridge that currently holds the action, or null when no bridge holds it.</summary>
        public IFFmpegCaptureBridge? Current { get; private set; }

        /// <summary>Moves the action to a bridge, removing it from the bridge that holds it first; does nothing when that bridge is the target.</summary>
        /// <param name="camera">
        /// The camera the action belongs to, possibly destroyed. A null reference or a null action skips the removal, as no
        /// bridge can hold them.
        /// </param>
        /// <param name="action">The capture action.</param>
        /// <param name="target">
        /// The bridge that must hold the action, or null to hold it nowhere. The caller passes null when the camera is
        /// destroyed or the action is null, because neither can be added.
        /// </param>
        /// <remarks>
        /// When removal throws, <see cref="Current"/> keeps the bridge that still holds the action. When adding throws,
        /// <see cref="Current"/> is null, because the action was removed from its previous bridge.
        /// </remarks>
        public void MoveTo(Camera? camera, Action<RenderTargetIdentifier, CommandBuffer>? action, IFFmpegCaptureBridge? target)
        {
            if (ReferenceEquals(Current, target))
            {
                return;
            }

            var current = Current;
            if (current != null && camera is not null && action != null)
            {
                current.RemoveCaptureAction(camera, action);
            }

            Current = null;
            if (target == null || camera is null || action == null)
            {
                return;
            }

            target.AddCaptureAction(camera, action);
            Current = target;
        }
    }
}
