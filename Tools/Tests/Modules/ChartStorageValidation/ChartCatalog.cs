using MajdataNet.Client;
using MajdataNet.Client.Models;
using MajdataPlay.Net.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Supplies scripted lists and sends metadata reads through the offline SDK client.</summary>
    /// <param name="endpoint">The endpoint requested by the storage test.</param>
    internal sealed class ChartCatalog(ApiEndpoint endpoint)
    {
        /// <summary>Returns no optional server identity.</summary>
        /// <param name="token">Cancels the request.</param>
        /// <returns>An empty server response.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        internal ValueTask<MajNetServerInfo?> GetServerInfoAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return default;
        }

        /// <summary>Reads the scripted chart list through the existing cancellation boundary.</summary>
        /// <param name="token">Cancels the request.</param>
        /// <returns>The chart metadata, or null if the endpoint is unavailable.</returns>
        /// <exception cref="InvalidOperationException">No list was configured.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        internal async Task<Chart[]?> GetListAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var handler = Online.ChartListHandler ?? throw new InvalidOperationException("No fixture for online charts.");
            var list = await handler(endpoint, token);
            return list?.Select(chart => new Chart
            {
                Id = Guid.TryParse(chart.Id, out var id) ? id : Guid.NewGuid(),
                Title = chart.Title,
                Hash = chart.Hash
            }).ToArray();
        }

        /// <summary>Maps the fields used by the storage fixtures to their cached representation.</summary>
        /// <param name="chart">The list entry returned by the endpoint.</param>
        /// <returns>The cached metadata.</returns>
        internal static ChartFixture ToDetail(Chart chart)
        {
            return new ChartFixture { Id = chart.Id.ToString("D"), Title = chart.Title, Hash = chart.Hash };
        }

        /// <summary>Reads the scripted changes page through the SDK.</summary>
        /// <param name="from">The start of the requested window in UTC.</param>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The SDK response, including failures.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        internal Task<ApiResult<ChartChanges>> GetChangesAsync(DateTime from, CancellationToken token)
        {
            return ChartRequests.Client.Charts.GetChangesAsync(from, token);
        }

        /// <summary>Lets the SDK deduplicate the requested IDs before the fixture records the batch.</summary>
        /// <param name="ids">The IDs selected by production storage.</param>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The metadata returned by the fixture.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        internal async Task<ChartInfo[]?> GetInfosAsync(IReadOnlyList<Guid> ids, CancellationToken token)
        {
            var response = await ChartRequests.Client.Charts.GetInfosAsync(ids, token);
            return response.Value;
        }

        /// <summary>Rejects recommendation requests outside the storage fixture scope.</summary>
        /// <param name="page">The requested page.</param>
        /// <param name="pageSize">The requested chart count.</param>
        /// <param name="token">The caller's cancellation token.</param>
        /// <returns>No response because recommendation requests are unsupported.</returns>
        /// <exception cref="InvalidOperationException">The fixture has no recommendation feed.</exception>
        internal Task<Chart[]?> GetFeedAsync(int page, int pageSize, CancellationToken token)
        {
            throw new InvalidOperationException("Recommendation requests are outside the chart-storage harness.");
        }
    }
}
