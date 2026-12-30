namespace MajdataPlay
{
    /// <summary>Test double for the game's environment, reduced to the settings that samples read.</summary>
    internal static class MajEnv
    {
        /// <summary>Gets the settings of the player.</summary>
        internal static UserSettings UserSettings { get; } = new UserSettings();
    }
}
