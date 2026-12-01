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
            /// <summary>The <see cref="GameDeviceManager.Generation"/> that <see cref="_device"/> was read from.</summary>
            static int _generation;

            public static bool IsConnected => _device?.IsConnected ?? false;

            public static void Init()
            {
                GameDeviceManager.Init();
                Bind();
            }

            public static void WriteLeds(ReadOnlySpan<Color> colors, byte cabinetBrightness)
            {
                if (_generation != GameDeviceManager.Generation)
                {
                    // A device was installed or removed at runtime, such as the Android USB controller session.
                    Bind();
                }
                _device?.WriteLeds(colors, cabinetBrightness);
            }

            /// <summary>Reads the published LED device and sends it the current output state.</summary>
            static void Bind()
            {
                _generation = GameDeviceManager.Generation;
                _device = GameDeviceManager.LedDevice;
                _device?.WriteLeds(_ledRingColors, _cabinetLightBrightness);
            }
        }
    }
}
#endif
