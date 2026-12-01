#nullable enable
using System;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Describes the Android USB controller input frame read from Java and merges controller click counts with the
    /// pointer click counts of a game frame. The class has no Unity or JNI dependency so that regression tests can run
    /// it directly.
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
        /// Merges controller button clicks into the pointer clicks of this frame: each of A1 to A8 takes the larger of
        /// the two, so a press seen by both a pointer and the controller counts once.
        /// </summary>
        /// <param name="controllerClicks">The controller click counts, at least <see cref="ButtonClickCount"/> entries.</param>
        /// <param name="target">The frame button click counts holding the pointer clicks, <see cref="ButtonClickCount"/> entries.</param>
        /// <exception cref="ArgumentException">A span is shorter than <see cref="ButtonClickCount"/>.</exception>
        public static void MergeButtonClicks(ReadOnlySpan<int> controllerClicks, Span<int> target)
        {
            if (controllerClicks.Length < ButtonClickCount || target.Length < ButtonClickCount)
            {
                throw new ArgumentException("Button click spans must hold A1 to A8.");
            }
            for (var i = 0; i < ButtonClickCount; i++)
            {
                target[i] = Math.Max(target[i], controllerClicks[i]);
            }
        }

        /// <summary>
        /// Merges physical controller touch clicks into the logical sensor clicks of this frame. C1 and C2 fold into C
        /// by maximum, because each controller source already counts a press of the center zone once (Java folds the
        /// edges of its frames; HID reports count C in the C1 slot); the physical sensors after C2 shift down by one.
        /// Each game sensor then takes the larger of its pointer clicks and its controller clicks.
        /// </summary>
        /// <param name="controllerClicks">The physical controller click counts, at least <see cref="RawTouchCount"/> entries.</param>
        /// <param name="target">The logical sensor click counts holding the pointer clicks, <see cref="LogicalSensorCount"/> entries.</param>
        /// <exception cref="ArgumentException">A span is too short.</exception>
        public static void MergeSensorClicks(ReadOnlySpan<int> controllerClicks, Span<int> target)
        {
            if (controllerClicks.Length < RawTouchCount || target.Length < LogicalSensorCount)
            {
                throw new ArgumentException("Sensor click spans must hold every sensor.");
            }
            for (var i = 0; i < RawTouchCount; i++)
            {
                if (i == RawC2Index)
                {
                    continue;
                }
                var clicks = controllerClicks[i];
                if (i == RawC1Index)
                {
                    clicks = Math.Max(clicks, controllerClicks[RawC2Index]);
                }
                var logical = i < RawC2Index ? i : i - 1;
                target[logical] = Math.Max(target[logical], clicks);
            }
        }
    }
}
