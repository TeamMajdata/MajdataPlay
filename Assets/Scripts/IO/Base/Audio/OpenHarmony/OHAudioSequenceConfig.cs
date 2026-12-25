#if UNITY_OPENHARMONY || UNITY_EDITOR
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Describes a channel that plays clips at exact frames; mirrors MajAudioSequenceConfig in maj_audio.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct OHAudioSequenceConfig
    {
        /// <summary>The size of this structure in bytes.</summary>
        public uint StructSize;
        /// <summary>The number of <see cref="Clips"/>.</summary>
        public int ClipCount;
        /// <summary>The sounds to play.</summary>
        public OHAudioClip* Clips;
        /// <summary>The onsets in any order.</summary>
        public OHAudioSequenceEvent* Events;
        /// <summary>The number of <see cref="Events"/>.</summary>
        public int EventCount;
        /// <summary>Unused; aligns the next field.</summary>
        public int Reserved;
        /// <summary>The length of the timeline in frames, without the pre-roll.</summary>
        public long FrameCount;
        /// <summary>The silence in seconds that precedes the timeline.</summary>
        public double PreRollSeconds;
    }
}
#endif
