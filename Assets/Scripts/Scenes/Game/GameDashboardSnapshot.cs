#nullable enable
using UnityEngine;

namespace MajdataPlay.Scenes.Game
{
    /// <summary>
    /// The song details and playback position of a running game, read on the main thread for an external dashboard such as
    /// the Android controller phone dashboard. A value type, so reading it allocates nothing.
    /// </summary>
    internal readonly struct GameDashboardSnapshot
    {
        /// <summary>Gets the song title, or an empty string during initialization.</summary>
        public string Title { get; }
        /// <summary>Gets the displayed artist.</summary>
        public string Artist { get; }
        /// <summary>Gets the displayed chart designer.</summary>
        public string Designer { get; }
        /// <summary>Gets the displayed chart level.</summary>
        public string Level { get; }
        /// <summary>Gets the level circle color.</summary>
        public Color LevelColor { get; }
        /// <summary>Gets the displayed cover sprite, or null.</summary>
        public Sprite? Cover { get; }
        /// <summary>Gets the note-density graph texture, or null.</summary>
        public Texture? Graph { get; }
        /// <summary>Gets the playback position in seconds.</summary>
        public float Seconds { get; }
        /// <summary>Gets the audio length in seconds.</summary>
        public float Length { get; }

        /// <summary>Creates a snapshot.</summary>
        /// <param name="title">The song title.</param>
        /// <param name="artist">The displayed artist.</param>
        /// <param name="designer">The displayed chart designer.</param>
        /// <param name="level">The displayed chart level.</param>
        /// <param name="levelColor">The level circle color.</param>
        /// <param name="cover">The displayed cover sprite, or null.</param>
        /// <param name="graph">The note-density graph texture, or null.</param>
        /// <param name="seconds">The playback position in seconds.</param>
        /// <param name="length">The audio length in seconds.</param>
        public GameDashboardSnapshot(string title, string artist, string designer, string level, Color levelColor,
                                     Sprite? cover, Texture? graph, float seconds, float length)
        {
            Title = title;
            Artist = artist;
            Designer = designer;
            Level = level;
            LevelColor = levelColor;
            Cover = cover;
            Graph = graph;
            Seconds = seconds;
            Length = length;
        }
    }
}
