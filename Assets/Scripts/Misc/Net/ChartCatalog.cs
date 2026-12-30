using MajdataNet.Client;
using MajdataNet.Client.Models;
using MajdataPlay.Net.Models;
using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Reads the chart catalog and converts SDK metadata to the game's existing cache format.</summary>
    internal sealed class ChartCatalog
    {
        /// <summary>Preserves the game's limit on concurrent metadata batches for large libraries.</summary>
        private static readonly ChartBatchOptions s_batchOptions = new() { BatchSize = 500, MaxConcurrency = 32 };

        /// <summary>The session used for catalog and recommendation requests.</summary>
        private readonly ApiEndpointContext _context;

        /// <summary>Creates a catalog for one endpoint.</summary>
        /// <param name="context">The session that owns the SDK client.</param>
        public ChartCatalog(ApiEndpointContext context)
        {
            _context = context;
        }

        /// <summary>Reads the persistent server identity shared by aliases of the same deployment.</summary>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The identity, or null if the endpoint does not provide one.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the read.</exception>
        public async ValueTask<ServerInfo?> GetServerInfoAsync(CancellationToken token = default)
        {
            var result = await _context.Foreground.ReadAsync(_context.Client.Server.GetInfoAsync, token);
            return result.Value;
        }

        /// <summary>Reads the complete chart list in server order.</summary>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The SDK metadata, or null if the server is unavailable.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the read.</exception>
        public async ValueTask<Chart[]?> GetListAsync(CancellationToken token = default)
        {
            var result = await _context.Foreground.ReadAsync<Chart[]>(_context.Client.Charts.ListAsync, token);
            return result.Value;
        }

        /// <summary>Reads the resources and level hashes of distinct charts using bounded SDK batches.</summary>
        /// <param name="ids">The chart identifiers in list or update order.</param>
        /// <param name="token">Cancels the batches.</param>
        /// <returns>Known charts in request order, or null if any batch failed.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the read.</exception>
        public async ValueTask<ChartInfo[]?> GetInfosAsync(IReadOnlyList<Guid> ids, CancellationToken token = default)
        {
            var result = await _context.Foreground.ReadAsync(ct => _context.Client.Charts.GetInfosAsync(ids, s_batchOptions, ct), token);
            return result.Value;
        }

        /// <summary>Reads an incremental window, preserving failures for the offline and full-list fallbacks.</summary>
        /// <param name="from">The inclusive start. An unspecified timestamp represents UTC.</param>
        /// <param name="to">The exclusive end, or null for the server's current time.</param>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The complete SDK result for the requested time range.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the read.</exception>
        public ValueTask<ApiResult<ChartChanges>> GetChangesAsync(DateTime from, DateTime? to = null, CancellationToken token = default)
        {
            var start = AsUtc(from);
            DateTimeOffset? end = to is { } value ? AsUtc(value) : null;
            return _context.Foreground.ReadAsync(ct => _context.Client.Charts.GetChangesAsync(start, end, ct), token);
        }

        /// <summary>Reads a page of the signed-in player's feed over the background channel.</summary>
        /// <param name="page">The zero-based page number.</param>
        /// <param name="pageSize">The maximum number of charts to read.</param>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The recommendation page or null when unavailable.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The requested page or size is outside the server limits.</exception>
        /// <exception cref="OperationCanceledException">The caller canceled the read.</exception>
        public async ValueTask<Chart[]?> GetFeedAsync(int page, int pageSize, CancellationToken token = default)
        {
            if (!_context.IsLoggedIn)
            {
                return null;
            }
            var result = await _context.Background.ReadAsync(ct => _context.Client.Recommendations.GetFeedAsync(page, pageSize, ct),
                token, MajEnv.HttpRequestMaxRetry + 1);
            if (result.StatusCode == HttpStatusCode.Unauthorized)
            {
                await _context.ExpireLoginAsync(token);
            }
            return result.Value;
        }

        /// <summary>Projects network data onto the metadata persisted in the online chart table.</summary>
        /// <param name="chart">The SDK chart from a list, a change or a recommendation.</param>
        /// <returns>Metadata using the same string identifiers and UTC timestamps as existing rows.</returns>
        public static MajnetSongDetail ToDetail(Chart chart)
        {
            return new MajnetSongDetail
            {
                Id = chart.Id.ToString("D"),
                Title = chart.Title,
                Artist = chart.Artist,
                Description = chart.Description,
                Designer = chart.Designer,
                Uploader = chart.Uploader,
                CoauthorNames = GetCoauthorNames(chart),
                Timestamp = chart.Timestamp.UtcDateTime,
                Hash = chart.Hash,
                Levels = chart.Levels,
                Tags = chart.Tags,
                PublicTags = chart.PublicTags
            };
        }

        /// <summary>Lists the names a chart's coauthors can be searched by.</summary>
        /// <param name="chart">The SDK chart, whose credits only the summary and info APIs report.</param>
        /// <returns>The distinct usernames and nicknames in credit order; empty when no credits are reported.</returns>
        public static string[] GetCoauthorNames(Chart chart)
        {
            var coauthors = chart.Coauthors;
            if (coauthors is null || coauthors.Length == 0)
            {
                return Array.Empty<string>();
            }
            var names = new List<string>(coauthors.Length * 2);
            foreach (var coauthor in coauthors)
            {
                AddName(names, coauthor.Username);
                AddName(names, coauthor.Nickname);
            }
            return names.ToArray();
        }

        /// <summary>Adds a name unless it is blank or already listed.</summary>
        /// <param name="names">The names collected so far.</param>
        /// <param name="name">The name to add.</param>
        private static void AddName(List<string> names, string? name)
        {
            if (!string.IsNullOrWhiteSpace(name) && !names.Contains(name))
            {
                names.Add(name);
            }
        }

        /// <summary>Converts a synchronization timestamp without treating an unspecified time as local.</summary>
        /// <param name="value">The stored timestamp.</param>
        /// <returns>The corresponding UTC instant.</returns>
        private static DateTimeOffset AsUtc(DateTime value)
        {
            return value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }
    }
}
