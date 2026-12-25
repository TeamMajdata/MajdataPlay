using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.SortFind
{
    /// <summary>Owns the cabinet and touch mappings of <see cref="SortFindManager"/>.</summary>
    internal sealed class SortFindInputActions : UiActionMap
    {
        /// <summary>Declares the physical layout once for this view.</summary>
        internal SortFindInputActions()
        {
            Confirm = Bind(ButtonZone.A4, SensorArea.A4);
            Cancel = Bind(ButtonZone.A5, SensorArea.A5);
            PreviousSort = Bind(SensorArea.E6, SensorArea.B5);
            NextSort = Bind(SensorArea.B4, SensorArea.E4);
            Clear = Bind(SensorArea.E3);
            Focus = Bind(SensorArea.E7, SensorArea.B7, SensorArea.C, SensorArea.B2);
        }

        /// <summary>The confirm action over the physical and touch A4 controls.</summary>
        internal UiActionBinding Confirm { get; }

        /// <summary>The cancel action over the physical and touch A5 controls.</summary>
        internal UiActionBinding Cancel { get; }

        /// <summary>The decrement action over the E6 and B5 sensors.</summary>
        internal UiActionBinding PreviousSort { get; }

        /// <summary>The increment action over the B4 and E4 sensors.</summary>
        internal UiActionBinding NextSort { get; }

        /// <summary>The clear-keyword action on the E3 sensor.</summary>
        internal UiActionBinding Clear { get; }

        /// <summary>The focus action over the search field's touch sensors.</summary>
        internal UiActionBinding Focus { get; }
    }
}
