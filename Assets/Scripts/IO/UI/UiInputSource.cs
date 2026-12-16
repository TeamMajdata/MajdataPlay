using System;
using System.Runtime.CompilerServices;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Identifies one control source of a <see cref="UiActionBinding"/>.</summary>
    internal readonly struct UiInputSource
    {
        /// <summary>Initializes a source that refers to a physical or keyboard button.</summary>
        /// <param name="zone">The button zone.</param>
        private UiInputSource(ButtonZone zone)
        {
            Button = zone;
            Sensor = default;
            IsButton = true;
        }

        /// <summary>Initializes a source that refers to a touch sensor.</summary>
        /// <param name="area">The sensor area.</param>
        private UiInputSource(SensorArea area)
        {
            Button = default;
            Sensor = area;
            IsButton = false;
        }

        /// <summary>Gets whether the source is a button rather than a touch sensor.</summary>
        internal bool IsButton { get; }

        /// <summary>Gets the button zone of a button source.</summary>
        internal ButtonZone Button { get; }

        /// <summary>Gets the sensor area of a sensor source.</summary>
        internal SensorArea Sensor { get; }

        /// <summary>Creates a source for a button.</summary>
        /// <param name="zone">The button zone.</param>
        /// <returns>The button source.</returns>
        internal static UiInputSource From(ButtonZone zone)
        {
            return new UiInputSource(zone);
        }

        /// <summary>Creates a source for a touch sensor.</summary>
        /// <param name="area">The sensor area.</param>
        /// <returns>The sensor source.</returns>
        internal static UiInputSource From(SensorArea area)
        {
            return new UiInputSource(area);
        }

        /// <summary>Checks whether this source refers to the same control as another source.</summary>
        /// <param name="other">The source to compare.</param>
        /// <returns>True when both identify the same button or sensor.</returns>
        internal bool Matches(UiInputSource other)
        {
            return IsButton == other.IsButton && (IsButton ? Button == other.Button : Sensor == other.Sensor);
        }

        /// <summary>Converts a button zone into a binding source.</summary>
        /// <param name="zone">The button zone.</param>
        /// <returns>The button source.</returns>
        public static implicit operator UiInputSource(ButtonZone zone)
        {
            return new UiInputSource(zone);
        }

        /// <summary>Converts a sensor area into a binding source.</summary>
        /// <param name="area">The sensor area.</param>
        /// <returns>The sensor source.</returns>
        public static implicit operator UiInputSource(SensorArea area)
        {
            return new UiInputSource(area);
        }

        /// <summary>Reads the published control state of this source.</summary>
        /// <returns>A copy of the source's control state for the current input frame.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal InputControlState GetControlState()
        {
            return IsButton
                ? InputManager.GetButtonState(Button)
                : InputManager.GetSensorState(Sensor);
        }

        /// <summary>Reads the raw status edges of this source, matching the legacy frame queries.</summary>
        /// <param name="isPressed">Receives whether the source is currently on.</param>
        /// <param name="pressedThisFrame">Receives whether the source changed from off to on this frame.</param>
        /// <param name="releasedThisFrame">Receives whether the source changed from on to off this frame.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void GetRawState(out bool isPressed, out bool pressedThisFrame, out bool releasedThisFrame)
        {
            if (IsButton)
            {
                var current = InputManager.GetButtonStatusInThisFrame(Button);
                var previous = InputManager.GetButtonStatusInPreviousFrame(Button);
                isPressed = current == SwitchStatus.On;
                pressedThisFrame = previous == SwitchStatus.Off && current == SwitchStatus.On;
                releasedThisFrame = previous == SwitchStatus.On && current == SwitchStatus.Off;
                return;
            }

            var sensorCurrent = InputManager.GetSensorStatusInThisFrame(Sensor);
            var sensorPrevious = InputManager.GetSensorStatusInPreviousFrame(Sensor);
            isPressed = sensorCurrent == SwitchStatus.On;
            pressedThisFrame = sensorPrevious == SwitchStatus.Off && sensorCurrent == SwitchStatus.On;
            releasedThisFrame = sensorPrevious == SwitchStatus.On && sensorCurrent == SwitchStatus.Off;
        }
    }
}
