using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
#nullable enable
namespace MajdataPlay.IO
{
    internal static partial class InputManager
    {
        static class ButtonRing
        {
            static IButtonRingDevice? _device;
            /// <summary>The ring used while <see cref="_device"/> is disconnected, or null without a fallback.</summary>
            static IButtonRingDevice? _fallback;
            /// <summary>Whether the previous frame read <see cref="_fallback"/> instead of <see cref="_device"/>.</summary>
            static bool _usingFallback;
            /// <summary>Whether <see cref="Init"/> subscribed to <see cref="GameDeviceManager.DevicesRepublished"/>.</summary>
            static bool _followsRepublish;
            /// <summary>Whether the newly selected ring must report every button released before it counts.</summary>
            static bool _awaitNeutral;
            public static bool IsConnected => _device?.IsConnected ?? false;
            /// <summary>Gets whether the Android USB controller ring is the connected source of this frame.</summary>
            public static bool IsControllerConnected => Source is AndroidUsbButtonRingDevice controller && controller.IsConnected;
            /// <summary>Gets whether this frame's clicks come from the Android USB controller instead of state changes.</summary>
            public static bool UsesControllerClicks => Source is AndroidUsbButtonRingDevice;
            /// <summary>Gets the ring read in the current frame: <see cref="_device"/> or <see cref="_fallback"/>.</summary>
            static IButtonRingDevice? Source => _usingFallback ? _fallback : _device;
            static readonly bool[] _buttonStates = new bool[12];
            static readonly bool[] _isBtnHadOn = new bool[12];
            static readonly bool[] _isBtnHadOff = new bool[12];
            static readonly long[] _firstOnTicks = new long[12];
            static readonly long[] _firstOffTicks = new long[12];

            /// <summary>Tracks game keys suppressed by a text field until their release.</summary>
            static readonly bool[] _textInputSuppressedKeys = new bool[8];

            public static void Init()
            {
                GameDeviceManager.Init();
                _device = GameDeviceManager.ButtonRing;
                _fallback = GameDeviceManager.FallbackButtonRing;
                _usingFallback = ShouldUseFallback();
                if (!_followsRepublish)
                {
                    _followsRepublish = true;
                    GameDeviceManager.DevicesRepublished += Rebind;
                }
            }

            /// <summary>Reads the frame snapshot and suppresses keyboard game keys consumed by text input.</summary>
            public static void OnPreUpdate()
            {
                var previous = Source;
                _usingFallback = ShouldUseFallback();
                HandOver(previous);
                var source = Source;
                source?.ReadButtons(_buttonStates, _isBtnHadOn, _isBtnHadOff);
                source?.ReadButtonEdgeTicks(_firstOnTicks, _firstOffTicks);
                if (_awaitNeutral)
                {
                    ApplyNeutralGate();
                }
#if UNITY_STANDALONE
                FilterTextInputKeys(source is KeyboardButtonRingDevice);
#elif UNITY_ANDROID
                FilterTextInputKeys(source is AndroidKeyboardButtonRingDevice);
#elif UNITY_IOS
                FilterTextInputKeys(source is IOSKeyboardButtonRingDevice);
#endif
            }

            /// <summary>
            /// Merges the Android USB controller's clicks of one button in this frame into the button's gameplay clicks,
            /// which hold the pointer clicks, by count: the larger count wins and the controller's clicks are undated.
            /// Does nothing while another ring is the source or a handover is gated.
            /// </summary>
            /// <param name="index">The button index, 0 to 7.</param>
            /// <param name="hasEdgeClick">
            /// Whether <paramref name="clicks"/> also holds the undated click derived from this ring's press edge, which
            /// the controller's own count replaces.
            /// </param>
            /// <param name="clicks">The button's gameplay clicks of the frame.</param>
            public static void MergeControllerClicks(int index, bool hasEdgeClick, List<long> clicks)
            {
                if (_awaitNeutral || Source is not AndroidUsbButtonRingDevice controller)
                {
                    return;
                }
                controller.MergeClicks(index, hasEdgeClick, clicks);
            }

