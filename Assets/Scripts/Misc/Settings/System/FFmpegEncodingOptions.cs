#nullable enable
#if !UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.FFmpeg;
#endif
using MajdataPlay.Settings.Runtime;
using System;
using System.Collections.Generic;
using System.Text;

namespace MajdataPlay.Settings
{
    /// <summary>Configures the built-in FFmpeg recorder; empty on OpenHarmony, which has no FFmpeg library.</summary>
    public class FFmpegEncodingOptions
    {
#if !UNITY_OPENHARMONY || UNITY_EDITOR
        /// <summary>Selects an Android hardware video input path, independently of the encoded format.</summary>
#if !UNITY_ANDROID
        [HideInSettingUI]
#endif
        [JsonIgnoreOnPlatform(SettingPlatform.All & ~SettingPlatform.Android)]
        public AndroidCaptureModeOption AndroidCaptureMode { get; set; } = SettingDefaults.FFmpegEncoding.AndroidCaptureMode;

#if UNITY_ANDROID
        [HideInSettingUI]
#endif
        [JsonIgnoreOnPlatform(SettingPlatform.Android)]
        public FFmpegCodecPreference PreferredEncoder { get; set; } = SettingDefaults.FFmpegEncoding.PreferredEncoder;
        [NoTranslation(TranslationTarget.OptionValue)]
        [DisableValues(nameof(VideoEncodingFormat.MPEG4), Platforms = SettingPlatform.Android)]
        public VideoEncodingFormat EncodingFormat { get; set; } = SettingDefaults.FFmpegEncoding.EncodingFormat;
        [Step("30")]
        [Range("30", "240")]
        public int FrameRate { get; set; } = SettingDefaults.FFmpegEncoding.FrameRate;
        [NoTranslation(TranslationTarget.OptionValue)]
        public VideoRateControlMode RateControlMode { get; set; } = SettingDefaults.FFmpegEncoding.RateControlMode;
        [FoldNumber]
        [Step("50000")]
        [Range("100000", null)]
        public long BitRate { get; set; } = SettingDefaults.FFmpegEncoding.BitRate;
        [FoldNumber]
        [Step("50000")]
        [Range("100000", null)]
        [ShowInSettingUIWhen(nameof(RateControlMode), VideoRateControlMode.VBR)]
        public long MaximumBitRate { get; set; } = SettingDefaults.FFmpegEncoding.MaximumBitRate;
        [Step("0.25")]
        [Range("0.25", "1")]
        public float ResolutionScale { get; set; } = SettingDefaults.FFmpegEncoding.ResolutionScale;

        /// <summary>Stores the recording gain for settings loaded from disk or changed in the UI.</summary>
        private float _audioGain = SettingDefaults.FFmpegEncoding.AudioGain;
        /// <summary>Scales recorded audio independently of global playback volume.</summary>
        [Step("0.05")]
        [Range("0", "1")]
        public float AudioGain
        {
            get => _audioGain;
            set => _audioGain = float.IsNaN(value) ? SettingDefaults.FFmpegEncoding.AudioGain : Math.Clamp(value, 0f, 1f);
        }

        [HideInSettingUI]
        [NoTranslation(TranslationTarget.OptionValue)]
        public MediaContainerFormat ContainerFormat { get; set; } = SettingDefaults.FFmpegEncoding.ContainerFormat;
#endif
    }
}
