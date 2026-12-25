using UnityEngine.Scripting;

namespace MajdataPlay.Settings
{
    [Preserve]
    public enum RecordModeOption
    {
        Disable,
        [DisableValues(Platforms = SettingPlatform.Mobile)]
        OBSTrigger,
        // The recorder captures the BASS mix, and BASS has no OpenHarmony library.
        [DisableValues(Platforms = SettingPlatform.OpenHarmony)]
        FFmpeg
    }
}
