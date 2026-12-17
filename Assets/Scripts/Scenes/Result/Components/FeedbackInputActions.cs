using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.Result.Components
{
    /// <summary>Owns the cabinet and touch mappings of <see cref="SongFeedbackPanel"/>.</summary>
    internal sealed class FeedbackInputActions : UiActionMap
    {
        /// <summary>Declares the physical layout once for this view.</summary>
        internal FeedbackInputActions()
        {
            Like = BindLatched(SensorArea.C);
            Dislike = BindLatched(SensorArea.B2, SensorArea.B3, SensorArea.E3);
            Clear = Bind(SensorArea.A3);
            Focus = Bind(SensorArea.B4, SensorArea.B5, SensorArea.E4, SensorArea.E5, SensorArea.E6, SensorArea.D4);
        }

        /// <summary>The held like sensor.</summary>
        internal UiActionBinding Like { get; }

        /// <summary>The merged dislike sensor region.</summary>
        internal UiActionBinding Dislike { get; }

        /// <summary>The comment clear sensor.</summary>
        internal UiActionBinding Clear { get; }

        /// <summary>The comment focus sensor region.</summary>
        internal UiActionBinding Focus { get; }
    }
}
