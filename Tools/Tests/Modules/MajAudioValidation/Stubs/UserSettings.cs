namespace MajdataPlay
{
    /// <summary>Test double for the settings of the player.</summary>
    internal sealed class UserSettings
    {
        /// <summary>Gets the volume settings.</summary>
        internal VolumeSettings Volume { get; } = new VolumeSettings();
    }
}
