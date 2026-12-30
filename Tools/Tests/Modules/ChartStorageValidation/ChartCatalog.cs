#nullable enable
using MajdataNet.Client;
using MajdataNet.Client.Models;
using MajdataPlay.Net.Models;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Net
{
    /// <summary>Models a server with a full list and no incremental API.</summary>
    internal sealed class ChartCatalog
    {
        /// <summary>Identifies the source for list requests.</summary>
        private readonly ApiEndpoint _endpoint;

        /// <summary>Creates an offline catalog.</summary>
        /// <param name="endpoint">The endpoint to query.</param>
        public ChartCatalog(ApiEndpoint endpoint)
        {
            _endpoint = endpoint;
        }

        /// <summary>Reports an unsupported changes API so storage follows its full list path.</summary>
        /// <param name="from">The inclusive query boundary.</param>
        /// <param name="token">Cancels the request.</param>
        /// <returns>An unsuccessful response with an HTTP status.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public Task<ApiResult<ChartChanges>> GetChangesAsync(DateTime from, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new ApiResult<ChartChanges>());
        }

        /// <summary>Uses the endpoint URL as the fixture server identity.</summary>
        /// <param name="token">Cancels the request.</param>
        /// <returns>The server key.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public Task<string> GetServerInfoAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(_endpoint.Url.OriginalString);
        }

        /// <summary>Invokes the configured catalog callback.</summary>
        /// <param name="token">Cancels the request.</param>
        /// <returns>The chart list or null when unavailable.</returns>
        /// <exception cref="InvalidOperationException">A list was requested unexpectedly.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public Task<ChartFixture[]?> GetListAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var handler = Online.ChartListHandler ?? throw new InvalidOperationException("Unexpected chart list request.");
            return handler(_endpoint, token);
        }

        /// <summary>Omits optional file digests from the list fixtures.</summary>
        /// <param name="ids">The requested charts.</param>
        /// <param name="token">Cancels the request.</param>
        /// <returns>A missing digest response.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public Task<ChartInfo[]?> GetInfosAsync(Guid[] ids, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult<ChartInfo[]?>(null);
        }

        /// <summary>Rejects unexpected recommendation requests.</summary>
        /// <param name="page">The feed page.</param>
        /// <param name="pageSize">The requested page size.</param>
        /// <param name="token">The request token.</param>
        /// <returns>No feed is available in this harness.</returns>
        /// <exception cref="NotSupportedException">Recommendations have no fixture.</exception>
        public Task<ChartFixture[]?> GetFeedAsync(int page, int pageSize, CancellationToken token)
        {
            throw new NotSupportedException("Unexpected recommendation request.");
        }

        /// <summary>Converts a catalog entry to storage metadata.</summary>
        /// <param name="chart">The returned catalog entry.</param>
        /// <returns>The storage metadata.</returns>
        public static MajnetSongDetail ToDetail(ChartFixture chart)
        {
            return new MajnetSongDetail(chart);
        }

        /// <summary>Omits coauthors from the chart fixtures.</summary>
        /// <param name="chart">The metadata whose authors were requested.</param>
        /// <returns>An empty list of names.</returns>
        public static string[] GetCoauthorNames(ChartFixture chart)
        {
            return [];
        }
    }
}
