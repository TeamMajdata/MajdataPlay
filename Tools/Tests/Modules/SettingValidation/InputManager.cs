using System;
using System.Collections.Generic;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Publishes synthetic cabinet contacts using the production control states and physical indexes.</summary>
    internal static class InputManager
    {
        /// <summary>Ring boundary assigned during the manager lifecycle.</summary>
        internal static float TouchButtonRingEdge;

        /// <summary>Whether the current value should increase.</summary>
        internal static bool PositivePressed;

        /// <summary>Whether the current value should decrease.</summary>
        internal static bool NegativePressed;

        /// <summary>Buttons held in the next publication.</summary>
        internal static readonly HashSet<ButtonZone> PressedButtons = new();

        /// <summary>Touch areas held in the next publication.</summary>
        internal static readonly HashSet<SensorArea> PressedSensors = new();

        /// <summary>Explicit button completions for simultaneous command tests.</summary>
        internal static readonly HashSet<ButtonZone> CompletedButtons = new();

        /// <summary>Explicit touch completions for simultaneous command tests.</summary>
        internal static readonly HashSet<SensorArea> CompletedSensors = new();

        /// <summary>New button edges, separate from held status to exercise interrupted gestures.</summary>
        internal static readonly HashSet<ButtonZone> PressedThisFrameButtons = new();

        /// <summary>New touch edges.</summary>
        internal static readonly HashSet<SensorArea> PressedThisFrameSensors = new();

        /// <summary>Reusable publisher.</summary>
        private static readonly UiInputFrame.Buffer s_buffer = new();

        /// <summary>Button timers in cabinet order.</summary>
        private static readonly InputControlState[] s_buttons = new InputControlState[UiInputSource.ButtonCount];

        /// <summary>Touch timers in logical sensor order.</summary>
        private static readonly InputControlState[] s_sensors = new InputControlState[UiInputSource.SensorCount];

        /// <summary>Gets the most recent fixture publication.</summary>
        internal static UiInputFrame CurrentUiFrame { get; private set; }

        /// <summary>Advances the real state machines and publishes all contacts once.</summary>
        internal static void BeginFrame()
        {
            var held = 0UL;
            for (var i = 0; i < s_buttons.Length; i++)
            {
                var zone = (ButtonZone)i;
                var down = PressedButtons.Contains(zone);
                Advance(ref s_buttons[i], down, PressedThisFrameButtons.Contains(zone), CompletedButtons.Contains(zone));
                if (down)
                {
                    held |= UiInputSource.From(zone).Bit;
                }
            }
            for (var i = 0; i < s_sensors.Length; i++)
            {
                var area = (SensorArea)i;
                var down = PressedSensors.Contains(area) ||
                    (area == SensorArea.E4 && PositivePressed) ||
                    (area == SensorArea.E6 && NegativePressed);
                Advance(ref s_sensors[i], down, PressedThisFrameSensors.Contains(area), CompletedSensors.Contains(area));
                if (down)
                {
                    held |= UiInputSource.From(area).Bit;
                }
            }
            CurrentUiFrame = s_buffer.Publish(CurrentUiFrame.Frame + 1, 1, s_buttons, s_sensors, s_buffer.Current, held);
        }

        /// <summary>Updates a control, allowing a fixture to force an immediate completion on its press frame.</summary>
        /// <param name="state">The control state to advance.</param>
        /// <param name="down">Current held status.</param>
        /// <param name="pressed">Whether this frame contains a press.</param>
        /// <param name="completed">Whether the fixture also supplies a completed click.</param>
        private static void Advance(ref InputControlState state, bool down, bool pressed, bool completed)
        {
            state.Update(down, pressed, state.IsPressed && !down, MajTimeline.DeltaTime);
            if (completed && !state.ClickCompletedThisFrame)
            {
                object boxed = state;
                var type = typeof(InputControlState);
                type.GetProperty(nameof(InputControlState.ClickCompletedThisFrame))!.SetValue(boxed, true);
                type.GetProperty(nameof(InputControlState.ClickCompletedPressVersion))!.SetValue(boxed, state.PressVersion);
                state = (InputControlState)boxed;
            }
        }

        /// <summary>Clears physical values, held durations and pending pulses between fixtures.</summary>
        internal static void Reset()
        {
            ClearFrame();
            Array.Clear(s_buttons, 0, s_buttons.Length);
            Array.Clear(s_sensors, 0, s_sensors.Length);
            CurrentUiFrame = s_buffer.Publish(0, 1, s_buttons, s_sensors, 0, 0);
        }

        /// <summary>Clears only the next frame's requested contacts.</summary>
        internal static void ClearFrame()
        {
            PositivePressed = false;
            NegativePressed = false;
            PressedButtons.Clear();
            PressedSensors.Clear();
            CompletedButtons.Clear();
            CompletedSensors.Clear();
            PressedThisFrameButtons.Clear();
            PressedThisFrameSensors.Clear();
        }
    }
}
