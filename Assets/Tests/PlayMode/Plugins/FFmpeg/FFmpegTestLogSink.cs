using System.Collections.Generic;
using MajdataPlay.FFmpeg;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Plugins.FFmpeg
{
    /// <summary>Records the log messages of the FFmpeg plugin and writes them to Unity's logger, as the plugin's default sink does.</summary>
    /// <remarks>
    /// Tests install it through <see cref="FFmpegTestHost"/> to inspect what the plugin reported. Messages reach Unity's logger at
    /// once, at the level the plugin reports, so an expected error must be tolerated with <see cref="PlayModeWait.ExpectErrorLogs"/>.
    /// The sink is thread safe, because decode and encode workers log from their own threads.
    /// </remarks>
    public sealed class FFmpegTestLogSink : IFFmpegLogSink
    {
        /// <summary>The tag that Unity's logger puts in front of each message, as the plugin's default sink does.</summary>
        private const string Tag = "FFmpeg";

        /// <summary>Guards <see cref="_entries"/>.</summary>
        private readonly object _gate = new object();
        /// <summary>The recorded messages in the order they were written.</summary>
        private readonly List<(FFmpegLogLevel Level, string Message)> _entries = new();

        /// <summary>Gets a snapshot of the recorded messages in the order they were written.</summary>
        public IReadOnlyList<(FFmpegLogLevel Level, string Message)> Entries
        {
            get
            {
                lock (_gate)
                {
                    return _entries.ToArray();
                }
            }
        }

        /// <summary>Records a message and writes it to Unity's logger.</summary>
        /// <param name="level">The severity of the message.</param>
        /// <param name="message">The message text.</param>
        public void Log(FFmpegLogLevel level, string message)
        {
            lock (_gate)
            {
                _entries.Add((level, message));
            }

            Debug.unityLogger.Log(ToLogType(level), Tag, message);
        }

        /// <summary>Checks whether a message of a level that starts with a prefix was recorded.</summary>
        /// <param name="level">The level of the message.</param>
        /// <param name="prefix">The start of the message, such as <c>[Player]</c>.</param>
        /// <returns>True when such a message was recorded.</returns>
        public bool Contains(FFmpegLogLevel level, string prefix)
        {
            lock (_gate)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Level == level && entry.Message.StartsWith(prefix, System.StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Maps a plugin log level to Unity's log type.</summary>
        /// <param name="level">The plugin log level.</param>
        /// <returns><see cref="LogType.Warning"/> or <see cref="LogType.Error"/> for those levels, otherwise <see cref="LogType.Log"/>.</returns>
        private static LogType ToLogType(FFmpegLogLevel level)
        {
            switch (level)
            {
                case FFmpegLogLevel.Warning:
                    return LogType.Warning;
                case FFmpegLogLevel.Error:
                    return LogType.Error;
                default:
                    return LogType.Log;
            }
        }
    }
}
