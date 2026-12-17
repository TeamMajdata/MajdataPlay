using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Routes each live publication once to an enabled root of the active Unity scene.</summary>
    internal static class UiInputRouter
    {
        /// <summary>Roots may overlap briefly during scene loading or when scenes are loaded additively.</summary>
        private static readonly List<IUiInputRoot> s_roots = new(2);

        /// <summary>The currently focused scene root.</summary>
        private static IUiInputRoot? s_active;

        /// <summary>Guards against duplicate dispatch and reentrant handlers.</summary>
        private static UiFrameGate s_gate;

        /// <summary>Registers an enabled scene root, replacing only a previous owner in the same scene.</summary>
        /// <typeparam name="T">The manager component type.</typeparam>
        /// <param name="root">The newly enabled component.</param>
        internal static void Register<T>(T root) where T : MonoBehaviour, IUiInputRoot
        {
            for (var i = s_roots.Count - 1; i >= 0; i--)
            {
                var existing = s_roots[i];
                if (ReferenceEquals(existing, root))
                {
                    return;
                }
                var component = (MonoBehaviour)existing;
                if (component == null || (existing.InputScene == root.InputScene && component.gameObject.scene == root.gameObject.scene))
                {
                    Unregister(existing);
                }
            }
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
                if ((MonoBehaviour)root != null)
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
            if (previous is MonoBehaviour component && component != null)
            {
                previous.CancelInput();
            }
        }

        /// <summary>Delivers one current publication to the active menu on the main thread.</summary>
        /// <param name="frame">The completed input update.</param>
        internal static void Dispatch(in UiInputFrame frame)
        {
            if (!frame.Matches(InputManager.CurrentUiFrame) || !s_gate.TryEnter(frame))
            {
                return;
            }

            var scene = SceneManager.GetActiveScene();
            for (var i = s_roots.Count - 1; i >= 0; i--)
            {
                var root = s_roots[i];
                var component = (MonoBehaviour)root;
                if (component == null || !component.isActiveAndEnabled ||
                    root.InputScene != SceneSwitcher.CurrentScene || component.gameObject.scene != scene)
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
