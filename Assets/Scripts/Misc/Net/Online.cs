using Cysharp.Threading.Tasks;
using MajdataPlay.Buffers;
using MajdataPlay.Collections;
using MajdataPlay.Diagnostics;
using MajdataPlay.Net.Models;
using ServerInfo = MajdataNet.Client.Models.ServerInfo;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>
    /// Accesses the APIs of the online servers. The APIs are grouped like the routes of the server:
    /// <see cref="AccountSession"/> for <c>account/*</c> and <c>avatar/*</c>, <see cref="MachineSession"/> for <c>machine/*</c>,
    /// <see cref="MaiChart"/> for <c>maichart/*</c> and <see cref="Recommend"/> for <c>recommend/*</c>.
    /// The login and machine registration state of every endpoint and the cached responses are shared by the groups.
    /// </summary>
    internal static partial class Online
    {
        private const int MaxConcurrency = 32;
        /// <summary>The tag of the log messages of the online APIs.</summary>
        private const string LOG_TAG = "Network";

        // Declared before the serializer: static initializers run in textual order.
        /// <summary>The JSON settings of request and response bodies: camel case names, replacing default collections.</summary>
        private static readonly JsonSerializerSettings _defaultJsonSerializerSettings = new()
        {
            ContractResolver = new DefaultContractResolver
            {
                NamingStrategy = new CamelCaseNamingStrategy()
            },
            ObjectCreationHandling = ObjectCreationHandling.Replace
        };
        /// <summary>The JSON serializer created from <see cref="_defaultJsonSerializerSettings"/>.</summary>
        private static readonly JsonSerializer _defaultJsonSerializer = JsonSerializer.Create(_defaultJsonSerializerSettings);

        /// <summary>Sessions by endpoint instance. Hold the dictionary lock only for lookups, resets and snapshots.</summary>
        private static readonly Dictionary<ApiEndpoint, ApiEndpointContext> s_contexts = new();

        // Declared before the caches: static initializers run in textual order.
        /// <summary>How long a response read from a server is reused.</summary>
        private static readonly TimeSpan s_responseTimeToLive = TimeSpan.FromSeconds(MajEnv.ONLINE_RESPONSE_CACHE_TTL_SEC);
        /// <summary>The responses of <c>GET maichart/{chartId}/interactsum</c>, by request URI.</summary>
        private static readonly TtlCache<Uri, MajNetChartInteractSummary> s_interactSummaries = new(s_responseTimeToLive);
        /// <summary>The responses of <c>GET maichart/{chartId}/comments</c>, by request URI, which holds the order and the page.</summary>
        private static readonly TtlCache<Uri, MajNetCommentPage> s_commentPages = new(s_responseTimeToLive);
        /// <summary>The responses of <c>GET maiscore/leaderboard/chart/by-id/{chartId}</c>, by request URI.</summary>
        private static readonly TtlCache<Uri, MajNetSongScoreInfo> s_scoreInfos = new(s_responseTimeToLive);

        /// <summary>
        /// Revalidates the machine registration and the login of every endpoint that reports them, so a session that expired
        /// on the server is no longer treated as alive.
        /// </summary>
        /// <param name="token">The token canceling the requests.</param>
        /// <returns>A task that completes when every endpoint was checked.</returns>
        public static async ValueTask HeartbeatAsync(CancellationToken token = default)
        {
            using var rentedBuffer = new PooledList<ApiEndpointContext>();
            await UniTask.SwitchToThreadPool();
            MajDebug.LogDebug(LOG_TAG, "[Online] Heartbeat executing");
            CopyContexts(rentedBuffer);
            foreach (var context in rentedBuffer)
            {
                if (context.Machine.IsRegistered is true)
                {
                    try
                    {
                        await context.Machine.RevalidateAsync(token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception e)
                    {
                        MajDebug.LogException(LOG_TAG, e);
                    }
                }
                if (context.IsLoggedIn)
                {
                    try
                    {
                        await context.Account.GetProfileAsync(token, onlyIfLoggedIn: true);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception e)
                    {
                        MajDebug.LogException(LOG_TAG, e);
                    }
                }
            }
            MajDebug.LogDebug(LOG_TAG, "[Online] Heartbeat has been completed");
        }
        /// <summary>Checks login state without enrolling a guest endpoint.</summary>
        /// <param name="endpoint">The configured server.</param>
        /// <returns>Whether a player is signed in.</returns>
        public static bool IsLoggedIn(ApiEndpoint endpoint)
        {
            return FindContext(endpoint)?.IsLoggedIn == true;
        }

        /// <summary>Checks whether a player chose a sign-in method, even if the session expired.</summary>
        /// <param name="endpoint">The configured server.</param>
        /// <returns>Whether the results scene can offer score submission.</returns>
        public static bool HasSignInMethod(ApiEndpoint endpoint)
        {
            return FindContext(endpoint) is { AuthMethod: not NetAuthMethodOption.None };
        }

        /// <summary>Ends player sessions without discarding cabinet registrations.</summary>
        /// <param name="token">Cancels remote logout. Local credentials are always reset.</param>
        /// <returns>A task completing when all local account state has been reset.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the remote requests.</exception>
        public static async ValueTask LogoutAllAsync(CancellationToken token = default)
        {
            await UniTask.SwitchToThreadPool();
            using var contexts = new PooledList<ApiEndpointContext>();
            CopyContexts(contexts);
            foreach (var context in contexts)
            {
                using (await context.LockAsync())
                {
                    try
                    {
                        if (!token.IsCancellationRequested && (context.IsLoggedIn || context.AuthMethod != NetAuthMethodOption.None))
                        {
                            var result = await context.Client.Account.LogoutAsync(token).ConfigureAwait(false);
                            if (!result.IsSuccess)
                            {
                                MajDebug.LogWarning(LOG_TAG, $"[Online] Logout failed. Status={result.StatusCode}, error={result.Error?.Kind}");
                            }
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        // Finish resetting all accounts before observing cancellation.
                    }
                    catch (ObjectDisposedException)
                    {
                        // Endpoint replacement already discarded the server session.
                    }
                    finally
                    {
                        context.ResetAccount();
                    }
                }
            }
            token.ThrowIfCancellationRequested();
        }

        /// <summary>Fetches the identity of the server behind an endpoint from <c>GET info</c>.</summary>
        /// <param name="apiEndpoint">The endpoint, which may be one of several addresses of the server, such as a reverse proxy.</param>
        /// <param name="token">The token canceling the request.</param>
        /// <returns>The server identity, or null when the request failed, for example because the server does not provide the API.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public static async ValueTask<ServerInfo?> GetServerInfoAsync(ApiEndpoint apiEndpoint, CancellationToken token = default)
        {
            var server = GetContext(apiEndpoint).Client.Server;
            var result = await OnlineRequest.ReadAsync(server.GetInfoAsync, token).ConfigureAwait(false);
            return result.Value;
        }

        /// <summary>
        /// Drops every cached response, so the next requests reach the server. Requests still running are not cached when
        /// they complete.
        /// </summary>
        public static void ClearResponseCache()
        {
            s_interactSummaries.Clear();
            s_commentPages.Clear();
            s_scoreInfos.Clear();
        }

        #region Internal method
        /// <summary>Sends a GET request and wraps its outcome; transport failures, timeouts and cancellations become unsuccessful responses.</summary>
        /// <param name="uri">The requested URI.</param>
        /// <param name="token">The token canceling the request.</param>
        /// <param name="client">The client sending the request; <see cref="MajEnv.SharedHttpClient"/> when null.</param>
        /// <returns>The response; never throws.</returns>
        private static async ValueTask<EndpointResponse> GetAsync(Uri uri, CancellationToken token = default, HttpClient? client = null)
        {
            try
            {
                client ??= MajEnv.SharedHttpClient;
                var rsp = await client.GetAsync(uri, token);
                var buffer = await rsp.Content.ReadAsByteArrayAsync();
                return CreateResponse(HttpMethod.Get, uri, rsp, buffer);
            }
            catch (OperationCanceledException)
            {
                return CreateCanceledResponse(HttpMethod.Get, uri, token);
            }
            catch (Exception e)
            {
                return CreateUnreachableResponse(HttpMethod.Get, uri, e);
            }
        }
        /// <summary>Sends a POST request without a body.</summary>
        /// <param name="uri">The requested URI.</param>
        /// <param name="token">The token canceling the request.</param>
        /// <returns>The response; never throws.</returns>
        private static ValueTask<EndpointResponse> PostAsync(Uri uri, CancellationToken token = default)
        {
            return PostAsync(uri, null, token);
        }
        /// <summary>Sends a POST request.</summary>
        /// <param name="uri">The requested URI.</param>
        /// <param name="content">The body, which the request disposes; an empty JSON body when null.</param>
        /// <param name="token">The token canceling the request.</param>
        /// <param name="client">The client sending the request; <see cref="MajEnv.SharedHttpClient"/> when null.</param>
        /// <returns>The response; never throws.</returns>
        private static ValueTask<EndpointResponse> PostAsync(Uri uri, HttpContent? content, CancellationToken token = default, HttpClient? client = null)
        {
            return SendAsync(HttpMethod.Post, uri, content, token, client);
        }
        /// <summary>Sends a request with a body and wraps its outcome; transport failures, timeouts and cancellations become unsuccessful responses.</summary>
        /// <param name="method">The HTTP method.</param>
        /// <param name="uri">The requested URI.</param>
        /// <param name="content">The body, which the request disposes; an empty JSON body when null.</param>
        /// <param name="token">The token canceling the request.</param>
        /// <param name="client">The client sending the request; <see cref="MajEnv.SharedHttpClient"/> when null.</param>
        /// <returns>The response; never throws.</returns>
        private static async ValueTask<EndpointResponse> SendAsync(HttpMethod method, Uri uri, HttpContent? content, CancellationToken token = default, HttpClient? client = null)
        {
            try
            {
                client ??= MajEnv.SharedHttpClient;
                using var request = new HttpRequestMessage(method, uri)
                {
                    Content = content ?? new StringContent(string.Empty, Encoding.UTF8, "application/json")
                };
                using var rsp = await client.SendAsync(request, token);
                var buffer = await rsp.Content.ReadAsByteArrayAsync();
                return CreateResponse(method, uri, rsp, buffer);
            }
            catch (OperationCanceledException)
            {
                return CreateCanceledResponse(method, uri, token);
            }
            catch (Exception e)
            {
                return CreateUnreachableResponse(method, uri, e);
            }
        }
        /// <summary>Wraps a response that reached the client, successful for a status code from 200 to 299.</summary>
        /// <param name="method">The HTTP method, for the log.</param>
        /// <param name="uri">The requested URI.</param>
        /// <param name="rsp">The HTTP response.</param>
        /// <param name="buffer">The body of the response.</param>
        /// <returns>The wrapped response.</returns>
        private static EndpointResponse CreateResponse(HttpMethod method, Uri uri, HttpResponseMessage rsp, byte[] buffer)
        {
            var isSuccessful = ((int)rsp.StatusCode).InRange(200, 299);
            var epRsp = new EndpointResponse(buffer, _defaultJsonSerializer, _defaultJsonSerializerSettings)
            {
                Endpoint = uri,
                IsSuccessfully = isSuccessful,
                IsDeserializable = isSuccessful,
                ErrorCode = isSuccessful ? HttpErrorCode.NoError : HttpErrorCode.Unsuccessful,
                StatusCode = rsp.StatusCode,
                Headers = rsp.Headers.ToDictionary(kv => kv.Key.ToLower(), kv => kv.Value),
                Message = isSuccessful ? "Ok" : string.Empty
            };
            if (isSuccessful)
            {
                MajDebug.LogDebug(LOG_TAG, $"[Online][{method}] {uri}\n{epRsp}");
            }
            else
            {
                MajDebug.LogError(LOG_TAG, $"[Online][{method}] {uri} - Unsuccessful\n{epRsp}");
            }
            return epRsp;
        }
        /// <summary>Wraps a request that was canceled by its token or timed out.</summary>
        /// <param name="method">The HTTP method, for the log.</param>
        /// <param name="uri">The requested URI.</param>
        /// <param name="token">The token of the request, which tells a cancellation from a timeout.</param>
        /// <returns>An unsuccessful response with <see cref="HttpErrorCode.Canceled"/> or <see cref="HttpErrorCode.Timeout"/>.</returns>
        private static EndpointResponse CreateCanceledResponse(HttpMethod method, Uri uri, CancellationToken token)
        {
            var errorCode = HttpErrorCode.Timeout;
            if (token.IsCancellationRequested)
            {
                errorCode = HttpErrorCode.Canceled;
                MajDebug.LogError(LOG_TAG, $"[Online][{method}] {uri} - Canceled");
            }
            else
            {
                MajDebug.LogError(LOG_TAG, $"[Online][{method}] {uri} - Timeout");
            }
            return new EndpointResponse(Array.Empty<byte>(), _defaultJsonSerializer, _defaultJsonSerializerSettings)
            {
                Endpoint = uri,
                IsSuccessfully = false,
                IsDeserializable = false,
                ErrorCode = errorCode,
                StatusCode = null,
                Message = string.Empty
            };
        }
        /// <summary>Wraps a request that failed before a response arrived.</summary>
        /// <param name="method">The HTTP method, for the log.</param>
        /// <param name="uri">The requested URI.</param>
        /// <param name="e">The failure.</param>
        /// <returns>An unsuccessful response with <see cref="HttpErrorCode.Unreachable"/>.</returns>
        private static EndpointResponse CreateUnreachableResponse(HttpMethod method, Uri uri, Exception e)
        {
            MajDebug.LogError(LOG_TAG, $"[Online][{method}] {uri} - Unknown Error\n{e}");
            return new EndpointResponse(Array.Empty<byte>(), _defaultJsonSerializer, _defaultJsonSerializerSettings)
            {
                Endpoint = uri,
                IsSuccessfully = false,
                IsDeserializable = false,
                ErrorCode = HttpErrorCode.Unreachable,
                StatusCode = null,
                Message = e.ToString()
            };
        }
        /// <summary>Serializes a request body with the camel case names the server expects.</summary>
        /// <typeparam name="T">The type of the value.</typeparam>
        /// <param name="value">The value to serialize.</param>
        /// <returns>A task returning the JSON text.</returns>
        private static Task<string> SerializeJsonAsync<T>(T value)
        {
            return Serializer.Json.SerializeAsync(value, _defaultJsonSerializer);
        }
        /// <summary>Wraps JSON text as a request body; a request disposes its body, so every attempt needs a new one.</summary>
        /// <param name="json">The JSON text.</param>
        /// <returns>The body.</returns>
        private static StringContent CreateJsonContent(string json)
        {
            return new StringContent(json, Encoding.UTF8, "application/json");
        }
        /// <summary>Gets or starts the session for one configured endpoint instance.</summary>
        /// <param name="endpoint">The endpoint whose session is needed.</param>
        /// <returns>The same context for every use of this instance until the endpoints are reinitialized.</returns>
        /// <exception cref="ArgumentNullException">The endpoint is null.</exception>
        internal static ApiEndpointContext GetContext(ApiEndpoint endpoint)
        {
            lock (s_contexts)
            {
                if (!s_contexts.TryGetValue(endpoint, out var context))
                {
                    context = new ApiEndpointContext(endpoint);
                    s_contexts.Add(endpoint, context);
                }
                return context;
            }
        }

        /// <summary>Reads an existing session without adding a guest endpoint to logout or heartbeat requests.</summary>
        /// <param name="endpoint">The endpoint to look up.</param>
        /// <returns>The session, or null if the endpoint has not been used.</returns>
        /// <exception cref="ArgumentNullException">The endpoint is null.</exception>
        internal static ApiEndpointContext? FindContext(ApiEndpoint endpoint)
        {
            lock (s_contexts)
            {
                return s_contexts.TryGetValue(endpoint, out var context) ? context : null;
            }
        }

        /// <summary>Discards the previous sessions and their cached responses when the endpoints are initialized.</summary>
        internal static void ResetEndpointContexts()
        {
            lock (s_contexts)
            {
                // A view can still hold its session while the configured endpoints are replaced.
                foreach (var context in s_contexts.Values)
                {
                    context.Dispose();
                }
                s_contexts.Clear();
            }
            ClearResponseCache();
        }

        /// <summary>Snapshots the active sessions before issuing requests without holding the registry lock.</summary>
        /// <param name="buffer">The list receiving the contexts.</param>
        private static void CopyContexts(PooledList<ApiEndpointContext> buffer)
        {
            lock (s_contexts)
            {
                foreach (var context in s_contexts.Values)
                {
                    buffer.Add(context);
                }
            }
        }
        #endregion
    }
}
