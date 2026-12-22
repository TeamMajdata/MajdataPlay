using System;
using UnityEngine.Scripting;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>The persisted connection and sign-in settings for one online server.</summary>
    [Preserve]
    public sealed class ApiEndpoint
    {
        /// <summary>Gets the display name of the server.</summary>
        [Preserve]
        public string Name { get; init; } = string.Empty;

        /// <summary>Gets the base URI of the server API.</summary>
        [Preserve]
        public required Uri Url { get; init; }

        /// <summary>Gets the username or email address configured for sign-in.</summary>
        [Preserve]
        public string? Username { get; init; }

        /// <summary>Gets the password configured for sign-in.</summary>
        [Preserve]
        public string? Password { get; init; }

        /// <summary>Gets or sets whether to try the configured credentials automatically at startup.</summary>
        [Preserve]
        public bool AutoLogin { get; set; }
    }
}
