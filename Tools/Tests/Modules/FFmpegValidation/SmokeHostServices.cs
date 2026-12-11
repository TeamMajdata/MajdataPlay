#nullable enable
using System;
using System.IO;
using UnityEngine;

namespace MajdataPlay.FFmpeg.Validation
{
    /// <summary>
    /// Installs the host services of the isolated smoke project: <see cref="SmokeLogSink"/> as the plugin's log sink and
    /// <see cref="SmokeOutputFileOpener"/> as its output file opener.
    /// </summary>
    /// <remarks>
    /// The isolated project contains only the plugin, so it installs its own services the way a host application does, before
    /// any scene or FFmpeg component runs and again after every Editor domain reload.
    /// </remarks>
    public static class SmokeHostServices
    {
        /// <summary>Installs the smoke project's log sink and output file opener.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        public static void Install()
        {
            FFmpegLog.Sink = SmokeLogSink.Instance;
            FFmpegOutputFiles.Opener = SmokeOutputFileOpener.Instance;
        }
    }

    /// <summary>
    /// Writes the plugin's log messages to Unity's logger, as the plugin's default sink does, and to the diagnostics file of the
    /// running smoke once <see cref="Open"/> names one, so that the smokes can check what the plugin reported.
    /// </summary>
    /// <remarks>The sink is thread safe, because decode and encode workers log from their own threads.</remarks>
    public sealed class SmokeLogSink : IFFmpegLogSink
    {
        /// <summary>The tag written in front of each message, as Unity's logger and the plugin's default sink use it.</summary>
        private const string Tag = "FFmpeg";

        /// <summary>Guards <see cref="_writer"/>.</summary>
        private readonly object _gate = new object();
        /// <summary>The diagnostics file writer, or null before <see cref="Open"/>.</summary>
        private StreamWriter? _writer;

        /// <summary>Gets the sink that <see cref="SmokeHostServices.Install"/> installs.</summary>
        public static SmokeLogSink Instance { get; } = new SmokeLogSink();

        /// <summary>Starts writing every later message to a new diagnostics file, replacing an earlier file of the same name.</summary>
        /// <param name="path">The full path of the diagnostics file.</param>
        /// <exception cref="IOException">The file cannot be created.</exception>
        /// <exception cref="UnauthorizedAccessException">Creating the file is not permitted.</exception>
        public void Open(string path)
        {
            // Every line reaches the file at once, so a smoke that quits or crashes keeps what the plugin reported.
            var writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            lock (_gate)
            {
                _writer?.Dispose();
                _writer = writer;
            }
        }

        /// <summary>Writes any buffered messages to the diagnostics file, if one is open.</summary>
        public void Flush()
        {
            lock (_gate)
            {
                _writer?.Flush();
            }
        }

        /// <summary>Writes a message to Unity's logger and to the diagnostics file.</summary>
        /// <param name="level">The severity of the message.</param>
        /// <param name="message">The message text.</param>
        public void Log(FFmpegLogLevel level, string message)
        {
            lock (_gate)
            {
                _writer?.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] [" + Tag + "] " + message);
            }

            Debug.unityLogger.Log(ToLogType(level), Tag, message);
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

    /// <summary>Creates the output files of the plugin's path-based recording APIs directly with <see cref="FileStream"/>.</summary>
    /// <remarks>It never overwrites an existing file and is thread safe.</remarks>
    public sealed class SmokeOutputFileOpener : IFFmpegOutputFileOpener
    {
        /// <summary>Gets the opener that <see cref="SmokeHostServices.Install"/> installs.</summary>
        public static SmokeOutputFileOpener Instance { get; } = new SmokeOutputFileOpener();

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
