#if UNITY_OPENHARMONY || UNITY_EDITOR
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Starts one clip of a sequence; mirrors MajAudioSequenceEvent in maj_audio.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct OHAudioSequenceEvent
    {
        /// <summary>The onset in frames of the engine's rate, relative to the end of the pre-roll.</summary>
        public long Frame;
        /// <summary>The index of the clip.</summary>
        public int Clip;
        /// <summary>The linear volume of this onset.</summary>
        public float Volume;
    }
}
#endif
