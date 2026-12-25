using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.Setting
{
    /// <summary>Owns the cabinet and touch mappings of <see cref="SettingManager"/>.</summary>
    internal sealed class SettingInputActions : UiActionMap
    {
        /// <summary>Declares the physical layout once for this view.</summary>
        internal SettingInputActions()
        {
            PreviousCategory = Bind(SensorArea.B8);
            NextCategory = Bind(SensorArea.B1);
            CategoryHeld = BindRaw(SensorArea.B8, SensorArea.B1);
            Calibrator = Bind(ButtonZone.A1, SensorArea.A1);
            Advanced = BindLatched(ButtonZone.A8, SensorArea.A8);
            Exit = Bind(ButtonZone.A4, ButtonZone.A5);
            NavigationHeld = BindRaw(ButtonZone.A1, SensorArea.A1, ButtonZone.A4, ButtonZone.A5);
            IncreaseValue = BindRaw(SensorArea.E4, SensorArea.B4, SensorArea.B3);
            DecreaseValue = BindRaw(SensorArea.E6, SensorArea.B5, SensorArea.B6);
            NextOption = BindRaw(ButtonZone.A3);
            PreviousOption = BindRaw(ButtonZone.A6);
        }

        /// <summary>The previous-category action on the B8 sensor.</summary>
        internal UiActionBinding PreviousCategory { get; }

        /// <summary>The next-category action on the B1 sensor.</summary>
        internal UiActionBinding NextCategory { get; }

        /// <summary>The raw held state of either category sensor.</summary>
        internal UiActionBinding CategoryHeld { get; }

        /// <summary>The delayed calibration action over the physical and touch A1 controls.</summary>
        internal UiActionBinding Calibrator { get; }

        /// <summary>The two-channel immediate A8 gesture that stays latched until both channels are released.</summary>
        internal UiActionBinding Advanced { get; }

        /// <summary>The delayed exit action over the physical A4 and A5 buttons.</summary>
        internal UiActionBinding Exit { get; }

        /// <summary>The raw held navigation controls that interrupt the advanced gesture.</summary>
        internal UiActionBinding NavigationHeld { get; }

        /// <summary>Touch regions that increase the current option value.</summary>
        internal UiActionBinding IncreaseValue { get; }

        /// <summary>Touch regions that decrease the current option value.</summary>
        internal UiActionBinding DecreaseValue { get; }

        /// <summary>Button for selecting the next option.</summary>
        internal UiActionBinding NextOption { get; }

        /// <summary>Button for selecting the previous option.</summary>
        internal UiActionBinding PreviousOption { get; }
    }
}
