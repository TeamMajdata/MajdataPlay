#nullable enable
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace MajdataPlay.FFmpeg.Internal
{
    /// <summary>Marks a Unity profiler sample that lasts until the scope is disposed.</summary>
    /// <remarks>
    /// Begins the sample on <see cref="Create"/> and ends it on <see cref="Dispose"/>; both calls compile away unless
    /// <c>ENABLE_PROFILER</c> is defined. Use it with a <see langword="using"/> declaration on the thread that created it.
    /// </remarks>
    [IgnoredByDeepProfiler]
    internal readonly ref struct FFmpegProfilerScope
    {
        /// <summary>Initializes a scope for a sample that has already begun.</summary>
        /// <param name="name">The name of the sample.</param>
        private FFmpegProfilerScope(string name)
        {
            Name = name;
        }

        /// <summary>Gets the name of the profiler sample.</summary>
        public string Name { get; }

        /// <summary>Ends the profiler sample that <see cref="Create"/> began.</summary>
        [HideInCallstack]
        [Conditional("ENABLE_PROFILER")]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose()
        {
            Profiler.EndSample();
        }

        /// <summary>Begins a profiler sample and returns the scope that ends it.</summary>
        /// <param name="name">The name of the sample shown in the Unity profiler.</param>
        /// <returns>The scope to dispose when the sampled work ends.</returns>
        [HideInCallstack]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FFmpegProfilerScope Create(string name)
        {
            Profiler.BeginSample(name);
            return new FFmpegProfilerScope(name);
        }
    }
}
