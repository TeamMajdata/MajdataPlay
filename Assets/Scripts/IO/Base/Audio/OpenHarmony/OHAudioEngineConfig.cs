#if UNITY_OPENHARMONY || UNITY_EDITOR
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Selects how an engine opens its output; mirrors MajAudioEngineConfig in maj_audio.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct OHAudioEngineConfig
    {
        /// <summary>The size of this structure in bytes.</summary>
        public uint StructSize;
        /// <summary>The output rate in hertz; zero selects 48000.</summary>
        public int SampleRate;
        /// <summary>The kind of output.</summary>
        public OHAudioOutput Output;
        /// <summary>Nonzero requests the low-latency path of the device.</summary>
        public int LowLatency;
        /// <summary>The frames per device callback; zero selects the size the device prefers.</summary>
        public int CallbackFrames;
        /// <summary>The latency in frames that the offline output pretends to have.</summary>
        public int OfflineLatencyFrames;
    }
}
#endif
