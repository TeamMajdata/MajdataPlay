#nullable enable
using MajdataNet.Client.Models;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Net
{
    /// <summary>Binds the catalog and signed-in account operations to one fixture endpoint.</summary>
    internal sealed class ApiEndpointContext
    {
        /// <summary>Gets the endpoint catalog.</summary>
        public ChartCatalog Catalog { get; }

        /// <summary>Gets the fixture account operations.</summary>
        public ApiEndpointContext Account => this;

        /// <summary>Gets whether the test signed in this endpoint.</summary>
        public bool IsLoggedIn => Online.SignedInEndpoints.Contains(_endpoint);

        /// <summary>Identifies the endpoint passed to the fixture callback.</summary>
        private readonly ApiEndpoint _endpoint;

        /// <summary>Creates the catalog for a fixture endpoint.</summary>
        /// <param name="endpoint">The requested endpoint.</param>
        public ApiEndpointContext(ApiEndpoint endpoint)
        {
            _endpoint = endpoint;
            Catalog = new ChartCatalog(endpoint);
        }

        /// <summary>Runs the configured offline playlist response.</summary>
        /// <param name="token">Cancels the fixture request.</param>
        /// <returns>The endpoint's playlists, or null on failure.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        /// <exception cref="InvalidOperationException">The request was unexpected.</exception>
        public Task<FavoriteCollection[]?> GetFavoriteCollectionsAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var handler = Online.FavoritesHandler ?? throw new InvalidOperationException("Unexpected favorites request.");
            return handler(_endpoint, token);
        }
    }
}
