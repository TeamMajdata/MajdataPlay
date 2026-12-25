using MajdataPlay.Diagnostics;
using MajdataPlay.Settings.OptionEnumerators;
#nullable enable
namespace MajdataPlay.Settings
{
    public class DebugOptions
    {
        [Range("0", null)]
        [OptionEnumerator(typeof(GameOffsetEnumerator))]
        public float DisplayOffset { get; set; } = SettingDefaults.Debug.DisplayOffset;

        /// <summary>Gets or sets a value indicating whether the answer sounds use the frame-driven path instead of the sample-aligned track.</summary>
        public bool LegacyAnswerSound { get; set; } = SettingDefaults.Debug.LegacyAnswerSound;

        [HideInSettingUI]
        [JsonIgnoreOnPlatform(SettingPlatform.Mobile)]
        public int MaxQueuedFrames { get; set; } = SettingDefaults.Debug.MaxQueuedFrames;

        [HideInSettingUI]
        public bool FrameTimingDiagnostics { get; set; } = SettingDefaults.Debug.FrameTimingDiagnostics;

        /// <summary>
        /// Gets or sets a value indicating whether a press is judged at the time it happened instead of the time of the
        /// frame that sampled it. Disabling this restores the frame-time judgment.
        /// </summary>
        [HideInSettingUI]
        public bool InputTimestampJudge { get; set; } = SettingDefaults.Debug.InputTimestampJudge;

        [HideInSettingUI]
        public int TapPoolCapacity { get; set; } = SettingDefaults.Debug.TapPoolCapacity;

        [HideInSettingUI]
        public int HoldPoolCapacity { get; set; } = SettingDefaults.Debug.HoldPoolCapacity;

        [HideInSettingUI]
        public int TouchPoolCapacity { get; set; } = SettingDefaults.Debug.TouchPoolCapacity;

        [HideInSettingUI]
        public int TouchHoldPoolCapacity { get; set; } = SettingDefaults.Debug.TouchHoldPoolCapacity;

        [HideInSettingUI]
        public int EachLinePoolCapacity { get; set; } = SettingDefaults.Debug.EachLinePoolCapacity;

        [HideInSettingUI]
        [JsonIgnoreOnPlatform(SettingPlatform.IOS)]
        public LogLevel DebugLevel { get; set; } = SettingDefaults.Debug.DebugLevel;
    }
}
