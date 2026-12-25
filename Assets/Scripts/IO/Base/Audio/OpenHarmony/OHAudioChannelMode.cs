#if UNITY_OPENHARMONY || UNITY_EDITOR
#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Lists the ways a channel holds its track; mirrors MajAudioChannelMode in maj_audio.h.</summary>
    internal enum OHAudioChannelMode
    {
        /// <summary>The whole track is decoded up front, so every start is immediate. Meant for sound effects.</summary>
        Memory = 0,
        /// <summary>The track is decoded ahead on a worker thread. Meant for music.</summary>
        Stream = 1
    }
}
#endif
