#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using MajdataPlay.FFmpeg;

namespace MajdataPlay.FFmpeg.Validation
{
    /// <summary>
    /// Records the FFmpeg plugin's log messages in memory for the .NET validation entry point, where Unity's logger is not
    /// initialized and the plugin's default sink must not be used.
    /// </summary>
    /// <remarks>The sink is thread safe, because decode and encode workers log from their own threads.</remarks>
    internal sealed class ValidationLogSink : IFFmpegLogSink
    {
        /// <summary>Guards <see cref="_entries"/>.</summary>
        private readonly object _gate = new object();
        /// <summary>The recorded messages in the order they were written.</summary>
        private readonly List<(FFmpegLogLevel Level, string Message)> _entries = new List<(FFmpegLogLevel Level, string Message)>();

        /// <summary>Gets a snapshot of the recorded messages in the order they were written.</summary>
        public (FFmpegLogLevel Level, string Message)[] Entries
        {
            get
            {
                lock (_gate)
                {
                    return _entries.ToArray();
                }
            }
        }

        /// <summary>Records one message.</summary>
        /// <param name="level">The severity of the message.</param>
        /// <param name="message">The message text.</param>
        public void Log(FFmpegLogLevel level, string message)
        {
            lock (_gate)
            {
                _entries.Add((level, message));
            }
        }
    }

    /// <summary>Creates the output files of the plugin's path-based recording APIs directly with <see cref="FileStream"/>.</summary>
    /// <remarks>
    /// The plugin installs no opener of its own; this validation installs this one, as a host application installs its own
    /// opener at startup. It never overwrites an existing file and is thread safe.
    /// </remarks>
    internal sealed class ValidationOutputFileOpener : IFFmpegOutputFileOpener
    {
        /// <summary>Creates a new file and opens it for writing.</summary>
        /// <param name="path">The full local path of the file to create.</param>
        /// <returns>A writable, seekable stream positioned at the start of the empty file.</returns>
        /// <exception cref="IOException">The file already exists or cannot be created.</exception>
        /// <exception cref="UnauthorizedAccessException">Creating the file is not permitted.</exception>
        public Stream OpenWrite(string path)
        {
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        }
    }
}
