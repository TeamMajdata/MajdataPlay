using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.Practice
{
    /// <summary>Owns the cabinet and touch mappings of <see cref="PracticeManager"/>.</summary>
    internal sealed class PracticeInputActions : UiActionMap
    {
        /// <summary>Declares the physical layout once for this view.</summary>
        internal PracticeInputActions()
        {
            Confirm = Bind(ButtonZone.A4);
            Back = Bind(ButtonZone.A5);
            StartDecrease = Bind(SensorArea.A6);
            StartIncrease = Bind(SensorArea.B5);
            EndDecrease = Bind(SensorArea.B4);
            EndIncrease = Bind(SensorArea.A3);
            SpeedIncrease = Bind(SensorArea.E2, SensorArea.B2);
            SpeedDecrease = Bind(SensorArea.E8, SensorArea.B7);
        }

        /// <summary>The confirm action over the physical A4 button.</summary>
        internal UiActionBinding Confirm { get; }

        /// <summary>The back action over the physical A5 button.</summary>
        internal UiActionBinding Back { get; }

        /// <summary>The start-time decrease action on the A6 sensor.</summary>
        internal UiActionBinding StartDecrease { get; }

        /// <summary>The start-time increase action on the B5 sensor.</summary>
        internal UiActionBinding StartIncrease { get; }

        /// <summary>The end-time decrease action on the B4 sensor.</summary>
        internal UiActionBinding EndDecrease { get; }

        /// <summary>The end-time increase action on the A3 sensor.</summary>
        internal UiActionBinding EndIncrease { get; }

        /// <summary>The playback-speed increase action on the E2 and B2 sensors.</summary>
        internal UiActionBinding SpeedIncrease { get; }

        /// <summary>The playback-speed decrease action on the E8 and B7 sensors.</summary>
        internal UiActionBinding SpeedDecrease { get; }
    }
}
