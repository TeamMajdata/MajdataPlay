using Newtonsoft.Json;
#nullable enable
namespace MajdataPlay.Settings
{
    public class SystemSetting
    {
        public CommonOptions Common { get; init; } = new();

        [JsonIgnore]
        public ModOptions Mod { get; init; } = new();

        public RenderingOptions Rendering { get; init; } = new();

        [HideInSettingUI]
        public SoundOptions Audio { get; init; } = new();

        [ShowInSettingUIWhen($"{nameof(SettingRoot.System)}.{nameof(Common)}.{nameof(CommonOptions.RecordMode)}", RecordModeOption.FFmpeg)]
        public FFmpegEncodingOptions Encoding { get; init; } = new();

        public FFmpegDecodingOptions Decoding { get; init; } = new();

        public DebugOptions Debug { get; init; } = new();

        [HideInSettingUI]
        public NetworkOptions Network { get; init; } = new();

#if !UNITY_ANDROID
        [HideInSettingUI]
#endif
        public IOOptions IO { get; init; } = new();
    }
}
