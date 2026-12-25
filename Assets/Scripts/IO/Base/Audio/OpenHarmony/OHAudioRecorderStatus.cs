#if UNITY_OPENHARMONY || UNITY_EDITOR
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Describes the current recording; mirrors MajAudioRecorderStatus in maj_audio.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct OHAudioRecorderStatus
    {
        /// <summary>The size of this structure in bytes.</summary>
        public uint StructSize;
        /// <summary>Nonzero while the output is captured.</summary>
        public int Recording;
        /// <summary>The frames lost since the last start because the buffer was full.</summary>
        public long DroppedFrames;
        /// <summary>The frames of silence that replaced audio the device never asked for.</summary>
        public long SilentFrames;
        /// <summary>The seconds from the last start until the first captured frame is heard; zero before the first capture.</summary>
        public double PlaybackDelaySeconds;
    }
}
#endif
