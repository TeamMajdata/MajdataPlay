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
        BassSimple
    }
}
