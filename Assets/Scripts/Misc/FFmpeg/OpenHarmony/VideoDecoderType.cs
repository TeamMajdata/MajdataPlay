#if UNITY_OPENHARMONY && !UNITY_EDITOR
#nullable enable
namespace MajdataPlay.FFmpeg
{
    /// <summary>Stands in for the decoder enum of the FFmpeg plugin, which excludes OpenHarmony.</summary>
    public enum VideoDecoderType
    {
        /// <summary>A software decoder.</summary>
        Software,

        /// <summary>A platform hardware decoder.</summary>
        Hardware
    }
}
#endif
