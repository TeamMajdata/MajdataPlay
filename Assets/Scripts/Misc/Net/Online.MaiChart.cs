using Cysharp.Text;
using Cysharp.Threading.Tasks;
using MajdataPlay.Buffers;
using MajdataPlay.Collections;
using MajdataPlay.Diagnostics;
using MajdataPlay.Net.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#nullable enable
namespace MajdataPlay.Net
{
    internal static partial class Online
    {
        /// <summary>
        /// Accesses the chart APIs of a server, <c>maichart/*</c>: the chart list, its changes and file metadata, and the votes,
        /// comments and scores of a chart, plus the rankings of a chart from <c>maiscore/leaderboard/*</c>. Read responses are
        /// cached by request URI and dropped after this client changes them.
        /// </summary>
        public static class MaiChart
        {
            /// <summary>The route of the chart list.</summary>
            private const string API_GET_LIST = "maichart/list";
            /// <summary>The route of the metadata and files of several charts.</summary>
            private const string API_POST_INFO = "maichart/info";
            /// <summary>The route of the metadata, files and level hashes of one chart.</summary>
            private const string API_GET_INFO = "maichart/{0}/info";
            /// <summary>The route of the charts that changed within a time range.</summary>
            private const string API_GET_CHANGES = "maichart/changes";
            /// <summary>The format of the moments in the query of <c>GET maichart/changes</c>: UTC with milliseconds, the precision the server stores.</summary>
            private const string CHANGES_QUERY_TIME_FORMAT = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
            /// <summary>The number of chart identities per <c>POST maichart/info</c>; the server answers any number in two queries, batches only bound the size of one response.</summary>
            private const int INFO_BATCH_SIZE = 500;

