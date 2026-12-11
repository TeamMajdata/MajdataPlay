#nullable enable

namespace MajdataPlay.FFmpeg
{
    /// <summary>Receives the log messages of the FFmpeg plugin once a host installs it as <see cref="FFmpegLog.Sink"/>.</summary>
    /// <remarks>
    /// The plugin logs from the Unity main thread and from its decoder, encoder and muxer worker threads, so an
    /// implementation must be thread safe, must return quickly and must not throw.
    /// </remarks>
    public interface IFFmpegLogSink
    {
        /// <summary>Writes one log message.</summary>
        /// <param name="level">The severity of the message.</param>
        /// <param name="message">The message text, which starts with the reporting component such as <c>[Decoder]</c>.</param>
        void Log(FFmpegLogLevel level, string message);
    }
}
