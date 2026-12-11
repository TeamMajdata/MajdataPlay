using System;
using MajdataPlay.FFmpeg;

#nullable enable
namespace MajdataPlay.Tests.Plugins.FFmpeg
{
    /// <summary>Installs the host services that the FFmpeg plugin's tests need and restores the previous ones when disposed.</summary>
    /// <remarks>
    /// The plugin's tests never rely on services that an application installs at startup, such as a game's log sink or storage
    /// opener: a test installs a host in its set-up and disposes it in its tear-down, so it runs the same with or without such an
    /// application in the Editor. Create and dispose it on one thread; the installed services themselves are thread safe.
    /// </remarks>
    public sealed class FFmpegTestHost : IDisposable
    {
        /// <summary>The output file opener that was installed before this host.</summary>
        private readonly IFFmpegOutputFileOpener? _previousOpener;
        /// <summary>The log sink that was installed before this host, or null when this host did not replace it.</summary>
        private readonly IFFmpegLogSink? _previousSink;
        /// <summary>Whether <see cref="Dispose"/> already restored the previous services.</summary>
        private bool _disposed;

        /// <summary>Installs the services and remembers the previous ones.</summary>
        /// <param name="captureLog">Whether to install <see cref="Log"/> as the plugin's log sink.</param>
        private FFmpegTestHost(bool captureLog)
        {
            _previousOpener = FFmpegOutputFiles.Opener;
            Opener = new FFmpegTestOutputFileOpener();
            FFmpegOutputFiles.Opener = Opener;
            if (captureLog)
            {
                _previousSink = FFmpegLog.Sink;
                Log = new FFmpegTestLogSink();
                FFmpegLog.Sink = Log;
            }
        }

        /// <summary>Gets the installed output file opener.</summary>
        public FFmpegTestOutputFileOpener Opener { get; }

        /// <summary>Gets the installed log sink, or null when the host keeps the sink that was installed before it.</summary>
        public FFmpegTestLogSink? Log { get; }

        /// <summary>Installs <see cref="FFmpegTestOutputFileOpener"/> as <see cref="FFmpegOutputFiles.Opener"/>.</summary>
        /// <param name="captureLog">
        /// Whether to also install a <see cref="FFmpegTestLogSink"/> as <see cref="FFmpegLog.Sink"/>; otherwise messages keep
        /// going to the sink that is installed, by default Unity's logger.
        /// </param>
        /// <returns>The host, which restores the previous services when disposed.</returns>
        public static FFmpegTestHost Install(bool captureLog = false)
        {
            return new FFmpegTestHost(captureLog);
        }

        /// <summary>Restores the services that were installed before this host; later calls do nothing.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            FFmpegOutputFiles.Opener = _previousOpener;
            if (Log != null)
            {
                FFmpegLog.Sink = _previousSink;
            }
        }
    }
}
