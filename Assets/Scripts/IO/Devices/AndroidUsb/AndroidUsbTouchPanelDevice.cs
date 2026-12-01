#nullable enable
using System;
using MajdataPlay.IO.AndroidController;

namespace MajdataPlay.IO
{
    /// <summary>
    /// The touch panel view of an <see cref="AndroidUsbControllerDevice"/>: 35 physical slots with C1 and C2 at 16 and 17
    /// and slot 34 always released. The stock input path folds the physical states into the 33 game sensors; this view
    /// owns the controller's logical click projection, so moving from C1 to C2 while C stays held is not another click.
    /// </summary>
    internal sealed class AndroidUsbTouchPanelDevice : ITouchPanelDevice
    {
        /// <summary>The controller session that publishes the frame.</summary>
        private readonly AndroidUsbControllerDevice _owner;

        /// <summary>Creates the view.</summary>
        /// <param name="owner">The controller session that publishes the frame.</param>
        internal AndroidUsbTouchPanelDevice(AndroidUsbControllerDevice owner)
        {
            _owner = owner;
        }

        /// <summary>Gets whether the controller reports a live touch stream.</summary>
        public bool IsConnected => _owner.IsTouchConnected;

        /// <summary>Gets the physical click counts of the current frame, 34 entries, including presses released before it.</summary>
        public ReadOnlySpan<int> SensorClicks => _owner.Input.TouchClicks;

        /// <summary>Does nothing: <see cref="GameDeviceManager"/> ticks the owner once for all of its views.</summary>
        public void OnPreUpdate()
        {
        }

        /// <summary>Copies 35 physical sensor slots, including separate C1/C2, without consuming edges.</summary>
        /// <param name="states">Receives the held states, at least 35 entries.</param>
        /// <param name="hadOn">Receives whether each slot was on during the frame.</param>
        /// <param name="hadOff">Receives whether each slot was off during the frame.</param>
        public void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            _owner.Input.CopyTouch(states, hadOn, hadOff);
        }

        /// <summary>Reads the held state of the latest controller frame.</summary>
        /// <param name="index">The physical sensor index, 0 to 34.</param>
        /// <returns>True when the sensor is held; false for an index outside the panel.</returns>
        public bool IsSensorCurrentlyOn(int index)
        {
            var states = _owner.Input.TouchStates;
            return index >= 0 && index < AndroidControllerFrame.TransportSlotCount && states[index];
        }

        /// <summary>
        /// Merges the controller clicks of this frame into the game's logical sensor clicks, which already hold the
        /// pointer clicks: each game sensor takes the larger of the two, and C takes the larger of C1 and C2.
        /// </summary>
        /// <param name="sensorClicks">The 33 logical sensor click counts of the frame.</param>
        public void MergeClicks(Span<int> sensorClicks)
        {
            AndroidControllerFrame.MergeSensorClicks(SensorClicks, sensorClicks);
        }
    }
}
