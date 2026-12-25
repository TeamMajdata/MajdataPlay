#if UNITY_OPENHARMONY || UNITY_EDITOR
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Selects how a channel plays its track; mirrors MajAudioChannelConfig in maj_audio.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct OHAudioChannelConfig
    {
        /// <summary>The size of this structure in bytes.</summary>
        public uint StructSize;
        /// <summary>How the channel holds the track.</summary>
        public OHAudioChannelMode Mode;
        /// <summary>Nonzero allows speed changes; only for stream channels.</summary>
        public int EnableSpeed;
        /// <summary>Unused; aligns the next field.</summary>
        public int Reserved;
        /// <summary>The silence in seconds that precedes the track.</summary>
        public double PreRollSeconds;
    }
}
#endif
