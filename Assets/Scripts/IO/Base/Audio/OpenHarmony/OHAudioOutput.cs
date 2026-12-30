#if UNITY_OPENHARMONY || UNITY_EDITOR
#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Lists the outputs an engine can render to; mirrors MajAudioOutput in maj_audio.h.</summary>
    internal enum OHAudioOutput
    {
        /// <summary>The audio device of the platform.</summary>
        Device = 0,
        /// <summary>No device: <see cref="OHAudioNative.EngineRender"/> produces the output. Used by the validation project.</summary>
        Offline = 1
    }
}
#endif
