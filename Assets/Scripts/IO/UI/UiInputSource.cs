using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Identifies one control source of a <see cref="UiActionBinding"/>.</summary>
    internal readonly struct UiInputSource
    {
        /// <summary>Initializes a source that refers to a physical or keyboard button.</summary>
        /// <param name="zone">The button zone.</param>
        /// <exception cref="ArgumentOutOfRangeException">The source is outside the cabinet layout.</exception>
        private UiInputSource(ButtonZone zone)
        {
            if ((uint)zone >= ButtonCount)
            {
                throw new ArgumentOutOfRangeException(nameof(zone));
            }
            Button = zone;
            Sensor = default;
            IsButton = true;
        }

        /// <summary>Initializes a source that refers to a touch sensor.</summary>
        /// <param name="area">The sensor area.</param>
        /// <exception cref="ArgumentOutOfRangeException">The source is outside the cabinet layout.</exception>
        private UiInputSource(SensorArea area)
        {
            if ((uint)area >= SensorCount)
            {
                throw new ArgumentOutOfRangeException(nameof(area));
            }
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

        /// <summary>Number of cabinet buttons, including service controls.</summary>
        internal const int ButtonCount = 12;

        /// <summary>Number of logical touch areas, with both center halves merged.</summary>
        internal const int SensorCount = 33;

        /// <summary>Number of physical sources addressed by a global input mask.</summary>
        internal const int SourceCount = ButtonCount + SensorCount;

        /// <summary>Gets the global index, distinct from an action's local binding order.</summary>
        internal int Index => IsButton ? (int)Button : ButtonCount + (int)Sensor;

        /// <summary>Gets the global bit shared by every binding targeting this physical source.</summary>
        internal ulong Bit => 1UL << Index;
    }
}
