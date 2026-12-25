#nullable enable
using MajdataNet.Client.Models;
using MajdataPlay.Net.Models;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Net.Models
{
    /// <summary>Marks the optional server metadata response.</summary>
    internal sealed class MajNetServerInfo
    {
    }
}

namespace MajdataPlay.Net
{
    /// <summary>Identifies the cache record forwarded to the detail constructor.</summary>
    /// <param name="ChartId">The server's chart ID, if provided.</param>
    internal sealed record OnlineChartRecord(string? ChartId);

    /// <summary>Returns scripted cache responses. SongStorage makes all refresh and fallback decisions.</summary>
    internal sealed class OnlineChartCache
    {
        /// <summary>Gets the cache used by the linked storage implementation.</summary>
        public static OnlineChartCache Shared { get; } = new OnlineChartCache();
        /// <summary>Gets or sets the endpoint whose responses are scripted for a cache case.</summary>
        internal ApiEndpoint? Endpoint { get; set; }
        /// <summary>Gets or sets the previous successful sync for that endpoint.</summary>
        internal OnlineChartSyncPoint? SyncPoint { get; set; }
        /// <summary>Gets or sets the cached rows available to a fallback read.</summary>
        internal (ChartFixture Detail, OnlineChartRecord Record)[] Cached { get; set; } = Array.Empty<(ChartFixture, OnlineChartRecord)>();
        /// <summary>Gets or sets the result returned by an incremental operation.</summary>
        internal (ChartFixture Detail, OnlineChartRecord Record)[]? Incremental { get; set; }
        /// <summary>Gets the records to return from a full synchronization.</summary>
        internal Dictionary<string, OnlineChartRecord> Records { get; } = new Dictionary<string, OnlineChartRecord>();

        /// <summary>Gets the current revision of the scripted list.</summary>
        /// <param name="api">The endpoint whose list is requested.</param>
        /// <returns>The revision for the cache fixture, otherwise null.</returns>
        public object? GetListVersion(ApiEndpoint api)
        {
            return ReferenceEquals(api, Endpoint) ? _version : null;
        }

        /// <summary>Tracks the revision published by the most recent fixture update.</summary>
        private object _version = new();

        /// <summary>Identifies the endpoint before optional server discovery.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <returns>The endpoint URL.</returns>
        public string GetServerKey(ApiEndpoint api)
        {
            return api.Url.OriginalString;
        }

        /// <summary>Provides an endpoint key without persisting server metadata.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <param name="info">Optional server metadata.</param>
        /// <returns>The endpoint URL.</returns>
        public string ResolveServer(ApiEndpoint api, MajNetServerInfo? info)
        {
            return api.Url.OriginalString;
        }

        /// <summary>Returns the last known position of the scripted endpoint.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <returns>The configured position, if any.</returns>
        public OnlineChartSyncPoint? GetSyncPoint(ApiEndpoint api)
        {
            return ReferenceEquals(api, Endpoint) ? SyncPoint : null;
        }

        /// <summary>Creates a record that is distinct from any prepared cache result.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <param name="chart">The remote metadata.</param>
        /// <returns>A new record for the remote chart.</returns>
        public OnlineChartRecord CreateTransientRecord(ApiEndpoint api, ChartFixture chart)
        {
            return new OnlineChartRecord(chart.Id);
        }

        /// <summary>Resolves a recommendation outside the main list.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <param name="chart">The remote metadata.</param>
        /// <returns>A transient record.</returns>
        public OnlineChartRecord GetOrCreateRecord(ApiEndpoint api, ChartFixture chart)
        {
            return CreateTransientRecord(api, chart);
        }

        /// <summary>Supplies the cache response for a full list.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <param name="charts">The server list.</param>
        /// <param name="infos">The available file metadata.</param>
        /// <param name="changesTo">The optional upper bound of the changes query.</param>
        /// <returns>The prepared record map.</returns>
        public Task<Dictionary<string, OnlineChartRecord>> SyncAsync(ApiEndpoint api, ReadOnlyMemory<ChartFixture> charts,
            IReadOnlyDictionary<string, ChartInfo>? infos, DateTime? changesTo)
        {
            return Task.FromResult(ReferenceEquals(api, Endpoint) ? Records : new Dictionary<string, OnlineChartRecord>());
        }

        /// <summary>Supplies an incremental response without implementing cache reconciliation.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <param name="changes">The server changes.</param>
        /// <param name="infos">The requested metadata.</param>
        /// <param name="token">Cancels the update.</param>
        /// <returns>The revision change, or null to request a full refresh.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public Task<ListUpdate?> ApplyChangesAsync(ApiEndpoint api, ChartChanges changes,
            IReadOnlyDictionary<string, ChartInfo> infos, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(api, Endpoint) || Incremental is null)
            {
                return Task.FromResult<ListUpdate?>(null);
            }
            var update = new ListUpdate(_version);
            update.Added.AddRange(Incremental);
            _version = update.Version;
            return Task.FromResult<ListUpdate?>(update);
        }

        /// <summary>Reads the committed rows when the previous list is not published.</summary>
        /// <param name="api">The requested endpoint.</param>
        /// <param name="infos">The supplied chart metadata.</param>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The rows of the scripted revision.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public Task<IReadOnlyList<(ChartFixture, OnlineChartRecord)>> LoadListedAsync(ApiEndpoint api,
            IReadOnlyDictionary<string, ChartInfo> infos, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<(ChartFixture, OnlineChartRecord)>>(Incremental!);
        }

        /// <summary>Describes edits returned by the cache to the production merge algorithm.</summary>
        /// <param name="previousVersion">The revision that the edits apply to.</param>
        internal sealed class ListUpdate(object previousVersion)
        {
            /// <summary>Gets the revision before the edit.</summary>
            internal object PreviousVersion { get; } = previousVersion;
            /// <summary>Gets the resulting revision.</summary>
            internal object Version { get; } = new();
            /// <summary>Gets the new chart rows.</summary>
            internal List<(ChartFixture Detail, OnlineChartRecord Record)> Added { get; } = new();
            /// <summary>Gets the edited or deleted rows keyed by chart ID.</summary>
            internal Dictionary<string, (ChartFixture Detail, OnlineChartRecord Record)?> Replacements { get; } = new();
            /// <summary>Gets whether the old list can be retained.</summary>
            internal bool IsEmpty => Added.Count == 0 && Replacements.Count == 0;
        }

        /// <summary>Reads a scripted offline snapshot.</summary>
        /// <param name="api">The endpoint whose list is unavailable.</param>
        /// <returns>The prepared cached rows.</returns>
        public IReadOnlyList<(ChartFixture, OnlineChartRecord)> LoadCached(ApiEndpoint api)
        {
            return ReferenceEquals(api, Endpoint) ? Cached : Array.Empty<(ChartFixture, OnlineChartRecord)>();
        }
    }
}
