using System.Collections.Generic;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using Scene = Godot.Node;
#else
using UnityEngine;
using UnityEngine.SceneManagement;
#endif

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Routes each live publication once to an enabled root of the active Unity scene.</summary>
    internal static class UiInputRouter
    {
        /// <summary>Roots may overlap briefly during scene loading or when scenes are loaded additively.</summary>
        private static readonly List<IUiInputRoot> s_roots = new(2);

#if GODOT
        /// <summary>Maps each shared controller to the lifetime of its converted scene.</summary>
        private static readonly Dictionary<IUiInputRoot, Node> s_owners = new();
#endif
        /// <summary>The currently focused scene root.</summary>
        private static IUiInputRoot? s_active;

        /// <summary>Guards against duplicate dispatch and reentrant handlers.</summary>
        private static UiFrameGate s_gate;

        /// <summary>Registers an enabled scene root, replacing only a previous owner in the same scene.</summary>
#if GODOT
        /// <param name="root">The shared controller receiving published input.</param>
        /// <param name="owner">The converted root node that owns this controller.</param>
        internal static void Register(IUiInputRoot root, Node owner)
#else
        /// <typeparam name="T">The manager component type.</typeparam>
        /// <param name="root">The newly enabled component.</param>
        internal static void Register<T>(T root) where T : MonoBehaviour, IUiInputRoot
#endif
        {
            for (var i = s_roots.Count - 1; i >= 0; i--)
            {
                var existing = s_roots[i];
                if (ReferenceEquals(existing, root))
                {
                    return;
                }
#if GODOT
                var component = s_owners[existing];
                if (!GodotObject.IsInstanceValid(component) || component == owner)
#else
                var component = (MonoBehaviour)existing;
                if (component == null || (existing.InputScene == root.InputScene && component.gameObject.scene == root.gameObject.scene))
#endif
                {
                    Unregister(existing);
                }
            }
#if GODOT
            s_owners.Add(root, owner);
#endif
            s_roots.Add(root);
        }

        /// <summary>Removes this exact instance. Late teardown cannot unregister a replacement.</summary>
        /// <param name="root">The component losing ownership.</param>
        internal static void Unregister(IUiInputRoot root)
        {
            for (var i = s_roots.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(s_roots[i], root))
                {
                    continue;
                }
                s_roots.RemoveAt(i);
                if (ReferenceEquals(s_active, root))
                {
                    s_active = null;
                }
#if GODOT
                if (s_owners.Remove(root, out var owner) && GodotObject.IsInstanceValid(owner))
#else
                if ((MonoBehaviour)root != null)
#endif
                {
                    root.CancelInput();
                }
                return;
            }
        }

        /// <summary>Cancels the active root when the Unity scene changes without disabling its components.</summary>
        internal static void CancelActive()
        {
            var previous = s_active;
            s_active = null;
#if GODOT
            if (previous != null && GodotObject.IsInstanceValid(s_owners[previous]))
#else
            if (previous is MonoBehaviour component && component != null)
#endif
            {
                previous.CancelInput();
            }
        }

        /// <summary>Checks synchronous callbacks that can occur before the frame is dispatched.</summary>
        /// <param name="root">The requesting manager.</param>
        /// <returns>True only for a registered enabled owner of the active scene.</returns>
        internal static bool IsCurrentRoot(IUiInputRoot root)
        {
            return IsEligible(root, GetActiveScene()) && s_roots.Contains(root);
        }

        /// <summary>Finds the engine scene that can currently receive input.</summary>
        /// <returns>The current scene, or no scene during a Godot scene replacement.</returns>
#if GODOT
        private static Scene? GetActiveScene()
        {
            return PlayerSession.Instance.GetTree().CurrentScene;
        }
#else
        private static Scene GetActiveScene()
        {
            return SceneManager.GetActiveScene();
        }
#endif

        /// <summary>Checks the logical scene as well as the Unity scene that owns the component.</summary>
        /// <param name="root">The registered manager.</param>
        /// <param name="activeScene">The active Unity scene.</param>
        /// <returns>True if this component may receive input.</returns>
#if GODOT
        private static bool IsEligible(IUiInputRoot root, Scene? activeScene)
        {
            if (activeScene == null || !s_owners.TryGetValue(root, out var owner) || owner != activeScene)
            {
                return false;
            }
            return owner.IsInsideTree() && owner.CanProcess() && root.InputScene == PlayerSession.CurrentScene;
        }
#else
        private static bool IsEligible(IUiInputRoot root, Scene activeScene)
        {
            return root is MonoBehaviour component && component != null && component.isActiveAndEnabled &&
                root.InputScene == SceneSwitcher.CurrentScene && component.gameObject.scene == activeScene;
        }
#endif

        /// <summary>Delivers one current publication to the active scene on the main thread.</summary>
        /// <param name="frame">The completed input update.</param>
        internal static void Dispatch(in UiInputFrame frame)
        {
            if (!frame.Matches(InputManager.CurrentUiFrame) || !s_gate.TryEnter(frame))
            {
                return;
            }

            var scene = GetActiveScene();
            for (var i = s_roots.Count - 1; i >= 0; i--)
            {
                var root = s_roots[i];
                if (!IsEligible(root, scene))
                {
                    continue;
                }
                if (!ReferenceEquals(s_active, root))
                {
                    CancelActive();
                    s_active = root;
                }
                var context = new UiInputContext(frame);
                root.HandleInput(ref context);
                return;
            }
            CancelActive();
        }
    }
}
