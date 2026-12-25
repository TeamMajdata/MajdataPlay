using MajdataNet.Client.Models;
using System;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Routes the storage fixture's catalog and account requests to one endpoint.</summary>
    /// <param name="endpoint">The endpoint associated with this session.</param>
    internal sealed class ApiEndpointContext(ApiEndpoint endpoint)
    {
        /// <summary>Gets whether the fixture has signed in to this endpoint.</summary>
        internal bool IsLoggedIn => Online.SignedInEndpoints.Contains(endpoint);

        /// <summary>Gets the chart-list and metadata fixture.</summary>
        internal ChartCatalog Catalog { get; } = new(endpoint);

        /// <summary>Gets the account operations for this session.</summary>
        internal ApiEndpointContext Account => this;

        /// <summary>Runs the configured playlist response without network access.</summary>
        /// <param name="token">Cancels the fixture request.</param>
        /// <returns>The playlists returned by the signed-in endpoint.</returns>
        /// <exception cref="InvalidOperationException">No response was configured.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        internal Task<FavoriteCollection[]?> GetFavoriteCollectionsAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Online.FavoritesHandler?.Invoke(endpoint, token)
                ?? throw new InvalidOperationException("No fixture for online favorites.");
        }
    }
}
