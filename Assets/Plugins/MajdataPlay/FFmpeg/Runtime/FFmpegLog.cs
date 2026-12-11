#nullable enable
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using UnityEngine;

namespace MajdataPlay.FFmpeg
{
    /// <summary>Routes the log messages of the FFmpeg plugin to the sink that the host installs.</summary>
    /// <remarks>
    /// Without an installed sink, messages go to Unity's logger with the tag <c>FFmpeg</c>, so the plugin logs
    /// without any setup. A host that has its own logging installs an <see cref="IFFmpegLogSink"/> before it uses the
    /// plugin, for example from a <see cref="RuntimeInitializeOnLoadMethodAttribute"/> method with
    /// <see cref="RuntimeInitializeLoadType.SubsystemRegistration"/>.
    /// </remarks>
    public static class FFmpegLog
    {
        /// <summary>Stores the sink installed by the host, or null while the default sink is used.</summary>
        private static IFFmpegLogSink? s_sink;

        /// <summary>Gets or sets the sink that receives the plugin's log messages.</summary>
        /// <value>
        /// The installed sink, or the default sink that writes to Unity's logger. Setting null restores the default sink.
        /// The value may be read and written from any thread; a message that is being written while the sink changes
        /// goes to either the old or the new sink.
        /// </value>
        [AllowNull]
        public static IFFmpegLogSink Sink
        {
            get
            {
                return Volatile.Read(ref s_sink) ?? UnityLogSink.Instance;
            }
            set
            {
                Volatile.Write(ref s_sink, value);
            }
        }

        /// <summary>Writes a <see cref="FFmpegLogLevel.Debug"/> message to <see cref="Sink"/>.</summary>
        /// <param name="message">The message, starting with the reporting component such as <c>[Decoder]</c>.</param>
        [HideInCallstack]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void LogDebug(string message)
        {
            Sink.Log(FFmpegLogLevel.Debug, message);
        }

        /// <summary>Writes a <see cref="FFmpegLogLevel.Info"/> message to <see cref="Sink"/>.</summary>
        /// <param name="message">The message, starting with the reporting component such as <c>[Decoder]</c>.</param>
        [HideInCallstack]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void LogInfo(string message)
        {
            Sink.Log(FFmpegLogLevel.Info, message);
        }

        /// <summary>Writes a <see cref="FFmpegLogLevel.Warning"/> message to <see cref="Sink"/>.</summary>
        /// <param name="message">The message, starting with the reporting component such as <c>[Decoder]</c>.</param>
        [HideInCallstack]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void LogWarning(string message)
        {
            Sink.Log(FFmpegLogLevel.Warning, message);
        }

        /// <summary>Writes a <see cref="FFmpegLogLevel.Error"/> message to <see cref="Sink"/>.</summary>
        /// <param name="message">The message, starting with the reporting component such as <c>[Decoder]</c>.</param>
        [HideInCallstack]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void LogError(string message)
        {
            Sink.Log(FFmpegLogLevel.Error, message);
        }

        /// <summary>Writes messages to Unity's logger with the tag <c>FFmpeg</c>; used while no host sink is installed.</summary>
        private sealed class UnityLogSink : IFFmpegLogSink
        {
            /// <summary>The tag that Unity's logger puts in front of each message.</summary>
            private const string Tag = "FFmpeg";

            /// <summary>Gets the shared default sink.</summary>
            internal static UnityLogSink Instance { get; } = new UnityLogSink();

            /// <summary>Writes a message to Unity's logger, which accepts calls from any thread.</summary>
            /// <param name="level">The severity, written as <see cref="LogType.Log"/> for debug and info messages.</param>
            /// <param name="message">The message text.</param>
            [HideInCallstack]
            public void Log(FFmpegLogLevel level, string message)
            {
                Debug.unityLogger.Log(ToLogType(level), Tag, message);
            }

            /// <summary>Maps a plugin log level to Unity's log type.</summary>
            /// <param name="level">The plugin log level.</param>
            /// <returns>
            /// <see cref="LogType.Warning"/> or <see cref="LogType.Error"/> for those levels, otherwise <see cref="LogType.Log"/>.
            /// </returns>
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
}
