#if UNITY_OPENHARMONY || UNITY_EDITOR
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>References the samples of one sound of a sequence; mirrors MajAudioClip in maj_audio.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct OHAudioClip
    {
        /// <summary>The interleaved samples at the engine's rate, which the library copies.</summary>
        public float* Samples;
        /// <summary>The number of frames.</summary>
        public int Frames;
        /// <summary>The channel count, one or two.</summary>
        public int Channels;
    }
}
#endif
