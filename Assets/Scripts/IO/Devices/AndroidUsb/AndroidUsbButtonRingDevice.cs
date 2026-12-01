#nullable enable
using System;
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
        /// Merges the controller clicks of this frame into the game's A1 to A8 click counts, which already hold the
        /// pointer clicks: each button takes the larger of the two, so a press seen by both counts once.
        /// </summary>
        /// <param name="buttonClicks">The eight button click counts of the frame.</param>
        public void MergeClicks(Span<int> buttonClicks)
        {
            AndroidControllerFrame.MergeButtonClicks(ButtonClicks, buttonClicks);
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