            /// <summary>
            /// Reads the published ring and its fallback after <see cref="GameDeviceManager"/> replaced them at runtime,
            /// such as when the Android USB controller session is switched on or off. The ring read before the change
            /// is compared with the ring read after it, so a held key of a different ring waits for its release.
            /// </summary>
            static void Rebind()
            {
                var previous = Source;
                _device = GameDeviceManager.ButtonRing;
                _fallback = GameDeviceManager.FallbackButtonRing;
                _usingFallback = ShouldUseFallback();
                HandOver(previous);
            }

            /// <summary>
            /// Starts a handover when the ring of this frame differs from <paramref name="previous"/>: the old ring's
            /// frame is forgotten and the new ring must report every button released before it counts.
            /// </summary>
            /// <param name="previous">The ring read before the current selection.</param>
            static void HandOver(IButtonRingDevice? previous)
            {
                var source = Source;
                if (ReferenceEquals(previous, source))
                {
                    return;
                }
                _awaitNeutral = previous is not null && source is not null;
                ReleaseFrame();
            }

            /// <summary>Returns whether the fallback ring replaces the published ring, which is disconnected.</summary>
            /// <returns>True when a fallback exists and the published ring is missing or disconnected.</returns>
            static bool ShouldUseFallback()
            {
                return _fallback is not null && (_device is null || !_device.IsConnected);
            }

            /// <summary>Releases every button of the frame snapshot and forgets its edge times.</summary>
            static void ReleaseFrame()
            {
                Array.Clear(_buttonStates, 0, _buttonStates.Length);
                Array.Clear(_isBtnHadOn, 0, _isBtnHadOn.Length);
                Array.Clear(_firstOnTicks, 0, _firstOnTicks.Length);
                Array.Clear(_firstOffTicks, 0, _firstOffTicks.Length);
                for (var i = 0; i < _isBtnHadOff.Length; i++)
                {
                    _isBtnHadOff[i] = true;
                }
            }

            /// <summary>Keeps the frame released until the newly selected ring reports every button released once.</summary>
            static void ApplyNeutralGate()
            {
                for (var i = 0; i < _buttonStates.Length; i++)
                {
                    if (_buttonStates[i] || _isBtnHadOn[i])
                    {
                        ReleaseFrame();
                        return;
                    }
                }
                _awaitNeutral = false;
            }
            /// <summary>Keeps keyboard game keys inactive until release after a text field consumes them.</summary>
            /// <param name="isKeyboard">Whether the current device supplies keyboard input.</param>
            static void FilterTextInputKeys(bool isKeyboard)
            {
                if (!isKeyboard)
                {
                    return;
                }
                var isEditingText = SuppressKeyboardGameButtons;
                for (var i = 0; i < _textInputSuppressedKeys.Length; i++)
                {
                    var active = _buttonStates[i] || _isBtnHadOn[i];
                    if (isEditingText && active)
                    {
                        _textInputSuppressedKeys[i] = true;
                    }
                    if (!_textInputSuppressedKeys[i])
                    {
                        continue;
                    }
                    // Keep a key suppressed until release even if the text field loses focus.
                    _textInputSuppressedKeys[i] = active;
                    _buttonStates[i] = false;
                    _isBtnHadOn[i] = false;
                    _isBtnHadOff[i] = true;
                }
            }
            /// <summary>
            /// Gets the <see cref="InputClock"/> timestamp of the first press of a button since the last frame snapshot.
            /// </summary>
            /// <param name="index">Zero-based button index (valid range 0-11).</param>
            /// <returns>The timestamp, or zero when the button did not turn on or the device cannot date it.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static long GetPressTicks(int index)
            {
                if (Source is null || !index.InRange(0, 11))
                    return 0;

                return _firstOnTicks[index];
            }

            /// <summary>
            /// Gets the <see cref="InputClock"/> timestamp of the first release of a button since the last frame snapshot.
            /// </summary>
            /// <param name="index">Zero-based button index (valid range 0-11).</param>
            /// <returns>The timestamp, or zero when the button did not turn off or the device cannot date it.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static long GetReleaseTicks(int index)
            {
                if (Source is null || !index.InRange(0, 11))
                    return 0;

                return _firstOffTicks[index];
            }