            /// <summary>Fetches the charts of an endpoint from <c>GET maichart/list</c>.</summary>
            /// <param name="apiEndpoint">The endpoint.</param>
            /// <param name="token">The token canceling the request.</param>
            /// <returns>The charts, or null when the request failed.</returns>
            public static async ValueTask<MajnetSongDetail[]?> GetListAsync(ApiEndpoint apiEndpoint, CancellationToken token = default)
            {
                await UniTask.SwitchToThreadPool();
                var url = apiEndpoint.Url.Combine(API_GET_LIST);

                for (var i = 0; i < MajEnv.HttpRequestMaxRetry; i++)
                {
                    var rsp = await GetAsync(url, token);
                    var e = default(Exception?);
                    if (rsp.IsSuccessfully && rsp.TryDeserialize<MajnetSongDetail[]>(out var chartList, out e) && chartList is not null)
                    {
                        return chartList;
                    }
                    else
                    {
                        MajDebug.LogError(LOG_TAG, $"[Online] Failed to get chart list: {e?.Message ?? "Unknown error"}");
                    }
                    if (rsp.ErrorCode == HttpErrorCode.Canceled)
                    {
                        break;
                    }
                    else if (!rsp.IsSuccessfully && rsp.StatusCode is not HttpStatusCode.OK)
                    {
                        break;
                    }
                }

                return null;
            }
            /// <summary>Fetches the metadata and file digests of charts from <c>POST maichart/info</c>, in batches.</summary>
            /// <param name="apiEndpoint">The endpoint serving the charts.</param>
            /// <param name="chartIds">The chart identities; blank identities are skipped.</param>
            /// <param name="token">The token canceling the requests.</param>
            /// <returns>
            /// The info of every chart the server knows, in request order; charts the server does not know are left out.
            /// Null when a batch failed, for example because the endpoint does not provide the API.
            /// </returns>
            public static async ValueTask<MajNetChartInfo[]?> GetInfosAsync(ApiEndpoint apiEndpoint, ReadOnlyMemory<string?> chartIds, CancellationToken token = default)
            {
                await UniTask.SwitchToThreadPool();
                var url = apiEndpoint.Url.Combine(API_POST_INFO);
                using var infos = new PooledList<MajNetChartInfo>(chartIds.Length);
                var taskCount = (int)Math.Ceiling(chartIds.Length / (float)INFO_BATCH_SIZE);
                var tasks = new Task<MajNetChartInfo[]>[taskCount];
                var taskIdCounter = 0;
                var gate = new SemaphoreSlim(MaxConcurrency, MaxConcurrency);
                Parallel.For(0, taskCount, i =>
                {
                    var taskId = Interlocked.Increment(ref taskIdCounter) - 1;
                    tasks[taskId] = Task.Run(async () =>
                    {
                        gate.Wait(token);
                        try
                        {
                            var offset = taskId * INFO_BATCH_SIZE;
                            var count = Math.Min(INFO_BATCH_SIZE, chartIds.Length - offset);
                            var json = SerializeChartIds(chartIds.Span.Slice(offset, count), out var idCount);
                            if (idCount == 0)
                            {
                                return Array.Empty<MajNetChartInfo>();
                            }
                            var batch = default(MajNetChartInfo[]);
                            for (var i = 0; i < MajEnv.HttpRequestMaxRetry; i++)
                            {
                                var rsp = await PostAsync(url, CreateJsonContent(json), token);
                                var e = default(Exception?);
                                if (rsp.IsSuccessfully && rsp.TryDeserialize<MajNetChartInfo[]>(out batch, out e) && batch is not null)
                                {
                                    break;
                                }
                                batch = null;
                                MajDebug.LogError(LOG_TAG, $"[Online] Failed to get chart info: {e?.Message ?? rsp.StatusCode?.ToString() ?? "Unknown error"}");
                                if (rsp.ErrorCode == HttpErrorCode.Canceled || rsp.StatusCode is not null)
                                {
                                    break;
                                }
                            }
                            if (batch is null)
                            {
                                return Array.Empty<MajNetChartInfo>();
                            }
                            return batch;
                        }
                        finally
                        {
                            gate.Release();
                        }
                    });
                });
                await Task.WhenAll(tasks);
                token.ThrowIfCancellationRequested();
                for (var i = 0; i < tasks.Length; i++)
                {
                    var batch = tasks[i].Result;
                    if (batch.Length == 0)
                    {
                        return null;
                    }
                    infos.AddRange(batch.AsSpan());
                }

                return infos.ToArray();
            }
            /// <summary>Fetches the metadata, files and level hashes of one chart from <c>GET maichart/{chartId}/info</c>.</summary>
            /// <param name="apiEndpoint">The endpoint serving the chart.</param>
            /// <param name="chartId">The chart identifier.</param>
            /// <param name="token">The token canceling the request.</param>
            /// <returns>The chart info, or null when the endpoint does not provide the chart or the request failed.</returns>
            public static async ValueTask<MajNetChartInfo?> GetInfoAsync(ApiEndpoint apiEndpoint, string chartId, CancellationToken token = default)
            {
                await UniTask.SwitchToThreadPool();
                var uri = BuildChartUri(apiEndpoint, API_GET_INFO, chartId);
                for (var i = 0; i < MajEnv.HttpRequestMaxRetry; i++)
                {
                    var rsp = await GetAsync(uri, token);
                    var exception = default(Exception?);
                    if (rsp.IsSuccessfully && rsp.TryDeserialize<MajNetChartInfo>(out var info, out exception) && info is not null)
                    {
                        return info;
                    }
                    MajDebug.LogError(LOG_TAG, $"[Online] Failed to get chart info: {exception?.Message ?? rsp.StatusCode?.ToString() ?? "Unknown error"}");
                    if (!ShouldRetry(rsp))
                    {
                        break;
                    }
                }
                return null;
            }
            /// <summary>
            /// Fetches the charts that were uploaded, modified or deleted within a time range from
            /// <c>GET maichart/changes</c>, so a cached chart list is updated without reading the whole list again.
            /// </summary>
            /// <param name="apiEndpoint">The endpoint serving the charts.</param>
            /// <param name="from">
            /// The start of the range, inclusive, normally the <see cref="MajNetChartChanges.To"/> of the previous query; a
            /// moment of unspecified kind is read as UTC, as the server does.
            /// </param>
            /// <param name="to">The end of the range, exclusive, or null for the current time of the server.</param>
            /// <param name="token">The token canceling the request.</param>
            /// <returns>
            /// The response of the last attempt, deserializable to the changes when it succeeded. A server without the API
            /// answers 404, and one whose current time is earlier than <paramref name="from"/> answers 400; an unreachable
            /// server gives no status code.
            /// </returns>
            public static async ValueTask<EndpointResponse<MajNetChartChanges>> GetChangesAsync(ApiEndpoint apiEndpoint, DateTime from, DateTime? to = null, CancellationToken token = default)
            {
                await UniTask.SwitchToThreadPool();
                var uriBuilder = new UriBuilder(apiEndpoint.Url.Combine(API_GET_CHANGES));
                uriBuilder.Query = to is { } end
                    ? $"from={FormatChangesQueryTime(from)}&to={FormatChangesQueryTime(end)}"
                    : $"from={FormatChangesQueryTime(from)}";
                var uri = uriBuilder.Uri;
                var rsp = default(EndpointResponse);

                for (var i = 0; i < MajEnv.HttpRequestMaxRetry; i++)
                {
                    rsp = await GetAsync(uri, token);
                    var e = default(Exception?);
                    if (rsp.IsSuccessfully && rsp.TryDeserialize<MajNetChartChanges>(out var changes, out e) && changes is not null)
                    {
                        break;
                    }
                    MajDebug.LogError(LOG_TAG, $"[Online] Failed to get chart changes: {e?.Message ?? rsp.StatusCode?.ToString() ?? "Unknown error"}");
                    if (!ShouldRetry(rsp))
                    {
                        break;
                    }
                }

                return new EndpointResponse<MajNetChartChanges>(rsp);
            }
            /// <summary>Gets whether a failed chart request is worth another attempt: it was not canceled and the server did not refuse it with a status code.</summary>
            /// <param name="rsp">The response that could not be used.</param>
            /// <returns>True for a timeout, an unreachable server or a successful response whose body could not be read.</returns>
            private static bool ShouldRetry(EndpointResponse rsp)
            {
                return rsp.ErrorCode != HttpErrorCode.Canceled && (rsp.IsSuccessfully || rsp.StatusCode is null);
            }
            /// <summary>Formats a moment for the query of <c>GET maichart/changes</c>.</summary>
            /// <param name="moment">The moment; one of unspecified kind is taken to be UTC already.</param>
            /// <returns>The moment in UTC as ISO 8601 with milliseconds, which needs no escaping in a query.</returns>
            private static string FormatChangesQueryTime(DateTime moment)
            {
                var utc = moment.Kind == DateTimeKind.Local ? moment.ToUniversalTime() : moment;
                return utc.ToString(CHANGES_QUERY_TIME_FORMAT, CultureInfo.InvariantCulture);
            }
            /// <summary>Writes chart identities as the JSON array body of <c>POST maichart/info</c>, skipping blank identities.</summary>
            /// <param name="chartIds">The chart identities of one batch.</param>
            /// <param name="idCount">Set to the number of identities written.</param>
            /// <returns>The JSON array.</returns>
            private static string SerializeChartIds(ReadOnlySpan<string?> chartIds, out int idCount)
            {
                idCount = 0;
                using var writer = new System.IO.StringWriter();
                using (var json = new JsonTextWriter(writer))
                {
                    json.WriteStartArray();
                    foreach (var id in chartIds)
                    {
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            continue;
                        }
                        json.WriteValue(id);
                        idCount++;
                    }
                    json.WriteEndArray();
                }
                return writer.ToString();
            }
            /// <summary>Builds the URI of a chart API.</summary>
            /// <param name="endpoint">The endpoint serving the chart.</param>
            /// <param name="template">The route, formatted with the chart identifier.</param>
            /// <param name="chartId">The chart identifier, a GUID.</param>
            /// <returns>The URI.</returns>
            /// <exception cref="FormatException"><paramref name="chartId"/> is not a GUID.</exception>
            private static Uri BuildChartUri(ApiEndpoint endpoint, string template, string chartId)
            {
                using var sb = ZString.CreateStringBuilder(true);
                sb.AppendFormat(template, Guid.Parse(chartId));

                return new Uri(endpoint.Url, sb.ToString());
            }
        }
    }
}
