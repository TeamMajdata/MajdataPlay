using System;
using UnityEditor;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Editor
{
    /// <summary>Releases LitMotion's persistent allocators when Unity quits without reloading assemblies.</summary>
    internal static class LitMotionEditorCleanup
    {
        /// <summary>Registers the package's own cleanup once per Editor domain.</summary>
        [InitializeOnLoadMethod]
        private static void Register()
        {
            // LitMotion ab6e92b only hooks beforeAssemblyReload in the Editor. Remove this bridge
            // when the locked revision also hooks EditorApplication.quitting (upstream 524e714).
            var factory = Type.GetType("LitMotion.RewindableAllocatorFactory, LitMotion");
            if (factory == null || Delegate.CreateDelegate(typeof(Action), factory, nameof(IDisposable.Dispose),
                ignoreCase: false, throwOnBindFailure: false) is not Action dispose)
            {
                Debug.LogWarning($"[{nameof(LitMotionEditorCleanup)}] Check the LitMotion package revision. " +
                    "Could not bind its allocator cleanup for Editor shutdown.");
                return;
            }

            // The next Play Mode session may still use the cached motion storage.
            EditorApplication.quitting += dispose;
        }
    }
}
