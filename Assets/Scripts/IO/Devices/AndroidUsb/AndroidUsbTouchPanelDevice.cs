#nullable enable
using System;
using System.Collections.Generic;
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

        /// <summary>
        /// Reports every press and release as undated: the owner polls the controller once per game frame and the
        /// frame carries no capture times, so the game judges these presses at the frame time.
        /// </summary>
        /// <param name="pressTicks">Receives zero for each of the 35 slots.</param>
        /// <param name="releaseTicks">Receives zero for each of the 35 slots.</param>
        /// <exception cref="ArgumentOutOfRangeException">A span has fewer than 35 entries.</exception>
        public void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            pressTicks[..AndroidControllerFrame.TransportSlotCount].Clear();
            releaseTicks[..AndroidControllerFrame.TransportSlotCount].Clear();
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
        /// Merges the controller clicks of one game sensor in this frame into the game's clicks of that sensor, which
        /// already hold the pointer clicks: the sensor keeps the larger count, so a touch seen by both counts once, and
        /// C takes the larger of C1 and C2.
        /// </summary>
        /// <param name="index">The logical sensor index, 0 to 32.</param>
        /// <param name="clicks">The sensor's gameplay clicks of the frame.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not a game sensor.</exception>
        public void MergeClicks(int index, List<long> clicks)
        {
            var controllerClicks = AndroidControllerFrame.LogicalSensorClicks(SensorClicks, index);
            AndroidControllerFrame.MergeClicks(controllerClicks, false, clicks);
        }
    }
}