            #region Queries
            /// <summary>
            /// Determines whether the button at the given index was ever ON
            /// during the interval between the two most recent OnPreUpdate calls.
            /// </summary>
            /// <param name="index">
            /// Zero‑based button index (valid range 0–11).
            /// </param>
            /// <returns>
            /// True if the button was ON at any point during that interval; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsHadOn(int index)
            {
                if (!index.InRange(0, 11))
                    return false;

                return _isBtnHadOn[index];
            }
            /// <summary>
            /// Determines whether the button at the given index is ON in the this frame.
            /// </summary>
            /// <param name="index">
            /// Zero‑based button index (valid range 0–11).
            /// </param>
            /// <returns>
            /// True if the button state is ON in this frame; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsOn(int index)
            {
                if (!index.InRange(0, 11))
                    return false;

                return _buttonStates[index];
            }
            /// <summary>
            /// Determines whether the button at the given index was ever OFF
            /// during the interval between the two most recent OnPreUpdate calls.
            /// </summary>
            /// <param name="index">
            /// Zero‑based button index (valid range 0–11).
            /// </param>
            /// <returns>
            /// True if the button was OFF at any point during that interval; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsHadOff(int index)
            {
                if (!index.InRange(0, 11))
                    return false;

                return _isBtnHadOff[index];
            }
            /// <summary>
            /// Determines whether the button at the given index is OFF in the this frame.
            /// </summary>
            /// <param name="index">
            /// Zero‑based button index (valid range 0–11).
            /// </param>
            /// <returns>
            /// True if the button state is OFF in this frame; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsOff(int index)
            {
                return !IsOn(index);
            }
            /// <summary>
            /// Retrieves the real‑time state of the button at the given index
            /// as read from the IO thread, indicating whether it is currently ON.
            /// </summary>
            /// <param name="index">
            /// Zero‑based button index (valid range 0–11).
            /// </param>
            /// <returns>
            /// True if the button is ON according to the latest IO thread reading; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsCurrentlyOn(int index)
            {
                if (!index.InRange(0, 11))
                    return false;

                return Source?.IsButtonCurrentlyOn(index) ?? false;
            }
            /// <summary>
            /// Retrieves the real‑time state of the button at the given index
            /// as read from the IO thread, indicating whether it is currently OFF.
            /// </summary>
            /// <param name="index">
            /// Zero‑based button index (valid range 0–11).
            /// </param>
            /// <returns>
            /// True if the button is OFF according to the latest IO thread reading; otherwise, false.
            /// </returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsCurrentlyOff(int index)
            {
                return !IsCurrentlyOn(index);
            }


            /// <summary>
            /// See also <seealso cref="IsHadOn(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsHadOn(ButtonZone area)
            {
                return IsHadOn(GetIndexFromArea(area));
            }
            /// <summary>
            /// See also <seealso cref="IsOn(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsOn(ButtonZone area)
            {
                return IsOn(GetIndexFromArea(area));
            }
            /// <summary>
            /// See also <seealso cref="IsHadOff(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsHadOff(ButtonZone area)
            {
                return IsHadOff(GetIndexFromArea(area));
            }
            /// <summary>
            /// See also <seealso cref="IsOff(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsOff(ButtonZone area)
            {
                return IsOff(GetIndexFromArea(area));
            }
            /// <summary>
            /// See also <seealso cref="IsCurrentlyOn(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsCurrentlyOn(ButtonZone area)
            {
                return IsCurrentlyOn(GetIndexFromArea(area));
            }
            /// <summary>
            /// See also <seealso cref="IsCurrentlyOff(int)"/>
            /// </summary>
            /// <param name="area"></param>
            /// <returns></returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool IsCurrentlyOff(ButtonZone area)
            {
                return IsCurrentlyOff(GetIndexFromArea(area));
            }
            #endregion

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static int GetIndexFromArea(ButtonZone area)
            {
                if (area < ButtonZone.A1 || area > ButtonZone.P2)
                {
                    ThrowHelper.OutOfRange(nameof(area));
                }
                return (int)area;
            }
        }
    }
}
