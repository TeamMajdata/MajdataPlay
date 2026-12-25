#nullable enable

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Playback states of FFmpegVideoPlayer used by the background manager.</summary>
    internal enum VideoState
    {
        /// <summary>No media is open.</summary>
        Idle,

        /// <summary>The worker has not delivered the first frame.</summary>
        Preparing,

        /// <summary>The first frame is presented and the clock is stopped at zero.</summary>
        Prepared,

        /// <summary>The media clock is advancing.</summary>
        Playing,

        /// <summary>The media clock is stopped at the current frame.</summary>
        Paused,

        /// <summary>The last frame has been shown for its full duration.</summary>
        Ended
    }
}
