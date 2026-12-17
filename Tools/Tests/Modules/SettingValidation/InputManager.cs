using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.IO
{
    public static class InputManager
    {
        public const float UI_CLICK_ANIMATION_DURATION_SEC = .1f;
        public static float TouchButtonRingEdge;
        public static bool PositivePressed, NegativePressed;
        public static readonly HashSet<ButtonZone> PressedButtons = new();
        public static readonly HashSet<SensorArea> PressedSensors = new();
        public static readonly HashSet<ButtonZone> CompletedButtons = new();
        public static readonly HashSet<SensorArea> CompletedSensors = new();
        public static readonly HashSet<ButtonZone> PressedThisFrameButtons = new();
        public static readonly HashSet<SensorArea> PressedThisFrameSensors = new();
        static readonly Dictionary<ButtonZone, uint> ButtonPressVersions = new();
        static readonly Dictionary<SensorArea, uint> SensorPressVersions = new();

        public static ulong Frame;
        public static uint UiInputGeneration => 1;
        /// <summary>Reuses the production publisher while the harness supplies synthetic control values.</summary>
        private static readonly UiInputFrame.Buffer s_buffer = new();

        /// <summary>Staged button states.</summary>
        private static readonly InputControlState[] s_buttons = new InputControlState[UiInputSource.ButtonCount];

        /// <summary>Staged touch states.</summary>
        private static readonly InputControlState[] s_sensors = new InputControlState[UiInputSource.SensorCount];

        /// <summary>Gets the most recently completed harness publication.</summary>
        internal static UiInputFrame CurrentUiFrame { get; private set; }

        /// <summary>Advances the harness frame and press-version counters before the manager samples one frame.</summary>
        public static void BeginFrame()
        {
            Frame++;
            foreach (var zone in PressedThisFrameButtons)
            {
                ButtonPressVersions[zone] = NextVersion(ButtonPressVersions.TryGetValue(zone, out var version) ? version : 0);
            }
            foreach (var area in PressedThisFrameSensors)
            {
                SensorPressVersions[area] = NextVersion(SensorPressVersions.TryGetValue(area, out var version) ? version : 0);
            }

            var held = 0UL;
            for (var i = 0; i < s_buttons.Length; i++)
            {
                s_buttons[i] = GetButtonState((ButtonZone)i);
                if (s_buttons[i].IsPressed)
                {
                    held |= UiInputSource.From((ButtonZone)i).Bit;
                }
            }
            for (var i = 0; i < s_sensors.Length; i++)
            {
                s_sensors[i] = GetSensorState((SensorArea)i);
                if (s_sensors[i].IsPressed)
                {
                    held |= UiInputSource.From((SensorArea)i).Bit;
                }
            }
            CurrentUiFrame = s_buffer.Publish(Frame, UiInputGeneration, s_buttons, s_sensors, s_buffer.Current, held);
        }

        static uint NextVersion(uint current)
        {
            current++;
            return current == 0 ? 1u : current;
        }

        public static bool CheckSensorStatusInThisFrame(SensorArea area, SwitchStatus status)
        {
            return IsSensorOn(area);
        }

        public static bool CheckButtonStatusInThisFrame(ButtonZone zone, SwitchStatus status)
        {
            return PressedButtons.Contains(zone);
        }

        public static SwitchStatus GetButtonStatusInThisFrame(ButtonZone zone)
        {
            return PressedButtons.Contains(zone) ? SwitchStatus.On : SwitchStatus.Off;
        }

        public static SwitchStatus GetButtonStatusInPreviousFrame(ButtonZone zone)
        {
            return GetButtonStatusInThisFrame(zone);
        }

        public static SwitchStatus GetSensorStatusInThisFrame(SensorArea area)
        {
            return IsSensorOn(area) ? SwitchStatus.On : SwitchStatus.Off;
        }

        public static SwitchStatus GetSensorStatusInPreviousFrame(SensorArea area)
        {
            return GetSensorStatusInThisFrame(area);
        }

        static bool IsSensorOn(SensorArea area)
        {
            return PressedSensors.Contains(area) ||
                (area == SensorArea.E4 && PositivePressed) ||
                (area == SensorArea.E6 && NegativePressed);
        }

        internal static InputControlState GetButtonState(ButtonZone zone)
        {
            return CreateControlState(
                PressedButtons.Contains(zone),
                PressedThisFrameButtons.Contains(zone),
                CompletedButtons.Contains(zone),
                ButtonPressVersions.TryGetValue(zone, out var version) ? version : 0);
        }

        internal static InputControlState GetSensorState(SensorArea area)
        {
            return CreateControlState(
                IsSensorOn(area),
                PressedThisFrameSensors.Contains(area),
                CompletedSensors.Contains(area),
                SensorPressVersions.TryGetValue(area, out var version) ? version : 0);
        }

        static InputControlState CreateControlState(bool isPressed, bool pressedThisFrame, bool clickCompleted, uint pressVersion)
        {
            object state = new InputControlState();
            SetStateProperty(state, nameof(InputControlState.IsPressed), isPressed);
            SetStateProperty(state, nameof(InputControlState.PressedThisFrame), pressedThisFrame);
            SetStateProperty(state, nameof(InputControlState.ClickCompletedThisFrame), clickCompleted);
            SetStateProperty(state, nameof(InputControlState.PressVersion), pressVersion);
            SetStateProperty(state, nameof(InputControlState.ClickCompletedPressVersion), clickCompleted ? pressVersion : 0u);
            return (InputControlState)state;
        }

        static void SetStateProperty(object state, string name, object value)
        {
            var property = typeof(InputControlState).GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            property!.SetValue(state, value);
        }

        public static bool IsButtonClickCompletedInThisFrame(ButtonZone zone) => CompletedButtons.Contains(zone);
        public static bool IsSensorClickCompletedInThisFrame(SensorArea area) => CompletedSensors.Contains(area);
        public static bool IsButtonPressedInThisFrame(ButtonZone zone) => PressedThisFrameButtons.Contains(zone);
        public static bool IsSensorPressedInThisFrame(SensorArea area) => PressedThisFrameSensors.Contains(area);
        public static void ClearFrame()
        {
            PositivePressed = NegativePressed = false;
            PressedButtons.Clear();
            PressedSensors.Clear();
            CompletedButtons.Clear();
            CompletedSensors.Clear();
            PressedThisFrameButtons.Clear();
            PressedThisFrameSensors.Clear();
        }
    }
}
