#nullable enable
namespace MajdataPlay.Scenes.List
{
    /// <summary>One prioritized button command for the selection screen.</summary>
    internal enum ListButtonCommand : byte
    {
        /// <summary>No command this frame.</summary>
        None,
        /// <summary>Advance one song.</summary>
        NextSong,
        /// <summary>Move back one song.</summary>
        PreviousSong,
        /// <summary>Start the selected chart or course.</summary>
        Start,
        /// <summary>Play the practice hold cue once.</summary>
        PracticeCue,
        /// <summary>Enter practice mode.</summary>
        Practice,
        /// <summary>Leave the online account.</summary>
        Logout,
        /// <summary>Refresh the chart library.</summary>
        Refresh,
        /// <summary>Open sort and search.</summary>
        Search,
        /// <summary>Open settings.</summary>
        Settings,
        /// <summary>Decrease the selected difficulty.</summary>
        PreviousDifficulty,
        /// <summary>Increase the selected difficulty.</summary>
        NextDifficulty,
    }
}
