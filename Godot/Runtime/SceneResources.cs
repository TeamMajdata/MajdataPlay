#nullable enable
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Releases the scene resources that only collected C# wrappers still hold.</summary>
    internal static class SceneResources
    {
        /// <summary>Collects unused wrappers and completes their finalizers before the resource cache is read again.</summary>
        /// <remarks>
        /// Godot 4.8 keeps a resource cached until the finalizer of its collected wrapper has run. When a scene
        /// load takes the resource in between, SwapGCHandleForType finds no target and leaves an empty handle in
        /// a binding still marked as weak. Each time the reference count then rises from one to two, the
        /// engine swaps that empty handle again and reports "Handle is not initialized".
        /// </remarks>
        internal static void ReleaseUnused()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
