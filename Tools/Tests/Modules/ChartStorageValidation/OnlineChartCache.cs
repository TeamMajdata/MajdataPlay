#nullable enable
using MajdataNet.Client.Models;
using MajdataPlay.Net.Models;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Net
{
    /// <summary>Supplies full-list records and explicitly seeded playable charts without a native database.</summary>
    internal sealed class OnlineChartCache
    {
        /// <summary>Gets the singleton used by the storage caller.</summary>
        public static OnlineChartCache Shared { get; } = new();

        /// <summary>Gets the playable records available when the list request fails.</summary>
        public Dictionary<ApiEndpoint, (MajnetSongDetail Detail, OnlineChartRecord Record)[]> CachedCharts { get; } = new();

        /// <summary>Gets the most recent synchronized rows for checking the caller's record ownership.</summary>
        public Dictionary<string, OnlineChartRecord> Records { get; private set; } = new();

        /// <summary>Gets the fixture endpoint key.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <returns>The endpoint URL.</returns>
        public string GetServerKey(ApiEndpoint api)
        {
            return api.Url.OriginalString;
        }

        /// <summary>Uses the identity returned by the fixture catalog.</summary>
        /// <param name="api">The endpoint being resolved.</param>
        /// <param name="server">The catalog identity.</param>
        /// <returns>The resolved key.</returns>
        public string ResolveServer(ApiEndpoint api, string server)
        {
            return server;
        }

        /// <summary>Models a cache without an incremental checkpoint.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <returns>No checkpoint.</returns>
        public OnlineChartSyncPoint? GetSyncPoint(ApiEndpoint api)
        {
            return null;
        }

        /// <summary>Identifies the last synchronized list.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <returns>The identity of the fixture records.</returns>
        public object GetListVersion(ApiEndpoint api)
        {
            return Records;
        }

        /// <summary>Constructs one record for an unmatched chart.</summary>
        /// <param name="api">The endpoint owning the chart.</param>
        /// <param name="chart">The list metadata.</param>
        /// <returns>A record bound to the server and chart.</returns>
        public OnlineChartRecord CreateTransientRecord(ApiEndpoint api, MajnetSongDetail chart)
        {
            return new OnlineChartRecord(GetServerKey(api), chart.Id, chart.Hash);
        }

        /// <summary>Gets a recommendation record without a persistent cache.</summary>
        /// <param name="api">The endpoint owning the chart.</param>
        /// <param name="chart">The list metadata.</param>
        /// <returns>A transient record.</returns>
        public OnlineChartRecord GetOrCreateRecord(ApiEndpoint api, MajnetSongDetail chart)
        {
            return CreateTransientRecord(api, chart);
        }

        /// <summary>Indexes an offline response by catalog identity.</summary>
        /// <param name="api">The owning endpoint.</param>
        /// <param name="charts">The returned chart metadata.</param>
        /// <param name="infos">Optional file information.</param>
        /// <param name="changesTo">The optional changes watermark.</param>
        /// <returns>The records available to construct chart details.</returns>
        public Task<Dictionary<string, OnlineChartRecord>> SyncAsync(ApiEndpoint api, ReadOnlyMemory<MajnetSongDetail> charts,
            IReadOnlyDictionary<string, ChartInfo>? infos, DateTime? changesTo)
        {
            Records = new Dictionary<string, OnlineChartRecord>();
            foreach (var chart in charts.Span)
            {
                Records[chart.Id] = CreateTransientRecord(api, chart);
            }
            return Task.FromResult(Records);
        }

        /// <summary>Reads the independently seeded playable records.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <returns>The endpoint's playable charts, or an empty list.</returns>
        public IReadOnlyList<(MajnetSongDetail Detail, OnlineChartRecord Record)> LoadCached(ApiEndpoint api)
        {
            return CachedCharts.TryGetValue(api, out var charts) ? charts : [];
        }

        /// <summary>Rejects an incremental write for a server without the changes API.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <param name="changes">The delta to apply.</param>
        /// <param name="infos">The changed chart metadata.</param>
        /// <param name="token">The cancellation token.</param>
        /// <returns>No update is available.</returns>
        /// <exception cref="NotSupportedException">The fixture supports only full reads.</exception>
        public Task<ListUpdate?> ApplyChangesAsync(ApiEndpoint api, ChartChanges changes,
            IReadOnlyDictionary<string, ChartInfo> infos, CancellationToken token)
        {
            throw new NotSupportedException("Unexpected incremental update.");
        }

        /// <summary>Rejects a reload after an unsupported incremental update.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <param name="infos">The metadata to merge.</param>
        /// <param name="token">The cancellation token.</param>
        /// <returns>No incremental list is available.</returns>
        /// <exception cref="NotSupportedException">The fixture supports only full reads.</exception>
        public Task<IReadOnlyList<(MajnetSongDetail Detail, OnlineChartRecord Record)>> LoadListedAsync(
            ApiEndpoint api, IReadOnlyDictionary<string, ChartInfo> infos, CancellationToken token)
        {
            throw new NotSupportedException("Unexpected incremental reload.");
        }

        /// <summary>Describes the incremental branch compiled but never entered by these full-list fixtures.</summary>
        internal interface ListUpdate
        {
            /// <summary>Gets the previous list revision.</summary>
            object PreviousVersion { get; }
            /// <summary>Gets the next list revision.</summary>
            object Version { get; }
            /// <summary>Gets whether the update has no entries.</summary>
            bool IsEmpty { get; }
            /// <summary>Gets inserted records.</summary>
            IReadOnlyList<(MajnetSongDetail Detail, OnlineChartRecord Record)> Added { get; }
            /// <summary>Gets changed records and deletions by chart identity.</summary>
            IReadOnlyDictionary<string, (MajnetSongDetail Detail, OnlineChartRecord Record)?> Replacements { get; }
        }
    }
}
