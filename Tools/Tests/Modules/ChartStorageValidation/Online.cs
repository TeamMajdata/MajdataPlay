#nullable enable
using MajdataNet.Client.Models;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Net
{
    /// <summary>Routes storage requests to explicitly configured in-process handlers.</summary>
    internal sealed class Online
    {
        /// <summary>Gets or sets the offline playlist provider.</summary>
        public static Func<ApiEndpoint, CancellationToken, Task<FavoriteCollection[]?>>? FavoritesHandler { get; set; }

        /// <summary>Gets or sets the offline catalog provider.</summary>
        public static Func<ApiEndpoint, CancellationToken, Task<ChartFixture[]?>>? ChartListHandler { get; set; }

        /// <summary>Gets the endpoints signed in by the active playlist fixture.</summary>
        public static HashSet<ApiEndpoint> SignedInEndpoints { get; } = new();

        /// <summary>Checks whether the endpoint has a fixture login.</summary>
        /// <param name="endpoint">The requested endpoint.</param>
        /// <returns>Whether an account is available.</returns>
        public bool IsLoggedIn(ApiEndpoint endpoint)
        {
            return SignedInEndpoints.Contains(endpoint);
        }

        /// <summary>Looks up a signed-in endpoint.</summary>
        /// <param name="endpoint">The requested endpoint.</param>
        /// <returns>The account context or null when signed out.</returns>
        public ApiEndpointContext? FindContext(ApiEndpoint endpoint)
        {
            return IsLoggedIn(endpoint) ? GetContext(endpoint) : null;
        }

        /// <summary>Provides the endpoint catalog even for anonymous requests.</summary>
        /// <param name="endpoint">The requested endpoint.</param>
        /// <returns>A context bound to this endpoint.</returns>
        public ApiEndpointContext GetContext(ApiEndpoint endpoint)
        {
            return new ApiEndpointContext(endpoint);
        }

        /// <summary>Leaves the uncached fixture responses unchanged.</summary>
        public void ClearResponseCache()
        {
        }
    }
}
