#nullable enable
using System.Diagnostics;

namespace UnityEngine.Profiling
{
    /// <summary>Associates original worker lifetime markers with the .NET trace.</summary>
    internal static class Profiler
    {
        /// <summary>Active decoder or encoder worker name on this profiling thread.</summary>
        [System.ThreadStatic]
        private static string? _worker;

        /// <summary>Marks the start of a decoder worker.</summary>
        /// <param name="group">The owning engine component.</param>
        /// <param name="name">The worker label.</param>
        internal static void BeginThreadProfiling(string group, string name)
        {
            _worker = name;
            Trace.WriteLine(name, group);
        }

        /// <summary>Marks the completion of a decoder worker.</summary>
        internal static void EndThreadProfiling()
        {
            Trace.WriteLine(_worker + " stopped", "FFmpeg");
            _worker = null;
        }
    }
}
