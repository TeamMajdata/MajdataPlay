#nullable enable
using System;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Merges Android USB controller input with the pointer input of a game frame.
    /// The class has no Unity or JNI dependency so that regression tests can run it directly.
    /// </summary>
    internal static class AndroidControllerFrame
    {
        /// <summary>The number of values in one controller input frame read from Java.</summary>
        public const int FrameLength = 5;
        /// <summary>The number of physical touch sensors, with C1 and C2 reported separately.</summary>
        public const int RawTouchCount = 34;
        /// <summary>The number of game sensors after C1 and C2 are folded into C.</summary>
        public const int LogicalSensorCount = 33;
        /// <summary>The number of button states, including the auxiliary buttons.</summary>
        public const int ButtonStateCount = 12;
        /// <summary>The number of buttons with click-count slots (A1 to A8).</summary>
        public const int ButtonClickCount = 8;
        /// <summary>The number of transport slots a pointer device copies per read.</summary>
        public const int TransportSlotCount = 35;

        /// <summary>The physical index of sensor C1.</summary>
        private const int RawC1Index = 16;
        /// <summary>The physical index of sensor C2.</summary>
        private const int RawC2Index = 17;
        /// <summary>The ring-button bit count in the controller button mask.</summary>
        private const int RingButtonBits = 8;
        /// <summary>The controller button bit of the auxiliary P1 switch.</summary>
        private const long P1Bit = 0x100;
        /// <summary>The status flag that maps P1 to A4 instead of the P1 button.</summary>
        private const long P1ToA4Flag = 8;
        /// <summary>The button index of P1.</summary>
        private const int P1ButtonIndex = 9;
        /// <summary>The button index of A4.</summary>
        private const int A4ButtonIndex = 3;

        /// <summary>One pointer device read by <see cref="ReadPointerFrame"/>, such as the phone screen or the mouse.</summary>
        public interface IPointerSource
        {
            /// <summary>Gets the physical touch click counts of this frame, <see cref="RawTouchCount"/> entries.</summary>
            ReadOnlySpan<int> SensorClicks { get; }
            /// <summary>Gets the A1 to A8 click counts of this frame, <see cref="ButtonClickCount"/> entries.</summary>
            ReadOnlySpan<int> ButtonClicks { get; }

            /// <summary>Copies the touch snapshot of this frame without consuming its edges.</summary>
            /// <param name="states">Receives the held states, <see cref="TransportSlotCount"/> entries.</param>
            /// <param name="hadOn">Receives whether each slot was on during the frame.</param>
            /// <param name="hadOff">Receives whether each slot was off during the frame.</param>
            void ReadTouch(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff);

            /// <summary>Copies the button snapshot of this frame without consuming its edges.</summary>
            /// <param name="states">Receives the held states, at least <see cref="ButtonStateCount"/> entries.</param>
            /// <param name="hadOn">Receives whether each button was on during the frame.</param>
            /// <param name="hadOff">Receives whether each button was off during the frame.</param>
            void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff);
        }

        /// <summary>The USB controller input read by <see cref="ReadPointerFrame"/>.</summary>
        public interface IControllerSource
        {
            /// <summary>Polls the controller once and ORs its frame into cleared spans, as <see cref="Merge"/> does.</summary>
            /// <param name="touch">The physical touch states, <see cref="RawTouchCount"/> entries.</param>
            /// <param name="buttons">The button states, <see cref="ButtonStateCount"/> entries.</param>
            /// <param name="touchClicks">The physical touch click counts, <see cref="RawTouchCount"/> entries.</param>
            /// <param name="buttonClicks">The button click counts, <see cref="ButtonClickCount"/> entries.</param>
            void Poll(Span<bool> touch, Span<bool> buttons, Span<int> touchClicks, Span<int> buttonClicks);
        }

        /// <summary>
        /// Reads one game frame of phone, mouse and controller input: the controller frame is polled once, each touch
        /// or button is on when any source holds or pulsed it, and click counts take, per physical index, the larger of
        /// the pointer sum and the controller clicks.
        /// </summary>
        /// <param name="screen">The phone screen source.</param>
        /// <param name="mouse">The mouse source.</param>
        /// <param name="controller">The USB controller source.</param>
        /// <param name="touchStates">Receives the physical touch states to queue, <see cref="RawTouchCount"/> entries.</param>
        /// <param name="buttonStates">Receives the button states to queue, <see cref="ButtonStateCount"/> entries.</param>
        /// <param name="buttonClickTarget">The frame button click counts to add to, <see cref="ButtonClickCount"/> entries.</param>
        /// <param name="sensorClickTarget">The frame sensor click counts to add to, <see cref="LogicalSensorCount"/> entries.</param>
        public static void ReadPointerFrame(IPointerSource screen, IPointerSource mouse, IControllerSource controller,
                                            Span<bool> touchStates, Span<bool> buttonStates,
                                            Span<int> buttonClickTarget, Span<int> sensorClickTarget)
        {
            Span<bool> controllerTouch = stackalloc bool[RawTouchCount];
            Span<bool> controllerButtons = stackalloc bool[ButtonStateCount];
            Span<int> controllerTouchClicks = stackalloc int[RawTouchCount];
            Span<int> controllerButtonClicks = stackalloc int[ButtonClickCount];
            controllerTouch.Clear();
            controllerButtons.Clear();
            controllerTouchClicks.Clear();
            controllerButtonClicks.Clear();
            controller.Poll(controllerTouch, controllerButtons, controllerTouchClicks, controllerButtonClicks);

            Span<bool> screenStates = stackalloc bool[TransportSlotCount];
            Span<bool> mouseStates = stackalloc bool[TransportSlotCount];
            Span<bool> hadOn = stackalloc bool[TransportSlotCount];
            Span<bool> hadOff = stackalloc bool[TransportSlotCount];
            screenStates.Clear();
            mouseStates.Clear();
            hadOn.Clear();
            hadOff.Clear();
            // hadOn is shared: fold the screen's pulses in before the mouse read overwrites it.
            screen.ReadTouch(screenStates, hadOn, hadOff);
            for (var i = 0; i < RawTouchCount; i++)
            {
                screenStates[i] |= hadOn[i];
            }
            mouse.ReadTouch(mouseStates, hadOn, hadOff);
            OrStates(screenStates.Slice(0, RawTouchCount), controllerTouch);
            for (var i = 0; i < RawTouchCount; i++)
            {
                touchStates[i] = screenStates[i] || mouseStates[i] || hadOn[i];
            }

            screen.ReadButtons(screenStates, hadOn, hadOff);
            for (var i = 0; i < ButtonStateCount; i++)
            {
                screenStates[i] |= hadOn[i];
            }
            mouse.ReadButtons(mouseStates, hadOn, hadOff);
            OrStates(screenStates.Slice(0, ButtonStateCount), controllerButtons);
            for (var i = 0; i < ButtonStateCount; i++)
            {
                buttonStates[i] = screenStates[i] || mouseStates[i] || hadOn[i];
            }

            // Per physical index: max(phone + mouse, controller). C1/C2 fold into the 33 game sensors.
            AccumulateButtonClicks(screen.ButtonClicks, mouse.ButtonClicks, controllerButtonClicks, buttonClickTarget);
            AccumulateSensorClicks(screen.SensorClicks, mouse.SensorClicks, controllerTouchClicks, sensorClickTarget);
        }

        /// <summary>
        /// Merges one controller input frame into controller input spans.
        /// The frame holds, in order: held-or-pulsed buttons, held-or-pulsed touch, button rising edges,
        /// touch rising edges, and status flags.
        /// </summary>
        /// <param name="frame">The controller frame; ignored unless it has exactly <see cref="FrameLength"/> values.</param>
        /// <param name="touch">The physical touch states to OR into, at least <see cref="RawTouchCount"/> entries.</param>
        /// <param name="buttons">The button states to OR into, at least <see cref="ButtonStateCount"/> entries.</param>
        /// <param name="touchClicks">The physical touch click counts, at least <see cref="RawTouchCount"/> entries.</param>
        /// <param name="buttonClicks">The button click counts, at least <see cref="ButtonClickCount"/> entries.</param>
        public static void Merge(long[]? frame, Span<bool> touch, Span<bool> buttons,
                                 Span<int> touchClicks, Span<int> buttonClicks)
        {
            if (frame is null || frame.Length != FrameLength)
            {
                return;
            }
            for (var i = 0; i < RingButtonBits; i++)
            {
                buttons[i] |= (frame[0] & (1L << i)) != 0;
                if ((frame[2] & (1L << i)) != 0)
                {
                    buttonClicks[i] = Math.Max(1, buttonClicks[i]);
                }
            }
            for (var i = 0; i < RawTouchCount; i++)
            {
                touch[i] |= (frame[1] & (1L << i)) != 0;
                if ((frame[3] & (1L << i)) != 0)
                {
                    touchClicks[i] = Math.Max(1, touchClicks[i]);
                }
            }
            // Separate auxiliary switch. Keep the P1 button by default; A4 is optional.
            var p1Target = (frame[4] & P1ToA4Flag) != 0 ? A4ButtonIndex : P1ButtonIndex;
            buttons[p1Target] |= (frame[0] & P1Bit) != 0;
            if (p1Target == A4ButtonIndex && (frame[2] & P1Bit) != 0)
            {
                buttonClicks[A4ButtonIndex] = Math.Max(1, buttonClicks[A4ButtonIndex]);
            }
        }

        /// <summary>
        /// ORs controller states into pointer states so that one source never releases a zone the other still holds.
        /// </summary>
        /// <param name="states">The pointer states to update in place.</param>
        /// <param name="controllerStates">The controller states; entries beyond its length count as released.</param>
        public static void OrStates(Span<bool> states, ReadOnlySpan<bool> controllerStates)
        {
            var count = Math.Min(states.Length, controllerStates.Length);
            for (var i = 0; i < count; i++)
            {
                states[i] |= controllerStates[i];
            }
        }

        /// <summary>
        /// Adds the clicks of this frame for buttons A1 to A8.
        /// Each button takes the larger of the pointer clicks and the controller clicks.
        /// </summary>
        /// <param name="screenClicks">The screen touch click counts.</param>
        /// <param name="mouseClicks">The mouse click counts.</param>
        /// <param name="controllerClicks">The controller click counts; may be empty.</param>
        /// <param name="target">The frame button click counts to add to, <see cref="ButtonClickCount"/> entries.</param>
        public static void AccumulateButtonClicks(ReadOnlySpan<int> screenClicks, ReadOnlySpan<int> mouseClicks,
                                                  ReadOnlySpan<int> controllerClicks, Span<int> target)
        {
            for (var i = 0; i < ButtonClickCount; i++)
            {
                target[i] += CombineClicks(screenClicks, mouseClicks, controllerClicks, i);
            }
        }

        /// <summary>
        /// Adds the clicks of this frame for the game sensors.
        /// Each physical sensor takes the larger of the pointer clicks and the controller clicks; C1 and C2 fold into
        /// C by maximum, and the physical sensors after C2 shift down by one.
        /// </summary>
        /// <param name="screenClicks">The physical screen touch click counts, <see cref="RawTouchCount"/> entries.</param>
        /// <param name="mouseClicks">The physical mouse click counts, <see cref="RawTouchCount"/> entries.</param>
        /// <param name="controllerClicks">The physical controller click counts; may be empty.</param>
        /// <param name="target">The frame sensor click counts to add to, <see cref="LogicalSensorCount"/> entries.</param>
        public static void AccumulateSensorClicks(ReadOnlySpan<int> screenClicks, ReadOnlySpan<int> mouseClicks,
                                                  ReadOnlySpan<int> controllerClicks, Span<int> target)
        {
            for (var i = 0; i < RawTouchCount; i++)
            {
                var clicked = CombineClicks(screenClicks, mouseClicks, controllerClicks, i);
                if (i == RawC1Index)
                {
                    clicked = Math.Max(clicked, CombineClicks(screenClicks, mouseClicks, controllerClicks, RawC2Index));
                    target[RawC1Index] += clicked;
                    i++;
                }
                else
                {
                    target[i < RawC1Index ? i : i - 1] += clicked;
                }
            }
        }

        /// <summary>Combines the pointer and controller clicks of one index.</summary>
        /// <param name="screenClicks">The screen touch click counts.</param>
        /// <param name="mouseClicks">The mouse click counts.</param>
        /// <param name="controllerClicks">The controller click counts; may be empty.</param>
        /// <param name="index">The index to combine.</param>
        /// <returns>The larger of the summed pointer clicks and the controller clicks.</returns>
        private static int CombineClicks(ReadOnlySpan<int> screenClicks, ReadOnlySpan<int> mouseClicks,
                                         ReadOnlySpan<int> controllerClicks, int index)
        {
            var pointer = screenClicks[index] + mouseClicks[index];
            var controller = index < controllerClicks.Length ? controllerClicks[index] : 0;
            return Math.Max(pointer, controller);
        }
    }
}
