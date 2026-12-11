#nullable enable

namespace MajdataPlay.FFmpeg
{
    /// <summary>Identifies the severity of a message that the FFmpeg plugin writes to <see cref="FFmpegLog.Sink"/>.</summary>
    public enum FFmpegLogLevel
    {
        /// <summary>Detailed diagnostics, such as the decoder, device and frame transport that were selected.</summary>
        Debug,
        /// <summary>Normal events that are useful in a log, such as a fallback that keeps playback or recording working.</summary>
        Info,
        /// <summary>A problem that degrades the result but lets the operation continue.</summary>
        Warning,
        /// <summary>A failure of the requested operation.</summary>
        Error
    }
}
