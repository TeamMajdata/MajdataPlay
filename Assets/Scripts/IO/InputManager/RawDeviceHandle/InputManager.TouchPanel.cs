using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MajdataPlay.Numerics;

#nullable enable
namespace MajdataPlay.IO
{
    internal static unsafe partial class InputManager
    {
#if UNITY_STANDALONE || UNITY_ANDROID
        static class TouchPanel
        {
            static ITouchPanelDevice? _device;
            /// <summary>Whether <see cref="Init"/> subscribed to <see cref="GameDeviceManager.DevicesRepublished"/>.</summary>
            static bool _followsRepublish;
            readonly static bool[] _sensorStates = new bool[35];
            readonly static bool[] _isSensorHadOn = new bool[35];
            readonly static bool[] _isSensorHadOff = new bool[35];
            readonly static long[] _firstOnTicks = new long[35];
            readonly static long[] _firstOffTicks = new long[35];

            public static bool IsConnected => _device?.IsConnected ?? false;
            /// <summary>Gets whether a touch panel device is bound; the Android player only has one during a controller session.</summary>
            public static bool HasDevice => _device is not null;

            public static void Init()
            {
                GameDeviceManager.Init();
                _device = GameDeviceManager.TouchPanel;
                if (!_followsRepublish)
                {
                    _followsRepublish = true;
                    GameDeviceManager.DevicesRepublished += Rebind;
                }
            }

            public static void OnPreUpdate()
            {
                _device?.ReadTouchPanel(_sensorStates, _isSensorHadOn, _isSensorHadOff);
                _device?.ReadTouchPanelEdgeTicks(_firstOnTicks, _firstOffTicks);
            }

            /// <summary>
            /// Reads the published panel after <see cref="GameDeviceManager"/> replaced it at runtime, such as when the
            /// Android USB controller session is switched on or off, and forgets the old panel's frame.
            /// </summary>
            static void Rebind()
            {
                var device = GameDeviceManager.TouchPanel;
                if (ReferenceEquals(device, _device))
                {
                    return;
                }
                _device = device;
                Array.Clear(_sensorStates, 0, _sensorStates.Length);
                Array.Clear(_isSensorHadOn, 0, _isSensorHadOn.Length);
                Array.Clear(_isSensorHadOff, 0, _isSensorHadOff.Length);
                Array.Clear(_firstOnTicks, 0, _firstOnTicks.Length);
                Array.Clear(_firstOffTicks, 0, _firstOffTicks.Length);
            }

            /// <summary>
            /// Merges the Android USB controller's clicks of one logical sensor in this frame into the sensor's gameplay
            /// clicks, which hold the pointer clicks, by count: the larger count wins and the controller's clicks are
            /// undated. Does nothing for other panels.
            /// </summary>
            /// <param name="index">The logical sensor index, 0 to 32, with C1 and C2 folded into C.</param>
            /// <param name="clicks">The sensor's gameplay clicks of the frame.</param>
            public static void MergeControllerClicks(int index, List<long> clicks)
            {
                if (_device is AndroidUsbTouchPanelDevice controller)
                {
                    controller.MergeClicks(index, clicks);
                }
            }

            /// <summary>
            /// Gets the <see cref="InputClock"/> timestamp of the first press of a sensor slot since the last frame snapshot.
            /// </summary>
            /// <param name="index">Zero-based sensor slot index (valid range 0-34).</param>
            /// <returns>The timestamp, or zero when the sensor did not turn on or the device cannot date it.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static long GetPressTicks(int index)
            {
                if (_device is null || !index.InRange(0, 34))
                    return 0;

                return _firstOnTicks[index];
            }

            /// <summary>
            /// Gets the <see cref="InputClock"/> timestamp of the first release of a sensor slot since the last frame snapshot.
            /// </summary>
            /// <param name="index">Zero-based sensor slot index (valid range 0-34).</param>
            /// <returns>The timestamp, or zero when the sensor did not turn off or the device cannot date it.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static long GetReleaseTicks(int index)
            {
                if (_device is null || !index.InRange(0, 34))
                    return 0;

                return _firstOffTicks[index];
            }

