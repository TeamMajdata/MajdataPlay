#nullable enable
using System;
using System.Collections.Generic;
using MajdataPlay.IO.AndroidController;

namespace MajdataPlay.IO
{
    /// <summary>
    /// The button ring view of an <see cref="AndroidUsbControllerDevice"/>: 12 button slots with the eight ring buttons
    /// and the P1 switch at index 9. Reads are non-consuming copies of the owner's frame; the owner polls once per frame.
    /// </summary>
    internal sealed class AndroidUsbButtonRingDevice : IButtonRingDevice
    {
        /// <summary>The controller session that publishes the frame.</summary>
        private readonly AndroidUsbControllerDevice _owner;

        /// <summary>Creates the view.</summary>
        /// <param name="owner">The controller session that publishes the frame.</param>
        internal AndroidUsbButtonRingDevice(AndroidUsbControllerDevice owner)
        {
            _owner = owner;
        }

        /// <summary>Gets whether the controller reports a live button stream.</summary>
        public bool IsConnected => _owner.IsButtonConnected;

        /// <summary>Gets the A1 to A8 click counts of the current frame, including presses released before it.</summary>
        public ReadOnlySpan<int> ButtonClicks => _owner.Input.ButtonClicks;

        /// <summary>
        /// Gets whether the current frame holds the final presses of a binding that ended before Unity polled it, which
        /// count once although the ring reports disconnected.
        /// </summary>
        public bool HoldsFinalPresses => _owner.HoldsFinalPresses;

        /// <summary>Does nothing: <see cref="GameDeviceManager"/> ticks the owner once for all of its views.</summary>
        public void OnPreUpdate()
        {
        }

        /// <summary>Copies the 12-button frame snapshot without consuming its latched edges.</summary>
        /// <param name="states">Receives the held states, at least 12 entries.</param>
        /// <param name="hadOn">Receives whether each button was on during the frame.</param>
        /// <param name="hadOff">Receives whether each button was off during the frame.</param>
        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            _owner.Input.CopyButtons(states, hadOn, hadOff);
        }

        /// <summary>
        /// Reports every press and release as undated: the owner polls the controller once per game frame and the
        /// frame carries no capture times, so the game judges these presses at the frame time.
        /// </summary>
        /// <param name="pressTicks">Receives zero for each of the 12 buttons.</param>
        /// <param name="releaseTicks">Receives zero for each of the 12 buttons.</param>
        /// <exception cref="ArgumentOutOfRangeException">A span has fewer than 12 entries.</exception>
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            pressTicks[..AndroidControllerFrame.ButtonStateCount].Clear();
            releaseTicks[..AndroidControllerFrame.ButtonStateCount].Clear();
        }

        /// <summary>
        /// Merges the controller clicks of one button in this frame into the game's clicks of that button, which
        /// already hold the pointer clicks: the button keeps the larger count, so a press seen by both counts once.
        /// </summary>
        /// <param name="index">The button index, 0 to 7.</param>
        /// <param name="hasEdgeClick">
        /// Whether <paramref name="clicks"/> also holds the undated click derived from this ring's press edge, which
        /// the controller's own count replaces.
        /// </param>
        /// <param name="afterReleaseOnly">
        /// Whether only the presses that followed a release the controller saw count, as when the handover gate opened
        /// the button in this frame and a press seen first continued one held across the handover.
        /// </param>
        /// <param name="clicks">The button's gameplay clicks of the frame.</param>
        /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is not one of A1 to A8.</exception>
        public void MergeClicks(int index, bool hasEdgeClick, bool afterReleaseOnly, List<long> clicks)
        {
            var controllerClicks = afterReleaseOnly ? _owner.Input.ButtonClicksAfterRelease[index] : ButtonClicks[index];
            AndroidControllerFrame.MergeClicks(controllerClicks, hasEdgeClick, clicks);
        }

        /// <summary>
        /// Returns whether a button was pressed in the current frame after the controller had seen it released, by a
        /// report or a confirmed neutral state, unlike a press it saw first, such as one held while it connected.
        /// </summary>
        /// <param name="index">The button index, 0 to 11.</param>
        /// <returns>True for such a press; false for an index outside the ring.</returns>
        public bool IsPressedAfterRelease(int index)
        {
            var pressed = _owner.Input.ButtonPressedAfterRelease;
            return index >= 0 && index < pressed.Length && pressed[index];
        }

        /// <summary>Reads the held state of the latest controller frame.</summary>
        /// <param name="index">The button index, 0 to 11.</param>
        /// <returns>True when the button is held; false for an index outside the ring.</returns>
        public bool IsButtonCurrentlyOn(int index)
        {
            var states = _owner.Input.ButtonStates;
            return index >= 0 && index < AndroidControllerFrame.ButtonStateCount && states[index];
        }
    }
}
