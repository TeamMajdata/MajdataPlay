#nullable enable
using System;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Holds one game frame of Android USB controller input: the exact held state, whether each control was observed
    /// on or off since the previous frame, and the latched rising edges as click counts. A complete press and release
    /// between two frames is reported as observed on and as a click, never as held. The class has no Unity or JNI
    /// dependency so that regression tests can run it directly.
    /// </summary>
    internal sealed class AndroidControllerInputState
    {
        /// <summary>The held physical touch states, <see cref="AndroidControllerFrame.TransportSlotCount"/> entries.</summary>
        private readonly bool[] _touchStates = new bool[AndroidControllerFrame.TransportSlotCount];
        /// <summary>Whether each touch slot was on during the frame.</summary>
        private readonly bool[] _touchHadOn = new bool[AndroidControllerFrame.TransportSlotCount];
        /// <summary>Whether each touch slot was off during the frame.</summary>
        private readonly bool[] _touchHadOff = new bool[AndroidControllerFrame.TransportSlotCount];
        /// <summary>The physical touch click counts of the frame.</summary>
        private readonly int[] _touchClicks = new int[AndroidControllerFrame.RawTouchCount];
        /// <summary>The held button states, <see cref="AndroidControllerFrame.ButtonStateCount"/> entries.</summary>
        private readonly bool[] _buttonStates = new bool[AndroidControllerFrame.ButtonStateCount];
        /// <summary>Whether each button was on during the frame.</summary>
        private readonly bool[] _buttonHadOn = new bool[AndroidControllerFrame.ButtonStateCount];
        /// <summary>Whether each button was off during the frame.</summary>
        private readonly bool[] _buttonHadOff = new bool[AndroidControllerFrame.ButtonStateCount];
        /// <summary>The A1 to A8 click counts of the frame.</summary>
        private readonly int[] _buttonClicks = new int[AndroidControllerFrame.ButtonClickCount];
        /// <summary>
        /// Whether each button was seen released since the latest <see cref="Release"/>: by an observation, or by a
        /// neutral state the driver confirmed with <see cref="ConfirmButtonsReleased"/>.
        /// </summary>
        private readonly bool[] _buttonReleaseSeen = new bool[AndroidControllerFrame.ButtonStateCount];
        /// <summary>Whether each button was pressed during the frame after it had been seen released.</summary>
        private readonly bool[] _buttonPressedAfterRelease = new bool[AndroidControllerFrame.ButtonStateCount];
        /// <summary>The A1 to A8 clicks of the frame that followed a seen release, see <see cref="_buttonReleaseSeen"/>.</summary>
        private readonly int[] _buttonClicksAfterRelease = new int[AndroidControllerFrame.ButtonClickCount];
        /// <summary>Whether <see cref="Observe"/> ran since <see cref="BeginObservations"/>.</summary>
        private bool _observed;

        /// <summary>Creates a released state.</summary>
        public AndroidControllerInputState()
        {
            Release();
        }

        /// <summary>Gets the held physical touch states, <see cref="AndroidControllerFrame.TransportSlotCount"/> entries.</summary>
        public ReadOnlySpan<bool> TouchStates => _touchStates;
        /// <summary>Gets whether each touch slot was on during the frame.</summary>
        public ReadOnlySpan<bool> TouchHadOn => _touchHadOn;
        /// <summary>Gets whether each touch slot was off during the frame.</summary>
        public ReadOnlySpan<bool> TouchHadOff => _touchHadOff;
        /// <summary>Gets the physical touch click counts of the frame, <see cref="AndroidControllerFrame.RawTouchCount"/> entries.</summary>
        public ReadOnlySpan<int> TouchClicks => _touchClicks;
        /// <summary>Gets the held button states, <see cref="AndroidControllerFrame.ButtonStateCount"/> entries.</summary>
        public ReadOnlySpan<bool> ButtonStates => _buttonStates;
        /// <summary>Gets whether each button was on during the frame.</summary>
        public ReadOnlySpan<bool> ButtonHadOn => _buttonHadOn;
        /// <summary>Gets whether each button was off during the frame.</summary>
        public ReadOnlySpan<bool> ButtonHadOff => _buttonHadOff;
        /// <summary>Gets the A1 to A8 click counts of the frame, <see cref="AndroidControllerFrame.ButtonClickCount"/> entries.</summary>
        public ReadOnlySpan<int> ButtonClicks => _buttonClicks;
        /// <summary>
        /// Gets whether each button was pressed during the frame after it had been seen released, by an observation or a
        /// neutral state the driver confirmed, since the latest <see cref="Release"/>. A press seen first, such as one
        /// held while the controller connected, is no such press even though it may count as a click.
        /// <see cref="AndroidControllerFrame.ButtonStateCount"/> entries.
        /// </summary>
        public ReadOnlySpan<bool> ButtonPressedAfterRelease => _buttonPressedAfterRelease;
        /// <summary>
        /// Gets the A1 to A8 clicks of the frame that followed a release the controller saw, by an observation or a
        /// neutral state the driver confirmed, since the latest <see cref="Release"/>: <see cref="ButtonClicks"/> without
        /// a press seen first, such as one held while the controller connected. Outside the first presses after a reset
        /// both counts are equal. <see cref="AndroidControllerFrame.ButtonClickCount"/> entries.
        /// </summary>
        public ReadOnlySpan<int> ButtonClicksAfterRelease => _buttonClicksAfterRelease;

        /// <summary>Releases every control: nothing is held or clicked and every control was off during the frame.</summary>
        public void Release()
        {
            Array.Clear(_touchStates, 0, _touchStates.Length);
            Array.Clear(_touchHadOn, 0, _touchHadOn.Length);
            Array.Clear(_touchClicks, 0, _touchClicks.Length);
            Array.Clear(_buttonStates, 0, _buttonStates.Length);
            Array.Clear(_buttonHadOn, 0, _buttonHadOn.Length);
            Array.Clear(_buttonClicks, 0, _buttonClicks.Length);
            Array.Clear(_buttonReleaseSeen, 0, _buttonReleaseSeen.Length);
            Array.Clear(_buttonPressedAfterRelease, 0, _buttonPressedAfterRelease.Length);
            Array.Clear(_buttonClicksAfterRelease, 0, _buttonClicksAfterRelease.Length);
            Array.Fill(_touchHadOff, true);
            Array.Fill(_buttonHadOff, true);
            _observed = false;
        }

        /// <summary>
        /// Releases every held control but keeps what the frame observed: a control released here was on and is off
        /// during the frame, and its clicks still count. Used when the controller is gone right after its final reports,
        /// so a tap completed before an unplug is kept while nothing stays held.
        /// </summary>
        public void ReleaseHeld()
        {
            for (var i = 0; i < _touchStates.Length; i++)
            {
                if (_touchStates[i])
                {
                    _touchStates[i] = false;
                    _touchHadOff[i] = true;
                }
            }
            for (var i = 0; i < _buttonStates.Length; i++)
            {
                if (_buttonStates[i])
                {
                    _buttonStates[i] = false;
                    _buttonHadOff[i] = true;
                }
            }
            ClearUnusedTouchSlot();
        }

        /// <summary>
        /// Records that every button was confirmed released, as when a driver's neutral gate armed on a neutral report
        /// while the input stayed released, so a later press counts as a press after a release.
        /// </summary>
        public void ConfirmButtonsReleased()
        {
            Array.Fill(_buttonReleaseSeen, true);
        }

        /// <summary>
        /// Applies one Java input frame. The held words give the exact held state; the edge words, which Java already
        /// folds for C1 and C2, give the clicks. When Java counted presses of the center sensor, that count replaces
        /// the C1 and C2 edges, so releasing C1 and pressing C2 between two reads stays two clicks of C; a frame
        /// without the count keeps the folded edges. A control was on during the frame when it is held or had an edge,
        /// and off when it is released now or had an edge, because a rising edge follows a released moment.
        /// </summary>
        /// <param name="frame">The frame of <see cref="AndroidControllerFrame.FrameLength"/> values.</param>
        /// <returns>True when the frame was applied; false when it is missing or has another length.</returns>
        public bool ApplyFrame(long[]? frame)
        {
            if (frame is null || frame.Length != AndroidControllerFrame.FrameLength)
            {
                return false;
            }
            var heldTouch = frame[AndroidControllerFrame.HeldTouchIndex];
            var touchEdges = frame[AndroidControllerFrame.TouchEdgesIndex];
            for (var i = 0; i < AndroidControllerFrame.RawTouchCount; i++)
            {
                var held = (heldTouch & (1L << i)) != 0;
                var edge = (touchEdges & (1L << i)) != 0;
                ApplyControl(_touchStates, _touchHadOn, _touchHadOff, i, held, edge);
                _touchClicks[i] = edge ? 1 : 0;
            }
            var centerClicks = AndroidControllerFrame.CenterClicks(frame);
            if (centerClicks > 0)
            {
                _touchClicks[AndroidControllerFrame.RawC1Index] = centerClicks;
                _touchClicks[AndroidControllerFrame.RawC2Index] = 0;
            }
            ClearUnusedTouchSlot();

            var heldButtons = frame[AndroidControllerFrame.HeldButtonsIndex];
            var buttonEdges = frame[AndroidControllerFrame.ButtonEdgesIndex];
            for (var i = 0; i < AndroidControllerFrame.ButtonStateCount; i++)
            {
                var bit = ButtonBit(i);
                var held = bit >= 0 && (heldButtons & (1L << bit)) != 0;
                var edge = bit >= 0 && (buttonEdges & (1L << bit)) != 0;
                ApplyControl(_buttonStates, _buttonHadOn, _buttonHadOff, i, held, edge);
                // Java derives its edges from the state it tracked itself, so every edge follows a release it saw.
                _buttonPressedAfterRelease[i] = edge;
                if (i < AndroidControllerFrame.ButtonClickCount)
                {
                    _buttonClicks[i] = edge ? 1 : 0;
                    _buttonClicksAfterRelease[i] = edge ? 1 : 0;
                }
            }
            return true;
        }

        /// <summary>Starts a frame built from individual input reports, see <see cref="Observe"/>.</summary>
        public void BeginObservations()
        {
            Array.Clear(_touchClicks, 0, _touchClicks.Length);
            Array.Clear(_buttonClicks, 0, _buttonClicks.Length);
            Array.Clear(_touchHadOn, 0, _touchHadOn.Length);
            Array.Clear(_touchHadOff, 0, _touchHadOff.Length);
            Array.Clear(_buttonHadOn, 0, _buttonHadOn.Length);
            Array.Clear(_buttonHadOff, 0, _buttonHadOff.Length);
            Array.Clear(_buttonPressedAfterRelease, 0, _buttonPressedAfterRelease.Length);
            Array.Clear(_buttonClicksAfterRelease, 0, _buttonClicksAfterRelease.Length);
            _observed = false;
        }

        /// <summary>
        /// Applies one decoded input report in arrival order. Every rising edge counts as a click. C1 and C2 form the
        /// game's single center sensor: each report in which C1 or C2 becomes held while neither was held counts one
        /// click of C, recorded in the C1 slot, so sliding from C1 to C2 stays one press while releasing C1 and then
        /// pressing C2 counts twice.
        /// </summary>
        /// <param name="touch">The physical touch states, at least <see cref="AndroidControllerFrame.RawTouchCount"/> entries.</param>
        /// <param name="buttons">The button states, at least <see cref="AndroidControllerFrame.ButtonStateCount"/> entries.</param>
        /// <exception cref="ArgumentException">A span is too short.</exception>
        public void Observe(ReadOnlySpan<bool> touch, ReadOnlySpan<bool> buttons)
        {
            Observe(touch, buttons, true);
        }

        /// <summary>
        /// Applies one decoded input report in arrival order, see <see cref="Observe(ReadOnlySpan{bool}, ReadOnlySpan{bool})"/>.
        /// Without counted edges the report only seeds the held state, as after lost reports, where a control that is
        /// held now may have been pressed long before: it is held and was on during the frame, but never clicked.
        /// </summary>
        /// <param name="touch">The physical touch states, at least <see cref="AndroidControllerFrame.RawTouchCount"/> entries.</param>
        /// <param name="buttons">The button states, at least <see cref="AndroidControllerFrame.ButtonStateCount"/> entries.</param>
        /// <param name="countEdges">Whether rising edges count as clicks.</param>
        /// <exception cref="ArgumentException">A span is too short.</exception>
        public void Observe(ReadOnlySpan<bool> touch, ReadOnlySpan<bool> buttons, bool countEdges)
        {
            if (touch.Length < AndroidControllerFrame.RawTouchCount || buttons.Length < AndroidControllerFrame.ButtonStateCount)
            {
                throw new ArgumentException("An observation must hold every touch sensor and button.");
            }
            _observed = true;
            var c1 = AndroidControllerFrame.RawC1Index;
            var c2 = AndroidControllerFrame.RawC2Index;
            var previousC = _touchStates[c1] || _touchStates[c2];
            if (countEdges && !previousC && (touch[c1] || touch[c2]))
            {
                _touchClicks[c1]++;
            }
            for (var i = 0; i < AndroidControllerFrame.RawTouchCount; i++)
            {
                if (countEdges && i != c1 && i != c2 && touch[i] && !_touchStates[i])
                {
                    _touchClicks[i]++;
                }
                ObserveControl(_touchStates, _touchHadOn, _touchHadOff, i, touch[i]);
            }
            for (var i = 0; i < AndroidControllerFrame.ButtonStateCount; i++)
            {
                if (countEdges && i < AndroidControllerFrame.ButtonClickCount && buttons[i] && !_buttonStates[i])
                {
                    _buttonClicks[i]++;
                }
                if (countEdges && buttons[i] && !_buttonStates[i] && _buttonReleaseSeen[i])
                {
                    _buttonPressedAfterRelease[i] = true;
                    if (i < AndroidControllerFrame.ButtonClickCount)
                    {
                        _buttonClicksAfterRelease[i]++;
                    }
                }
                if (!buttons[i])
                {
                    _buttonReleaseSeen[i] = true;
                }
                ObserveControl(_buttonStates, _buttonHadOn, _buttonHadOff, i, buttons[i]);
            }
        }

        /// <summary>Saturates the center (C) click count of the frame, as a controller's byte-sized press counter does.</summary>
        /// <param name="max">The largest count published.</param>
        public void LimitCenterClicks(int max)
        {
            var c1 = AndroidControllerFrame.RawC1Index;
            _touchClicks[c1] = Math.Min(_touchClicks[c1], max);
        }


        /// <summary>
        /// Finishes a frame built from input reports. Without any report the held state continues unchanged.
        /// </summary>
        public void EndObservations()
        {
            if (!_observed)
            {
                for (var i = 0; i < _touchStates.Length; i++)
                {
                    _touchHadOn[i] = _touchStates[i];
                    _touchHadOff[i] = !_touchStates[i];
                }
                for (var i = 0; i < _buttonStates.Length; i++)
                {
                    _buttonHadOn[i] = _buttonStates[i];
                    _buttonHadOff[i] = !_buttonStates[i];
                }
            }
            ClearUnusedTouchSlot();
        }

        /// <summary>Copies the touch snapshot of this frame.</summary>
        /// <param name="states">Receives the held states, at least <see cref="AndroidControllerFrame.TransportSlotCount"/> entries.</param>
        /// <param name="hadOn">Receives whether each slot was on during the frame.</param>
        /// <param name="hadOff">Receives whether each slot was off during the frame.</param>
        public void CopyTouch(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            _touchStates.AsSpan().CopyTo(states);
            _touchHadOn.AsSpan().CopyTo(hadOn);
            _touchHadOff.AsSpan().CopyTo(hadOff);
        }

        /// <summary>Copies the button snapshot of this frame.</summary>
        /// <param name="states">Receives the held states, at least <see cref="AndroidControllerFrame.ButtonStateCount"/> entries.</param>
        /// <param name="hadOn">Receives whether each button was on during the frame.</param>
        /// <param name="hadOff">Receives whether each button was off during the frame.</param>
        public void CopyButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            _buttonStates.AsSpan().CopyTo(states);
            _buttonHadOn.AsSpan().CopyTo(hadOn);
            _buttonHadOff.AsSpan().CopyTo(hadOff);
        }

        /// <summary>Returns the Java button bit of a game button index.</summary>
        /// <param name="index">The button index.</param>
        /// <returns>The bit, or -1 for a button the controller does not report.</returns>
        private static int ButtonBit(int index)
        {
            if (index < AndroidControllerFrame.RingButtonBits)
            {
                return index;
            }
            return index == AndroidControllerFrame.P1ButtonIndex ? AndroidControllerFrame.P1Bit : -1;
        }

        /// <summary>Applies the held state and edge of one control from a Java frame.</summary>
        /// <param name="states">The held states.</param>
        /// <param name="hadOn">The observed-on flags.</param>
        /// <param name="hadOff">The observed-off flags.</param>
        /// <param name="index">The control index.</param>
        /// <param name="held">Whether the control is held now.</param>
        /// <param name="edge">Whether the control was pressed since the previous frame.</param>
        private static void ApplyControl(bool[] states, bool[] hadOn, bool[] hadOff, int index, bool held, bool edge)
        {
            states[index] = held;
            hadOn[index] = held || edge;
            hadOff[index] = !held || edge;
        }

        /// <summary>Applies one observed state of one control.</summary>
        /// <param name="states">The held states.</param>
        /// <param name="hadOn">The observed-on flags.</param>
        /// <param name="hadOff">The observed-off flags.</param>
        /// <param name="index">The control index.</param>
        /// <param name="on">Whether the control is on in the observation.</param>
        private static void ObserveControl(bool[] states, bool[] hadOn, bool[] hadOff, int index, bool on)
        {
            states[index] = on;
            if (on)
            {
                hadOn[index] = true;
            }
            else
            {
                hadOff[index] = true;
            }
        }

        /// <summary>Keeps the unused 35th touch slot released.</summary>
        private void ClearUnusedTouchSlot()
        {
            var last = AndroidControllerFrame.TransportSlotCount - 1;
            _touchStates[last] = false;
            _touchHadOn[last] = false;
            _touchHadOff[last] = true;
        }
    }
}