            /// <summary>
            /// See also <seealso cref="IsHadOn(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsHadOn(SensorArea area)
            {
                if (area < SensorArea.C)
                {
                    return _isSensorHadOn[(int)area];
                }
                else if (area == SensorArea.C)
                {
                    return _isSensorHadOn[16] || _isSensorHadOn[17];
                }
                else if (area <= SensorArea.E8)
                {
                    return _isSensorHadOn[(int)area + 1];
                }
                return false;
            }
            /// <summary>
            /// See also <seealso cref="IsOn(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsOn(SensorArea area)
            {
                if (area < SensorArea.C)
                {
                    return _sensorStates[(int)area];
                }
                else if (area == SensorArea.C)
                {
                    return _sensorStates[16] || _sensorStates[17];
                }
                else if (area <= SensorArea.E8)
                {
                    return _sensorStates[(int)area + 1];
                }
                return false;
            }
            /// <summary>
            /// See also <seealso cref="IsHadOff(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsHadOff(SensorArea area)
            {
                if (area < SensorArea.C)
                {
                    return _isSensorHadOff[(int)area];
                }
                else if (area == SensorArea.C)
                {
                    return _isSensorHadOff[16] && _isSensorHadOff[17];
                }
                else if (area <= SensorArea.E8)
                {
                    return _isSensorHadOff[(int)area + 1];
                }
                return false;
            }
            /// <summary>
            /// See also <seealso cref="IsOff(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsOff(SensorArea area)
            {
                return !IsOn(area);
            }
            /// <summary>
            /// See also <seealso cref="IsCurrentlyOn(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsCurrentlyOn(SensorArea area)
            {
                if (area < SensorArea.C)
                {
                    return IsCurrentlyOn((int)area);
                }
                else if (area == SensorArea.C)
                {
                    return IsCurrentlyOn(16) || IsCurrentlyOn(17);
                }
                else if (area <= SensorArea.E8)
                {
                    return IsCurrentlyOn((int)area + 1);
                }
                return false;
            }
            /// <summary>
            /// See also <seealso cref="IsCurrentlyOff(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsCurrentlyOff(SensorArea area)
            {
                return !IsCurrentlyOn(area);
            }



            /// <summary>
            /// Determines whether the sensor at the given index was ever ON
            /// during the interval between the two most recent OnPreUpdate calls.
            /// </summary>
            /// <param name="index">
            /// Zero‑based sensor index (valid range 0-33).
            /// </param>
            /// <returns>
            /// True if the sensor was ON at any point during that interval; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsHadOn(int index)
            {
                if (!index.InRange(0, 33))
                    return false;

                return _isSensorHadOn[index];
            }
            /// <summary>
            /// Determines whether the sensor at the given index is ON in the this frame.
            /// </summary>
            /// <param name="index">
            /// Zero‑based sensor index (valid range 0-33).
            /// </param>
            /// <returns>
            /// True if the sensor state is ON in this frame; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsOn(int index)
            {
                if (!index.InRange(0, 33))
                    return false;

                return _sensorStates[index];
            }
            /// <summary>
            /// Determines whether the sensor at the given index was ever OFF
            /// during the interval between the two most recent OnPreUpdate calls.
            /// </summary>
            /// <param name="index">
            /// Zero‑based sensor index (valid range 0-33).
            /// </param>
            /// <returns>
            /// True if the sensor was OFF at any point during that interval; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsHadOff(int index)
            {
                if (!index.InRange(0, 33))
                    return false;

                return _isSensorHadOff[index];
            }
            /// <summary>
            /// Determines whether the sensor at the given index is OFF in the this frame.
            /// </summary>
            /// <param name="index">
            /// Zero‑based sensor index (valid range 0-33).
            /// </param>
            /// <returns>
            /// True if the sensor state is OFF in this frame; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsOff(int index)
            {
                return !IsOn(index);
            }
            /// <summary>
            /// Retrieves the real‑time state of the sensor at the given index
            /// as read from the IO thread, indicating whether it is currently ON.
            /// </summary>
            /// <param name="index">
            /// Zero‑based sensor index (valid range 0-33).
            /// </param>
            /// <returns>
            /// True if the sensor is ON according to the latest IO thread reading; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsCurrentlyOn(int index)
            {
                if (!index.InRange(0, 33))
                    return false;

                return _device?.IsSensorCurrentlyOn(index) ?? false;
            }
            /// <summary>
            /// Retrieves the real‑time state of the sensor at the given index
            /// as read from the IO thread, indicating whether it is currently OFF.
            /// </summary>
            /// <param name="index">
            /// Zero‑based sensor index (valid range 0-33).
            /// </param>
            /// <returns>
            /// True if the sensor is OFF according to the latest IO thread reading; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsCurrentlyOff(int index)
            {
                return !IsCurrentlyOn(index);
            }
        }
#endif
    }
}
