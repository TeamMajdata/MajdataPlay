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
        /// <summary>The stored USB controller type; unknown values are replaced by automatic recognition.</summary>
        private AndroidUsbControllerProfileOption _androidUsbControllerProfile =
            SettingDefaults.IO.AndroidUsbControllerProfile;
        /// <summary>The stored USB controller input mode; unknown values are replaced by the IO4 report.</summary>
        private AndroidUsbInputModeOption _androidUsbInputMode = SettingDefaults.IO.AndroidUsbInputMode;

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
        /// Gets or sets whether a supported USB controller drives input and lighting on Android. Off by default; while
        /// off, no USB receiver, controller polling, lighting or external display work runs.
        /// </summary>
        [JsonIgnoreOnPlatform(NonAndroid)]
        [UseTranslation(TranslationTarget.OptionValue, "MAJSETTING_ANDROID_CONTROLLER_OPTION_{1}")]
        [OptionEnumerator(typeof(AndroidControllerBooleanSettingEnumerator))]
        public bool AndroidUsbControllerEnabled { get; set; } = SettingDefaults.IO.AndroidUsbControllerEnabled;

        /// <summary>
        /// Gets or sets the USB controller type: automatic recognition, or only General or only Dao controllers. Read and
        /// written through <see cref="SerializedAndroidUsbControllerProfile"/>, so an unknown stored value selects the
        /// default; a change applies at once, releasing a connected controller of another type.
        /// </summary>
        [JsonIgnore]
        [ShowInSettingUIWhen(nameof(AndroidUsbControllerEnabled), true)]
        [OptionEnumerator(typeof(AndroidControllerEnumSettingEnumerator))]
        public AndroidUsbControllerProfileOption AndroidUsbControllerProfile
        {
            get => _androidUsbControllerProfile;
            set => _androidUsbControllerProfile = Enum.IsDefined(typeof(AndroidUsbControllerProfileOption), value)
                ? value : SettingDefaults.IO.AndroidUsbControllerProfile;
        }

        /// <summary>
        /// Gets or sets the button source of a controller that offers several: its IO4 board report, or its keyboard
        /// with the first- or second-player key map. Read and written through
        /// <see cref="SerializedAndroidUsbInputMode"/>, so an unknown stored value selects the default; a change applies
        /// at once and reconnects the controller with the new buttons.
        /// </summary>
        [JsonIgnore]
        [ShowInSettingUIWhen(nameof(AndroidUsbControllerEnabled), true)]
        [OptionEnumerator(typeof(AndroidControllerEnumSettingEnumerator))]
        public AndroidUsbInputModeOption AndroidUsbInputMode
        {
            get => _androidUsbInputMode;
            set => _androidUsbInputMode = Enum.IsDefined(typeof(AndroidUsbInputModeOption), value)
                ? value : SettingDefaults.IO.AndroidUsbInputMode;
        }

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
            set => _externalDisplayRotation = ParseOption(value, SettingDefaults.IO.ExternalDisplayRotation);
        }

        /// <summary>
        /// Stores <see cref="AndroidUsbControllerProfile"/> by name. Reading accepts any string or number and falls back
        /// to the default for a value that is not a defined type, so a damaged entry cannot fail the whole settings file.
        /// </summary>
        [Preserve]
        [JsonProperty(nameof(AndroidUsbControllerProfile))]
        [JsonIgnoreOnPlatform(NonAndroid)]
        private string? SerializedAndroidUsbControllerProfile
        {
            get => _androidUsbControllerProfile.ToString();
            set => _androidUsbControllerProfile = ParseOption(value, SettingDefaults.IO.AndroidUsbControllerProfile);
        }

        /// <summary>
        /// Stores <see cref="AndroidUsbInputMode"/> by name. Reading accepts any string or number and falls back to the
        /// default for a value that is not a defined mode, so a damaged entry cannot fail the whole settings file.
        /// </summary>
        [Preserve]
        [JsonProperty(nameof(AndroidUsbInputMode))]
        [JsonIgnoreOnPlatform(NonAndroid)]
        private string? SerializedAndroidUsbInputMode
        {
            get => _androidUsbInputMode.ToString();
            set => _androidUsbInputMode = ParseOption(value, SettingDefaults.IO.AndroidUsbInputMode);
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

        /// <summary>Parses a stored option of an enum setting.</summary>
        /// <typeparam name="TOption">The option enum.</typeparam>
        /// <param name="value">The stored name or number, or null.</param>
        /// <param name="fallback">The default option.</param>
        /// <returns>The defined option it names, ignoring case, or <paramref name="fallback"/>.</returns>
        private static TOption ParseOption<TOption>(string? value, TOption fallback) where TOption : struct, Enum
        {
            if (Enum.TryParse<TOption>(value, true, out var option) && Enum.IsDefined(typeof(TOption), option))
            {
                return option;
            }
            return fallback;
        }

        /// <summary>Resets the stored enum options before reading, so an omitted entry keeps the default.</summary>
        /// <param name="context">The serializer's streaming context.</param>
        [OnDeserializing]
        private void OnReading(StreamingContext context)
        {
            _externalDisplayRotation = SettingDefaults.IO.ExternalDisplayRotation;
            _androidUsbControllerProfile = SettingDefaults.IO.AndroidUsbControllerProfile;
            _androidUsbInputMode = SettingDefaults.IO.AndroidUsbInputMode;
        }

    }
}
