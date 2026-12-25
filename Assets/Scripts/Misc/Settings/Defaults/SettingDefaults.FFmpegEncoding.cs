#if !UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.FFmpeg;
#nullable enable
namespace MajdataPlay.Settings
{
    public static partial class SettingDefaults
    {
        public static class FFmpegEncoding
        {
            /// <summary>Tries Vulkan surface input before hardware buffer input on Android.</summary>
            public const AndroidCaptureModeOption AndroidCaptureMode = AndroidCaptureModeOption.Auto;

            public const FFmpegCodecPreference PreferredEncoder = FFmpegCodecPreference.Hardware;

            public const VideoEncodingFormat EncodingFormat = VideoEncodingFormat.H264;

            public const int FrameRate = 60;

            public const VideoRateControlMode RateControlMode = VideoRateControlMode.VBR;

            public const long BitRate = 4000000;

            public const long MaximumBitRate = 8000000;

            public const float ResolutionScale = 1f;

            /// <summary>Preserves the mix level unless the recording needs extra peak headroom.</summary>
            public const float AudioGain = 1f;

            public const MediaContainerFormat ContainerFormat = MediaContainerFormat.MP4;
        }
    }
}
#endif
