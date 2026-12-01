using System;
using System.Runtime.Serialization;
using MajdataPlay.Settings.OptionEnumerators;
using MajdataPlay.Settings.Runtime;
using Newtonsoft.Json;
using UnityEngine.Scripting;
#nullable enable
namespace MajdataPlay.Settings
{
    public class IOOptions
    {
        /// <summary>The platforms that do not store the Android USB controller options.</summary>
        private const SettingPlatform NonAndroid = SettingPlatform.Desktop | SettingPlatform.IOS;

        /// <summary>The stored external display rotation; unknown values are replaced by 90 degrees when set.</summary>
        private ExternalDisplayRotationOption _externalDisplayRotation = SettingDefaults.IO.ExternalDisplayRotation;

#if UNITY_STANDALONE
        public DeviceManufacturerOption? Manufacturer { get; set; } = SettingDefaults.IO.Manufacturer;

        public int Player { get; set; } = SettingDefaults.IO.Player;
#endif

        /// <summary>Gets or sets the input device options; stored, but not listed in the IO menu.</summary>
        [HideInSettingUI]
        public InputDeviceOptions InputDevice { get; set; } = new();
#if UNITY_STANDALONE

        public OutputDeviceOptions OutputDevice { get; set; } = new();
#endif

        /// <summary>
        /// Gets or sets whether a supported USB controller (Oniimai or Maimoller) drives input and lighting on Android.
        /// Off by default; while off, no USB receiver, controller polling, lighting or external display work runs.
        /// </summary>
        [JsonIgnoreOnPlatform(NonAndroid)]
        [UseTranslation(TranslationTarget.OptionValue, "MAJSETTING_ANDROID_CONTROLLER_OPTION_{1}")]
        [OptionEnumerator(typeof(AndroidControllerBooleanSettingEnumerator))]
        public bool AndroidUsbControllerEnabled { get; set; } = SettingDefaults.IO.AndroidUsbControllerEnabled;

        /// <summary>
        /// Gets or sets whether the game is shown on an attached external display while the USB controller is enabled.
        /// The value is kept while the controller is switched off.
        /// </summary>
        [JsonIgnoreOnPlatform(NonAndroid)]
        [ShowInSettingUIWhen(nameof(AndroidUsbControllerEnabled), true)]
        [UseTranslation(TranslationTarget.OptionValue, "MAJSETTING_ANDROID_CONTROLLER_OPTION_{1}")]
        [OptionEnumerator(typeof(AndroidControllerBooleanSettingEnumerator))]
        public bool ExternalDisplayOutput { get; set; } = SettingDefaults.IO.ExternalDisplayOutput;

        /// <summary>
        /// Gets or sets the rotation of the game on the external display. Read and written through
        /// <see cref="SerializedExternalDisplayRotation"/>, so an unknown stored value selects the default.
        /// </summary>
        [JsonIgnore]
        [ShowInSettingUIWhen(nameof(AndroidUsbControllerEnabled), true)]
        [ShowInSettingUIWhen(nameof(ExternalDisplayOutput), true)]
        [OptionEnumerator(typeof(AndroidControllerEnumSettingEnumerator))]
        public ExternalDisplayRotationOption ExternalDisplayRotation
        {
            get => _externalDisplayRotation;
            set => _externalDisplayRotation = Enum.IsDefined(typeof(ExternalDisplayRotationOption), value)
                ? value : SettingDefaults.IO.ExternalDisplayRotation;
        }

        /// <summary>
        /// Stores <see cref="ExternalDisplayRotation"/> by name. Reading accepts any string or number and falls back to the
        /// default for a value that is not a defined rotation, so a damaged entry cannot fail the whole settings file.
        /// </summary>
        [Preserve]
        [JsonProperty(nameof(ExternalDisplayRotation))]
        [JsonIgnoreOnPlatform(NonAndroid)]
        private string? SerializedExternalDisplayRotation
        {
            get => _externalDisplayRotation.ToString();
            set => _externalDisplayRotation = ParseRotation(value);
        }

        /// <summary>Returns the rotation in degrees that Java applies to the external display.</summary>
        /// <param name="rotation">The rotation option.</param>
        /// <returns>90 or 270; an undefined option maps to 90.</returns>
        public static int ToDegrees(ExternalDisplayRotationOption rotation)
        {
            return rotation switch
            {
                ExternalDisplayRotationOption.Degrees270 => 270,
                _ => 90
            };
        }

        /// <summary>Parses a stored rotation.</summary>
        /// <param name="value">The stored name or number, or null.</param>
        /// <returns>The defined rotation it names, or the default rotation.</returns>
        private static ExternalDisplayRotationOption ParseRotation(string? value)
        {
            if (Enum.TryParse<ExternalDisplayRotationOption>(value, true, out var rotation)
                && Enum.IsDefined(typeof(ExternalDisplayRotationOption), rotation))
            {
                return rotation;
            }
            return SettingDefaults.IO.ExternalDisplayRotation;
        }

        /// <summary>Resets the rotation before reading, so an omitted entry keeps the default.</summary>
        /// <param name="context">The serializer's streaming context.</param>
        [OnDeserializing]
        private void OnReading(StreamingContext context)
        {
            _externalDisplayRotation = SettingDefaults.IO.ExternalDisplayRotation;
        }
    }
}
