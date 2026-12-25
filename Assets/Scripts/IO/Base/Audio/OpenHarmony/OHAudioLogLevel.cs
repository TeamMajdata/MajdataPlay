#if UNITY_OPENHARMONY || UNITY_EDITOR
#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Lists the severities of the messages that MajAudio queues; mirrors MajAudioLogLevel in maj_audio.h.</summary>
    internal enum OHAudioLogLevel
    {
        /// <summary>Details that only help to diagnose the library.</summary>
        Debug = 0,
        /// <summary>Normal events, such as the format of an opened device.</summary>
        Info = 1,
        /// <summary>A problem that playback goes on with.</summary>
        Warning = 2,
        /// <summary>A failed operation.</summary>
        Error = 3
    }
}
#endif
