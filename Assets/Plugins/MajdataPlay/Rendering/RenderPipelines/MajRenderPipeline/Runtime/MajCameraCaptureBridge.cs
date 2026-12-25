#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MajdataPlay.Rendering
{
    /// <summary>Registers optional consumers of a camera's resolved color without depending on a recording SDK.</summary>
    /// <remarks>
    /// Register and remove actions on the Unity main thread. Actions append commands after scene color
    /// has been resolved and before final presentation; Screen Space Overlay canvases are excluded.
    /// An action must not retain the source beyond the supplied command stream.
    /// </remarks>
    public static class MajCameraCaptureBridge
    {
        /// <summary>Stores registration-time snapshots so rendering does not allocate an enumerator or copy.</summary>
        private static readonly Dictionary<Camera, Action<RenderTargetIdentifier, CommandBuffer>[]> s_actions =
            new Dictionary<Camera, Action<RenderTargetIdentifier, CommandBuffer>[]>();

        /// <summary>Stores typed capture callbacks for native consumers that need the resolved texture handle.</summary>
        private static readonly Dictionary<Camera, Action<RenderTexture, CommandBuffer>[]> s_textures = new();

        /// <summary>Adds a unique capture action for a camera on the Unity main thread.</summary>
        /// <param name="camera">The live camera whose resolved color is required.</param>
        /// <param name="action">The callback that records capture commands into the renderer's command buffer.</param>
        /// <exception cref="ArgumentNullException">The camera is null or destroyed, or the action is null.</exception>
        public static void AddCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action)
        {
            Add(s_actions, camera, action);
        }

        /// <summary>Registers a callback that borrows resolved scene color until the command stream finishes.</summary>
        /// <param name="camera">The live camera being captured.</param>
        /// <param name="action">A callback recording work against the current texture without owning it.</param>
        /// <exception cref="ArgumentNullException">The camera is missing or the action is null.</exception>
        public static void AddTextureCaptureAction(Camera camera, Action<RenderTexture, CommandBuffer> action)
        {
            Add(s_textures, camera, action);
        }

        /// <summary>Appends an action to a fresh immutable snapshot at registration time.</summary>
        /// <typeparam name="T">The representation of the resolved image.</typeparam>
        /// <param name="registry">Callbacks keyed by camera.</param>
        /// <param name="camera">The live camera being captured.</param>
        /// <param name="action">The unique callback to append.</param>
        /// <exception cref="ArgumentNullException">The camera is missing or the action is null.</exception>
        private static void Add<T>(Dictionary<Camera, Action<T, CommandBuffer>[]> registry, Camera camera,
            Action<T, CommandBuffer> action)
        {
            if (camera == null)
            {
                throw new ArgumentNullException(nameof(camera));
            }
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            var previous = Get(registry, camera);
            if (Array.IndexOf(previous, action) >= 0)
            {
                return;
            }

            var next = new Action<T, CommandBuffer>[previous.Length + 1];
            Array.Copy(previous, next, previous.Length);
            next[previous.Length] = action;
            registry[camera] = next;
        }

        /// <summary>Removes an action on the Unity main thread, including after the camera has been destroyed.</summary>
        /// <param name="camera">The original camera reference; an actual null reference is ignored.</param>
        /// <param name="action">The callback to remove; an unregistered or null callback is ignored.</param>
        public static void RemoveCaptureAction(Camera camera, Action<RenderTargetIdentifier, CommandBuffer> action)
        {
            Remove(s_actions, camera, action);
        }

        /// <summary>Unregisters a resolved-texture callback, including after the camera has been destroyed.</summary>
        /// <param name="camera">The camera used at registration.</param>
        /// <param name="action">The callback to remove.</param>
        public static void RemoveTextureCaptureAction(Camera camera, Action<RenderTexture, CommandBuffer> action)
        {
            Remove(s_textures, camera, action);
        }

        /// <summary>Replaces a snapshot without the given action or releases the last registration.</summary>
        /// <typeparam name="T">The representation of the resolved image.</typeparam>
        /// <param name="registry">Callbacks keyed by camera.</param>
        /// <param name="camera">The original camera reference.</param>
        /// <param name="action">The callback to remove.</param>
        private static void Remove<T>(Dictionary<Camera, Action<T, CommandBuffer>[]> registry, Camera camera,
            Action<T, CommandBuffer> action)
        {
            // Unity's overloaded null comparison hides destroyed objects that still own dictionary entries.
            if (ReferenceEquals(camera, null) || action == null || !registry.TryGetValue(camera, out var previous))
            {
                return;
            }

            var index = Array.IndexOf(previous, action);
            if (index < 0)
            {
                return;
            }
            if (previous.Length == 1)
            {
                registry.Remove(camera);
                return;
            }

            var next = new Action<T, CommandBuffer>[previous.Length - 1];
            Array.Copy(previous, 0, next, 0, index);
            Array.Copy(previous, index + 1, next, index, next.Length - index);
            registry[camera] = next;
        }

        /// <summary>Gets the cached action snapshot for one camera without allocating during rendering.</summary>
        /// <param name="camera">The camera about to render.</param>
        /// <returns>A read-only-by-contract snapshot, or the shared empty array when no live camera has actions.</returns>
        /// <remarks>The renderer must not modify the returned array. Registration changes affect subsequent lookups only.</remarks>
        internal static Action<RenderTargetIdentifier, CommandBuffer>[] GetCaptureActions(Camera camera)
        {
            return Get(s_actions, camera);
        }

        /// <summary>Gets the current resolved-texture subscribers for one camera.</summary>
        /// <param name="camera">Camera about to render.</param>
        /// <returns>The snapshot to use throughout this render.</returns>
        internal static Action<RenderTexture, CommandBuffer>[] GetTextureCaptureActions(Camera camera)
        {
            return Get(s_textures, camera);
        }

        /// <summary>Looks up the existing snapshot without allocating on the render path.</summary>
        /// <typeparam name="T">The representation of the resolved image.</typeparam>
        /// <param name="registry">The registry of subscribers.</param>
        /// <param name="camera">Camera about to render.</param>
        /// <returns>The current snapshot or the matching shared empty array.</returns>
        private static Action<T, CommandBuffer>[] Get<T>(Dictionary<Camera, Action<T, CommandBuffer>[]> registry,
            Camera camera)
        {
            if (camera != null && registry.TryGetValue(camera, out var actions))
            {
                return actions;
            }
            return Array.Empty<Action<T, CommandBuffer>>();
        }

        /// <summary>Clears retained camera references when entering a new runtime session, including without domain reload.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void Reset()
        {
            s_actions.Clear();
            s_textures.Clear();
        }
    }
}
