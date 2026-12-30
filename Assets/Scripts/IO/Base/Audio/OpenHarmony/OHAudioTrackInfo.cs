#if UNITY_OPENHARMONY || UNITY_EDITOR
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Describes an opened track; mirrors MajAudioTrackInfo in maj_audio.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct OHAudioTrackInfo
    {
        /// <summary>The number of bytes in <see cref="Codec"/> and <see cref="Container"/>, including the terminator.</summary>
        public const int NameBytes = 32;

        /// <summary>The size of this structure in bytes.</summary>
        public uint StructSize;
        /// <summary>The sample rate the track decodes to, in hertz.</summary>
        public int SampleRate;
        /// <summary>The channel count the track decodes to.</summary>
        public int Channels;
        /// <summary>Unused; aligns the next field.</summary>
        public int Reserved;
        /// <summary>The exact length in frames of <see cref="SampleRate"/>, without encoder delay and padding.</summary>
        public long FrameCount;
        /// <summary>The exact length in seconds.</summary>
        public double DurationSeconds;
        /// <summary>The terminated UTF-8 name of the codec.</summary>
        public fixed byte Codec[NameBytes];
        /// <summary>The terminated UTF-8 name of the container.</summary>
        public fixed byte Container[NameBytes];
    }
}
#endif
