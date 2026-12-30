using UnityEngine.Scripting;

namespace MajdataPlay.Settings
{
    [Preserve]
    public enum SoundBackendOption
    {
        Unity,
        // BASS has no OpenHarmony library.
        [DisableValues(Platforms = SettingPlatform.OpenHarmony)]
        Wasapi,
        [DisableValues(Platforms = SettingPlatform.OpenHarmony)]
        Asio,
        [DisableValues(Platforms = SettingPlatform.OpenHarmony)]
        BassSimple,
        // The MajAudio engine, which plays through the OHAudio API of OpenHarmony.
        [DisableValues(Platforms = SettingPlatform.All & ~SettingPlatform.OpenHarmony)]
        OHAudio
    }
}
