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
            /// <summary>Whether a button of the newly selected ring is still gated, see <see cref="_gatedButtons"/>.</summary>
            static bool _awaitNeutral;
            /// <summary>The ring replaced since the previous frame, whose final presses the next frame publishes, or null.</summary>
            static IButtonRingDevice? _replaced;
            /// <summary>
            /// The Android USB controller ring whose final presses this frame publishes, or null: the ring replaced in this
            /// frame, or the published ring whose binding ended before it was ever selected.
            /// </summary>
            static AndroidUsbButtonRingDevice? _replacedController;
            public static bool IsConnected => _device?.IsConnected ?? false;
            /// <summary>Gets whether the Android USB controller ring is the connected source of this frame.</summary>
            public static bool IsControllerConnected => Source is AndroidUsbButtonRingDevice controller && controller.IsConnected;
            /// <summary>
            /// Gets whether this frame's clicks come from the Android USB controller instead of state changes: it is the
            /// source, or this frame publishes its final presses after it was replaced or its binding ended.
            /// </summary>
            public static bool UsesControllerClicks => Source is AndroidUsbButtonRingDevice || _replacedController is not null;
            /// <summary>Gets the ring read in the current frame: <see cref="_device"/> or <see cref="_fallback"/>.</summary>
            static IButtonRingDevice? Source => _usingFallback ? _fallback : _device;
            static readonly bool[] _buttonStates = new bool[12];
            static readonly bool[] _isBtnHadOn = new bool[12];
            static readonly bool[] _isBtnHadOff = new bool[12];
            static readonly long[] _firstOnTicks = new long[12];
            static readonly long[] _firstOffTicks = new long[12];

            /// <summary>
            /// The buttons of the newly selected ring that count only once that ring saw them released, or pressed after
            /// a release, so a control held across the handover never presses.
            /// </summary>
            static readonly bool[] _gatedButtons = new bool[12];
            /// <summary>The buttons whose input of this frame the handover gate removed.</summary>
            static readonly bool[] _suppressedButtons = new bool[12];
            /// <summary>
            /// The buttons the handover gate opened in this frame by a press after a release: a press the ring saw before
            /// that release continued one held across the handover, so only the presses after it count.
            /// </summary>
            static readonly bool[] _openedButtons = new bool[12];
            /// <summary>The buttons whose press in this frame a replaced or ended ring published.</summary>
            static readonly bool[] _handedOverButtons = new bool[12];
            /// <summary>The buttons whose press in this frame <see cref="_replacedController"/> published.</summary>
            static readonly bool[] _controllerHandedOverButtons = new bool[12];
            /// <summary>
            /// The buttons of <see cref="_controllerHandedOverButtons"/> that another ring also pressed in this frame, such
            /// as the selected fallback ring, whose edge click stays because it is not the controller's own.
            /// </summary>
            static readonly bool[] _sharedEdgeButtons = new bool[12];
            /// <summary>The held states read from the replaced ring.</summary>
            static readonly bool[] _replacedStates = new bool[12];
            /// <summary>Whether each button of the replaced ring was on during its final frame.</summary>
            static readonly bool[] _replacedHadOn = new bool[12];
            /// <summary>Whether each button of the replaced ring was off during its final frame.</summary>
            static readonly bool[] _replacedHadOff = new bool[12];
            /// <summary>The press times read from the replaced ring.</summary>
            static readonly long[] _replacedOnTicks = new long[12];
            /// <summary>The release times read from the replaced ring.</summary>
            static readonly long[] _replacedOffTicks = new long[12];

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

            /// <summary>
            /// Reads the frame snapshot, gates the buttons a newly selected ring held across the handover, suppresses
            /// keyboard game keys consumed by text input, and publishes the final presses of a ring replaced since the
            /// previous frame.
            /// </summary>
            public static void OnPreUpdate()
            {
                var previous = Source;
                _usingFallback = ShouldUseFallback();
                HandOver(previous);
                var source = Source;
                source?.ReadButtons(_buttonStates, _isBtnHadOn, _isBtnHadOff);
                source?.ReadButtonEdgeTicks(_firstOnTicks, _firstOffTicks);
                Array.Clear(_suppressedButtons, 0, _suppressedButtons.Length);
                Array.Clear(_openedButtons, 0, _openedButtons.Length);
                if (_awaitNeutral)
                {
                    ApplyNeutralGate(source);
                }
                FilterTextInputKeys(IsKeyboard(source));
                PublishReplacedPresses();
            }

            /// <summary>
            /// Merges the Android USB controller's clicks of one button in this frame into the button's gameplay clicks,
            /// which hold the pointer clicks, by count: the larger count wins and the controller's clicks are undated.
            /// The controller is the source, whose presses the handover gate removed are skipped and of whose buttons the
            /// gate opened in this frame only the presses after a release count, or a ring whose final presses this frame
            /// publishes, which still count by its own count but keep the edge click of a press another ring also had,
            /// such as the selected fallback ring. Does nothing otherwise.
            /// </summary>
            /// <param name="index">The button index, 0 to 7.</param>
            /// <param name="hasEdgeClick">
            /// Whether <paramref name="clicks"/> also holds the undated click derived from the ring's press edge, which
            /// the controller's own count replaces.
            /// </param>
            /// <param name="clicks">The button's gameplay clicks of the frame.</param>
            public static void MergeControllerClicks(int index, bool hasEdgeClick, List<long> clicks)
            {
                if (Source is AndroidUsbButtonRingDevice controller)
                {
                    if (_suppressedButtons[index])
                    {
                        return;
                    }
                    // A final press of the replaced ring keeps its own edge click; the controller only pads the count.
                    controller.MergeClicks(index, hasEdgeClick && !_handedOverButtons[index], _openedButtons[index],
                        clicks);
                }
                else if (_replacedController is not null && _controllerHandedOverButtons[index])
                {
                    // A press another ring also had keeps its edge click; the controller only pads the count.
                    _replacedController.MergeClicks(index, hasEdgeClick && !_sharedEdgeButtons[index], false, clicks);
                }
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
            /// frame is forgotten, its final presses are published once by the next frame, and each button of the new
            /// ring counts only once that ring saw it released or pressed after a release.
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
                Array.Fill(_gatedButtons, _awaitNeutral);
                _replaced = previous;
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

            /// <summary>
            /// Keeps each gated button of the newly selected ring released until that ring saw it released or pressed
            /// after a release: a control held continuously across the handover never presses, while a tap the ring
            /// completed after a confirmed release, also within the frame of the handover, counts, without the press
            /// held before that release (see <see cref="_openedButtons"/>).
            /// </summary>
            /// <param name="source">The ring read in this frame.</param>
            static void ApplyNeutralGate(IButtonRingDevice? source)
            {
                var gated = false;
                for (var i = 0; i < _gatedButtons.Length; i++)
                {
                    if (!_gatedButtons[i])
                    {
                        continue;
                    }
                    if (IsPressedAfterRelease(source, i))
                    {
                        _gatedButtons[i] = false;
                        _openedButtons[i] = true;
                        continue;
                    }
                    var held = _buttonStates[i];
                    if (held || _isBtnHadOn[i])
                    {
                        // Held across the handover: this frame's on part continues a press the previous ring had.
                        SuppressButton(i);
                    }
                    // A button released now was seen released, so its next press counts.
                    _gatedButtons[i] = held;
                    gated |= held;
                }
                _awaitNeutral = gated;
            }

            /// <summary>Returns whether the ring saw a button pressed in this frame after it had been released.</summary>
            /// <param name="source">The ring read in this frame.</param>
            /// <param name="index">The button index.</param>
            /// <returns>
            /// True for a press the Android USB controller saw after a release it observed or confirmed, or for a press
            /// another ring dated or saw after a released sample within the frame; false for a control held throughout.
            /// </returns>
            static bool IsPressedAfterRelease(IButtonRingDevice? source, int index)
            {
                if (source is AndroidUsbButtonRingDevice controller)
                {
                    // The controller is polled without edge times; it tracks which presses followed a release.
                    return controller.IsPressedAfterRelease(index);
                }
                return _firstOnTicks[index] != 0 || (_buttonStates[index] && _isBtnHadOff[index]);
            }

            /// <summary>Removes one button's input of this frame.</summary>
            /// <param name="index">The button index.</param>
            static void SuppressButton(int index)
            {
                _buttonStates[index] = false;
                _isBtnHadOn[index] = false;
                _isBtnHadOff[index] = true;
                _firstOnTicks[index] = 0;
                _firstOffTicks[index] = 0;
                _suppressedButtons[index] = true;
            }

            /// <summary>
            /// Publishes the final presses of the ring replaced since the previous frame once, completed in this frame: a
            /// tap it latched right before the handover, such as one an unplugged controller delivered with its final
            /// batch, still counts, while nothing it held stays held. Keyboard keys a text field consumed stay inactive.
            /// The final presses of an Android USB controller whose binding ended before its ring was ever selected, such
            /// as one bound, tapped and unplugged between two frames while the fallback stayed selected, count once too.
            /// </summary>
            static void PublishReplacedPresses()
            {
                Array.Clear(_handedOverButtons, 0, _handedOverButtons.Length);
                Array.Clear(_controllerHandedOverButtons, 0, _controllerHandedOverButtons.Length);
                Array.Clear(_sharedEdgeButtons, 0, _sharedEdgeButtons.Length);
                var replaced = _replaced;
                _replaced = null;
                _replacedController = null;
                if (replaced is not null)
                {
                    PublishFinalPresses(replaced);
                }
                // No handover replaced a controller ring that stayed disconnected on both sides of the poll.
                if (_device is AndroidUsbButtonRingDevice ended && ended.HoldsFinalPresses
                    && !ReferenceEquals(ended, Source) && !ReferenceEquals(ended, replaced))
                {
                    PublishFinalPresses(ended);
                }
            }

            /// <summary>Adds the presses a ring had during its final frame to this frame, completed in it.</summary>
            /// <param name="ring">The ring that is no longer read, or whose binding ended.</param>
            static void PublishFinalPresses(IButtonRingDevice ring)
            {
                var controller = ring as AndroidUsbButtonRingDevice;
                if (controller is not null)
                {
                    _replacedController = controller;
                }
                ring.ReadButtons(_replacedStates, _replacedHadOn, _replacedHadOff);
                ring.ReadButtonEdgeTicks(_replacedOnTicks, _replacedOffTicks);
                var keyboard = IsKeyboard(ring);
                for (var i = 0; i < _replacedHadOn.Length; i++)
                {
                    if (!_replacedHadOn[i] || (keyboard && IsConsumedByText(i)))
                    {
                        continue;
                    }
                    if (controller is not null)
                    {
                        _controllerHandedOverButtons[i] = true;
                        // The selected ring or a ring published before this one pressed the button too.
                        _sharedEdgeButtons[i] |= _buttonStates[i] || _isBtnHadOn[i];
                    }
                    _handedOverButtons[i] = true;
                    _isBtnHadOn[i] = true;
                    _isBtnHadOff[i] = true;
                    _firstOnTicks[i] = Earliest(_firstOnTicks[i], _replacedOnTicks[i]);
                }
            }

            /// <summary>Returns whether a ring is the keyboard ring of this platform, whose game keys text input consumes.</summary>
            /// <param name="device">The ring.</param>
            /// <returns>True for the platform's keyboard ring.</returns>
            static bool IsKeyboard(IButtonRingDevice? device)
            {
#if UNITY_STANDALONE
                return device is KeyboardButtonRingDevice;
#elif UNITY_ANDROID
                return device is AndroidKeyboardButtonRingDevice;
#elif UNITY_IOS
                return device is IOSKeyboardButtonRingDevice;
#else
                return false;
#endif
            }

            /// <summary>Returns whether a keyboard game key belongs to a text field now or until its release.</summary>
            /// <param name="index">The button index.</param>
            /// <returns>True while a text field takes the key.</returns>
            static bool IsConsumedByText(int index)
            {
                return index < _textInputSuppressedKeys.Length
                    && (SuppressKeyboardGameButtons || _textInputSuppressedKeys[index]);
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
