using MajdataPlay.Numerics;
using MajdataPlay.Settings.OptionEnumerators;
#nullable enable
namespace MajdataPlay.Settings
{
    public class VolumeOptions
    {
        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Global { get; set; } = SettingDefaults.Volume.Global;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float BGM { get; set; } = SettingDefaults.Volume.BGM;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Track { get; set; } = SettingDefaults.Volume.Track;

        /// <summary>
        /// Gets or sets whether chart music is played at a common loudness instead of only being peak normalized.
        /// </summary>
        /// <remarks>
        /// Only the playback gain changes; <see cref="Track"/> and <see cref="ChartSetting.TrackVolumeOffset"/> still apply on top.
        /// </remarks>
        public bool LoudnessNormalization { get; set; } = SettingDefaults.Volume.LoudnessNormalization;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Answer { get; set; } = SettingDefaults.Volume.Answer;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Tap { get; set; } = SettingDefaults.Volume.Tap;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Ex { get; set; } = SettingDefaults.Volume.Ex;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Break { get; set; } = SettingDefaults.Volume.Break;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Slide { get; set; } = SettingDefaults.Volume.Slide;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Touch { get; set; } = SettingDefaults.Volume.Touch;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Hanabi { get; set; } = SettingDefaults.Volume.Hanabi;

        [Step("0.05")]
        [Range("0", "2")]
        [OptionEnumerator(typeof(AudioVolumeEnumerator))]
        public float Voice { get; set; } = SettingDefaults.Volume.Voice;

        /// <summary>Combines the scene volume with the chart offset before the backend applies its measured gain.</summary>
        /// <param name="chartSetting">The selected chart's settings, or null for a preview with no saved settings.</param>
        /// <param name="isPreview">Whether the music is a preview controlled by the BGM volume.</param>
        /// <returns>The volume from zero to two. A muted preview stays silent even with a positive offset.</returns>
        internal float GetChartVolume(ChartSetting? chartSetting, bool isPreview = false)
        {
            var volume = isPreview ? BGM : Track;
            if (isPreview && volume <= 0f)
            {
                return 0f;
            }
            var offset = chartSetting?.TrackVolumeOffset ?? SettingDefaults.Chart.TrackVolumeOffset;
            return (volume + offset).Clamp(0f, 2f);
        }
    }
}
