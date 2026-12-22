using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.Result
{
    /// <summary>Owns the cabinet and touch mappings of <see cref="ResultScreenManager"/>.</summary>
    internal sealed class ResultInputActions : UiActionMap
    {
        /// <summary>Declares the physical layout once for this view.</summary>
        internal ResultInputActions()
        {
            BackOrFavorite = Bind(ButtonZone.A5);
            Advance = Bind(ButtonZone.A4);
            OpenFeedback = Bind(SensorArea.B4, SensorArea.E4);
        }

        /// <summary>The immediate back/favorite action on the physical A5 button.</summary>
        internal UiActionBinding BackOrFavorite { get; }

        /// <summary>The delayed advance action on the physical A4 button.</summary>
        internal UiActionBinding Advance { get; }

        /// <summary>The delayed feedback-open action on the B4 and E4 sensors.</summary>
        internal UiActionBinding OpenFeedback { get; }
    }
}
