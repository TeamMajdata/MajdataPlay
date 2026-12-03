#nullable enable
namespace MajdataPlay.Settings
{
    public static partial class SettingDefaults
    {
        public static class IO
        {
#if UNITY_STANDALONE
            public static DeviceManufacturerOption? Manufacturer
            {
                get => null;
            }

            public const int Player = 1;
#endif

            /// <summary>The default of <see cref="IOOptions.AndroidUsbControllerEnabled"/>: off.</summary>
            public const bool AndroidUsbControllerEnabled = false;

            /// <summary>The default of <see cref="IOOptions.ExternalDisplayOutput"/>: off.</summary>
            public const bool ExternalDisplayOutput = false;

            /// <summary>The default of <see cref="IOOptions.ExternalDisplayRotation"/>: 90 degrees.</summary>
            public const ExternalDisplayRotationOption ExternalDisplayRotation = ExternalDisplayRotationOption.Degrees90;

            /// <summary>The default of <see cref="IOOptions.AndroidUsbControllerProfile"/>: automatic recognition.</summary>
            public const AndroidUsbControllerProfileOption AndroidUsbControllerProfile =
                AndroidUsbControllerProfileOption.Auto;

            /// <summary>The default of <see cref="IOOptions.AndroidUsbInputMode"/>: the IO4 board report.</summary>
            public const AndroidUsbInputModeOption AndroidUsbInputMode = AndroidUsbInputModeOption.IO4;

        }
    }
}
