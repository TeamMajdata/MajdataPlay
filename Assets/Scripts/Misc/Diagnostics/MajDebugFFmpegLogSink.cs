#if !UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.FFmpeg;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Diagnostics
{
    /// <summary>
    /// Forwards the log messages of the FFmpeg plugin to <see cref="MajDebug"/>.
    /// </summary>
    /// <remarks>
    /// The FFmpeg plugin does not know about <see cref="MajDebug"/>; it writes through <see cref="FFmpegLog.Sink"/>, whose
    /// default sink writes to Unity's logger. <see cref="Install"/> replaces it with this sink before any scene or
    /// FFmpeg component runs, and again after every Editor domain reload, so that the plugin's messages reach the game
    /// log with the <see cref="Tag"/> tag at the level the plugin reports. The sink is thread safe, because
    /// <see cref="MajDebug"/> queues its entries.
    /// </remarks>
    internal sealed class MajDebugFFmpegLogSink : IFFmpegLogSink
    {
        /// <summary>
        /// The tag of the forwarded log entries.
        /// </summary>
        internal const string Tag = "FFmpeg";

        /// <summary>
        /// Gets the sink that <see cref="Install"/> sets.
        /// </summary>
        internal static MajDebugFFmpegLogSink Instance { get; } = new();

        /// <summary>
        /// Makes <see cref="Instance"/> the log sink of the FFmpeg plugin.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        internal static void Install()
        {
            FFmpegLog.Sink = Instance;
        }

        /// <summary>
        /// Writes an FFmpeg plugin message to the game log at the matching level.
        /// </summary>
        /// <param name="level">The severity of the message.</param>
        /// <param name="message">The message, which starts with the reporting component such as <c>[Decoder]</c>.</param>
        public void Log(FFmpegLogLevel level, string message)
        {
            switch (ToLogLevel(level))
            {
                case LogLevel.Debug:
                    MajDebug.LogDebug(Tag, message);
                    break;
                case LogLevel.Info:
                    MajDebug.LogInfo(Tag, message);
                    break;
                case LogLevel.Warning:
                    MajDebug.LogWarning(Tag, message);
                    break;
                default:
                    MajDebug.LogError(Tag, message);
                    break;
            }
        }

        /// <summary>
        /// Maps an FFmpeg plugin level to the <see cref="MajDebug"/> level it is written at.
        /// </summary>
        /// <param name="level">The FFmpeg plugin level.</param>
        /// <returns>The <see cref="LogLevel"/> of the same name; <see cref="LogLevel.Error"/> for unknown values, so that
        /// no message is lost.</returns>
        internal static LogLevel ToLogLevel(FFmpegLogLevel level)
        {
            switch (level)
            {
                case FFmpegLogLevel.Debug:
                    return LogLevel.Debug;
                case FFmpegLogLevel.Info:
                    return LogLevel.Info;
                case FFmpegLogLevel.Warning:
                    return LogLevel.Warning;
                default:
                    return LogLevel.Error;
            }
        }
    }
}
#endif
