#if UNITY_OPENHARMONY || UNITY_EDITOR
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Describes a running engine; mirrors MajAudioEngineStatus in maj_audio.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct OHAudioEngineStatus
    {
        /// <summary>The size of this structure in bytes.</summary>
        public uint StructSize;
        /// <summary>Nonzero while the device is pulling audio.</summary>
        public int Running;
        /// <summary>Nonzero while the device plays through its low-latency path.</summary>
        public int LowLatency;
        /// <summary>The output rate in hertz.</summary>
        public int SampleRate;
        /// <summary>The frames per device callback.</summary>
        public int CallbackFrames;
        /// <summary>The number of channels mixed in the last callback.</summary>
        public int ActiveChannels;
        /// <summary>The device underruns since the engine was created.</summary>
        public int Underruns;
        /// <summary>How often the device stream was created again after an error or a route change.</summary>
        public int ReopenCount;
        /// <summary>How often a playing stream channel had no decoded audio in time.</summary>
        public int Starvations;
        /// <summary>Unused; aligns the next field.</summary>
        public int Reserved;
        /// <summary>The frames rendered since the engine was created.</summary>
        public long MixedFrames;
        /// <summary>The callbacks that rendered <see cref="MixedFrames"/>.</summary>
        public long Callbacks;
        /// <summary>The seconds from mixing a frame until it is heard, or a negative value while unknown.</summary>
        public double LatencySeconds;
        /// <summary>The average time a callback took, relative to the duration of its audio.</summary>
        public double AverageLoad;
        /// <summary>The longest time a callback took, relative to the duration of its audio.</summary>
        public double PeakLoad;
    }
}
#endif
