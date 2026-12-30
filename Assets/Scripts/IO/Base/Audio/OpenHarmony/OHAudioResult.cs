#if UNITY_OPENHARMONY || UNITY_EDITOR
#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Lists the results of the MajAudio functions; mirrors MajAudioResult in maj_audio.h.</summary>
    internal enum OHAudioResult
    {
        /// <summary>The call succeeded.</summary>
        Ok = 0,
        /// <summary>An argument is invalid.</summary>
        Argument = -1,
        /// <summary>Memory could not be allocated.</summary>
        Memory = -2,
        /// <summary>The audio device could not be opened or started.</summary>
        Device = -3,
        /// <summary>The FFmpeg libraries are missing or have an unexpected version.</summary>
        CodecLibrary = -4,
        /// <summary>The data is no audio file, or its codec is not supported.</summary>
        Format = -5,
        /// <summary>Reading or decoding failed after the format had been identified.</summary>
        Decode = -6,
        /// <summary>The operation does not apply to this object, for example seeking in a download.</summary>
        NotSupported = -7,
        /// <summary>The value is not known yet, or the object is closed.</summary>
        Unavailable = -8,
        /// <summary>A fixed-size resource, such as the command queue, is full.</summary>
        Busy = -9
    }
}
#endif
