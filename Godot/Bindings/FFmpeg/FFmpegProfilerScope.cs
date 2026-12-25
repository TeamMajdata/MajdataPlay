#nullable enable
using System.Diagnostics;

namespace MajdataPlay.FFmpeg.Internal
{
    /// <summary>Connects MajFFmpeg sampling scopes to the .NET diagnostic listener.</summary>
    internal readonly ref struct FFmpegProfilerScope
    {
        /// <summary>Diagnostic activity source for this assembly.</summary>
        private static readonly ActivitySource Source = new("MajdataPlay.FFmpeg");

        /// <summary>The current listener's scope, when tracing is enabled.</summary>
        private readonly Activity? _scope;

        /// <summary>Begins a sampled operation.</summary>
        /// <param name="name">The name supplied by MajFFmpeg.</param>
        private FFmpegProfilerScope(string name)
        {
            _scope = Source.StartActivity(name);
        }

        /// <summary>Creates the diagnostic scope.</summary>
        /// <param name="name">The operation name.</param>
        /// <returns>The active scope.</returns>
        internal static FFmpegProfilerScope Create(string name)
        {
            return new FFmpegProfilerScope(name);
        }

        /// <summary>Ends the sampled operation.</summary>
        public void Dispose()
        {
            _scope?.Dispose();
        }
    }
}
