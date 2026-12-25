#if UNITY_OPENHARMONY && !UNITY_EDITOR
#nullable enable
namespace MajdataPlay.FFmpeg
{
    /// <summary>Stands in for the state enum of the FFmpeg plugin, which excludes OpenHarmony.</summary>
    public enum VideoPlaybackState
    {
        /// <summary>No media is open, the only state of the stand-in player.</summary>
        Idle,

        /// <summary>Playback has reached the end of the video.</summary>
        Ended
    }
}
#endif
