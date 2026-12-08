#nullable enable
using System;
using System.Collections.Generic;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Describes the Android USB controller input frame read from Java and merges controller click counts with the
    /// pointer clicks of a game frame. The class has no Unity or JNI dependency so that regression tests can run it
    /// directly.
    /// </summary>
    internal static class AndroidControllerFrame
    {
        /// <summary>The number of values in one controller input frame read from Java.</summary>
        public const int FrameLength = 7;
        /// <summary>The frame index of the button rising edges latched since the previous read.</summary>
        public const int ButtonEdgesIndex = 2;
        /// <summary>The frame index of the physical touch rising edges latched since the previous read.</summary>
        public const int TouchEdgesIndex = 3;
        /// <summary>The frame index of the connection status flags.</summary>
        public const int StatusIndex = 4;
        /// <summary>The frame index of the buttons held when the frame was read, without pulses.</summary>
        public const int HeldButtonsIndex = 5;
        /// <summary>The frame index of the physical touch held when the frame was read, without pulses.</summary>
        public const int HeldTouchIndex = 6;
        /// <summary>The status flag of a live touch stream.</summary>
        public const long TouchConnectedFlag = 1;
        /// <summary>The status flag of a live button stream.</summary>
        public const long ButtonConnectedFlag = 2;
        /// <summary>
        /// The status-word bit at which Java reports the presses of the center sensor (C1 or C2 becoming held while
        /// neither was held) since the previous read.
        /// </summary>
        public const int CenterClicksShift = 24;
        /// <summary>The mask of the center press count after shifting by <see cref="CenterClicksShift"/>.</summary>
        public const long CenterClicksMask = 0xFF;

        /// <summary>The number of physical touch sensors, with C1 and C2 reported separately.</summary>
        public const int RawTouchCount = 34;
        /// <summary>The number of game sensors after C1 and C2 are folded into C.</summary>
        public const int LogicalSensorCount = 33;
        /// <summary>The number of button states, including the auxiliary buttons.</summary>
        public const int ButtonStateCount = 12;
        /// <summary>The number of buttons with click-count slots (A1 to A8).</summary>
        public const int ButtonClickCount = 8;
        /// <summary>The number of transport slots a touch panel copies per read; the last slot is unused.</summary>
        public const int TransportSlotCount = 35;
        /// <summary>The physical index of sensor C1.</summary>
        public const int RawC1Index = 16;
        /// <summary>The physical index of sensor C2.</summary>
        public const int RawC2Index = 17;
        /// <summary>The ring-button bit count in the controller button mask.</summary>
        public const int RingButtonBits = 8;
        /// <summary>The controller button bit of the auxiliary P1 switch.</summary>
        public const int P1Bit = 8;
        /// <summary>The button index of P1.</summary>
        public const int P1ButtonIndex = 9;

        /// <summary>
        /// Returns the presses of the center sensor Java counted since the previous read. The edge words latch C1 and
        /// C2 once each, so releasing C1 and pressing C2 between two reads needs this count to stay two presses.
        /// </summary>
        /// <param name="frame">The frame of <see cref="FrameLength"/> values.</param>
        /// <returns>The center press count; zero when Java reported none, as in frames without the count.</returns>
        public static int CenterClicks(long[] frame)
        {
            return (int)((frame[StatusIndex] >> CenterClicksShift) & CenterClicksMask);
        }

        /// <summary>
        /// Returns the controller clicks of one game sensor. C1 and C2 fold into C by maximum, because each controller
        /// source already counts a press of the center zone once (Java folds the edges of its frames; HID reports count
        /// C in the C1 slot); the physical sensors after C2 shift down by one.
        /// </summary>
        /// <param name="controllerClicks">
        /// The physical controller click counts, at least <see cref="RawTouchCount"/> entries.
        /// </param>
        /// <param name="logicalIndex">The game sensor index, 0 to <see cref="LogicalSensorCount"/> - 1.</param>
        /// <returns>The controller clicks of the game sensor.</returns>
        /// <exception cref="ArgumentException"><paramref name="controllerClicks"/> is too short.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="logicalIndex"/> is not a game sensor.
        /// </exception>
        public static int LogicalSensorClicks(ReadOnlySpan<int> controllerClicks, int logicalIndex)
        {
            if (controllerClicks.Length < RawTouchCount)
            {
                throw new ArgumentException("Sensor click spans must hold every sensor.", nameof(controllerClicks));
            }
            if (logicalIndex < 0 || logicalIndex >= LogicalSensorCount)
            {
                throw new ArgumentOutOfRangeException(nameof(logicalIndex));
            }
            if (logicalIndex == RawC1Index)
            {
                return Math.Max(controllerClicks[RawC1Index], controllerClicks[RawC2Index]);
            }
            return controllerClicks[logicalIndex < RawC2Index ? logicalIndex : logicalIndex + 1];
        }

        /// <summary>
        /// Merges the controller clicks of one game zone into the zone's gameplay clicks of this frame, which hold the
        /// pointer clicks in time order with undated (zero) clicks last. The zone keeps the larger of the two counts,
        /// so a press seen by both a pointer and the controller counts once. Dated pointer clicks stay; the controller
        /// is polled once per frame without capture times, so the clicks it adds are undated and the game judges them
        /// at the frame time.
        /// </summary>
        /// <param name="controllerClicks">The controller clicks of the zone.</param>
        /// <param name="hasEdgeClick">
        /// Whether <paramref name="clicks"/> also holds one undated click that the stock input path derived from the
        /// controller's own press edge; the controller's count replaces it.
        /// </param>
        /// <param name="clicks">The zone's gameplay clicks of the frame.</param>
        public static void MergeClicks(int controllerClicks, bool hasEdgeClick, List<long> clicks)
        {
            if (hasEdgeClick)
            {
                var edgeClick = clicks.LastIndexOf(0);
                if (edgeClick >= 0)
                {
                    clicks.RemoveAt(edgeClick);
                }
            }
            while (clicks.Count < controllerClicks)
            {
                clicks.Add(0);
            }
        }
    }
}
