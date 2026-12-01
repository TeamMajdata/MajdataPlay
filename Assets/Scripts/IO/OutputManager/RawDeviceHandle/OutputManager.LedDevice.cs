#if UNITY_STANDALONE || UNITY_ANDROID
using System;
using UnityEngine;

#nullable enable
namespace MajdataPlay.IO
{
    public static partial class OutputManager
    {
        static class LedDevice
        {
            static ILedDevice? _device;
            /// <summary>Whether <see cref="Init"/> subscribed to <see cref="GameDeviceManager.DevicesRepublished"/>.</summary>
            static bool _followsRepublish;

            public static bool IsConnected => _device?.IsConnected ?? false;

            public static void Init()
            {
                GameDeviceManager.Init();
                _device = GameDeviceManager.LedDevice;
                _device?.WriteLeds(_ledRingColors, _cabinetLightBrightness);
                if (!_followsRepublish)
                {
                    _followsRepublish = true;
                    GameDeviceManager.DevicesRepublished += OnDevicesRepublished;
                }
            }

            public static void WriteLeds(ReadOnlySpan<Color> colors, byte cabinetBrightness)
            {
                _device?.WriteLeds(colors, cabinetBrightness);
            }

            /// <summary>
            /// Reads the published LED device after <see cref="GameDeviceManager"/> replaced it at runtime, such as when the
            /// Android USB controller session is switched on or off, and sends it the current output state.
            /// </summary>
            static void OnDevicesRepublished()
            {
                lock (_ledStateLock)
                {
                    var device = GameDeviceManager.LedDevice;
                    if (ReferenceEquals(device, _device))
                    {
                        return;
                    }
                    _device = device;
                    _device?.WriteLeds(_ledRingColors, _cabinetLightBrightness);
                }
            }
        }
    }
}
#endif
