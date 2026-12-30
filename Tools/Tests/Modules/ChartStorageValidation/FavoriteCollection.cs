#nullable enable
namespace MajdataNet.Client.Models
{
    /// <summary>Describes the playlist fields consumed by storage.</summary>
    internal sealed class FavoriteCollection
    {
        /// <summary>Gets the identifier used for rebinding.</summary>
        public string Id { get; init; } = string.Empty;
        /// <summary>Gets the display name.</summary>
        public string Name { get; init; } = string.Empty;
        /// <summary>Gets the description.</summary>
        public string Description { get; init; } = string.Empty;
        /// <summary>Gets the requested chart hashes in playlist order.</summary>
        public string[] SongHashes { get; init; } = [];
        /// <summary>Gets whether the definition is a playlist.</summary>
        public bool IsPlayList { get; init; }
        /// <summary>Gets whether the course forces game over.</summary>
        public bool IsForceGameover { get; init; }
    }
}
