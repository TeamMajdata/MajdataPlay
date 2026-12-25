#nullable enable

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Projects the world depths of Unity's gameplay sprites to canvas layers, back to front.</summary>
    /// <remarks>The tap line, tap and touch pools keep the NoteLayer index assigned by the scene converter.</remarks>
    internal static class FieldDepth
    {
        /// <summary>The firework, between the outline and every note.</summary>
        internal const int Firework = 1;

        /// <summary>Slide tracks, their stars and the slide results, in this order.</summary>
        internal const int Slides = 2;

        /// <summary>The combo and game over movies in front of the notes.</summary>
        internal const int Movie = 7;

        /// <summary>Hold particles, judgment text and hit animations.</summary>
        internal const int Judgment = 8;

        /// <summary>Touch feedback in front of the judgment effects.</summary>
        internal const int Feedback = 9;

        /// <summary>Multiple-touch borders, whose parent has no depth of its own in Unity.</summary>
        internal const int TouchBorder = 10;
    }
}
