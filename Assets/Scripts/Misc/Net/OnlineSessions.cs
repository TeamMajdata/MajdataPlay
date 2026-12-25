using Cysharp.Threading.Tasks;
using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Owns the endpoint sessions and coordinates their shared game lifecycle.</summary>
    internal sealed class OnlineSessions : IDisposable
    {
        /// <summary>The tag of the log messages of the online APIs.</summary>
        private const string LOG_TAG = "Network";

        /// <summary>Creates handlers over the game transport with a session-specific cookie policy.</summary>
        private readonly Func<CookieContainer?, HttpMessageHandler> _createHandler;

        /// <summary>The anonymous channel used after a file redirect.</summary>
        private readonly HttpClient _downloads;

        /// <summary>Whether this registry has released its shared download channel.</summary>
        private bool _disposed;

        /// <summary>Sessions by endpoint instance. Hold the dictionary lock only for lookups, resets and snapshots.</summary>
        private readonly Dictionary<ApiEndpoint, ApiEndpointContext> _contexts = new();

        /// <summary>Creates endpoint sessions that share a transport without sharing player identities.</summary>
        /// <param name="createHandler">Creates a handler with manual redirects and the supplied cookie store, or no cookies for null.</param>
        public OnlineSessions(Func<CookieContainer?, HttpMessageHandler> createHandler)
        {
            _createHandler = createHandler;
            _downloads = MajEnv.CreateHttpClient(createHandler(null));
        }

        /// <summary>
        /// Revalidates the machine registration and the login of every endpoint that reports them, so a session that expired
        /// on the server is no longer treated as alive.
        /// </summary>
        /// <param name="token">The token canceling the requests.</param>
        /// <returns>A task that completes when every endpoint was checked.</returns>
        public async ValueTask HeartbeatAsync(CancellationToken token = default)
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
        public bool IsLoggedIn(ApiEndpoint endpoint)
        {
            return FindContext(endpoint)?.IsLoggedIn == true;
        }

        /// <summary>Checks whether a player chose a sign-in method, even if the session expired.</summary>
        /// <param name="endpoint">The configured server.</param>
        /// <returns>Whether the results scene can offer score submission.</returns>
        public bool HasSignInMethod(ApiEndpoint endpoint)
        {
            return FindContext(endpoint) is { AuthMethod: not NetAuthMethodOption.None };
        }

        /// <summary>Ends player sessions without discarding cabinet registrations.</summary>
        /// <param name="token">Cancels remote logout. Local credentials are always reset.</param>
        /// <returns>A task completing when all local account state has been reset.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the remote requests.</exception>
        public async ValueTask LogoutAllAsync(CancellationToken token = default)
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
                        ReplacePlayerSession(context);
                    }
                }
            }
            token.ThrowIfCancellationRequested();
        }

        /// <summary>Retires the player's HTTP channels even if the server never acknowledged logout.</summary>
        /// <param name="previous">The session that held the account when logout began.</param>
        private void ReplacePlayerSession(ApiEndpointContext previous)
        {
            var endpoint = previous.Endpoint;
            lock (_contexts)
            {
                if (!_contexts.TryGetValue(endpoint, out var current) || current != previous)
                {
                    // Another reset already removed this session and owns its disposal.
                    return;
                }
                var guest = new ApiEndpointContext(endpoint, _createHandler, _downloads);
                guest.ResetAccount();
                guest.RestoreCabinet(previous);
                _contexts[endpoint] = guest;
            }
            previous.Dispose();
        }

        /// <summary>
        /// Drops every cached response, so the next requests reach the server. Requests still running are not cached when
        /// they complete.
        /// </summary>
        public void ClearResponseCache()
        {
            lock (_contexts)
            {
                foreach (var context in _contexts.Values)
                {
                    context.ClearResponseCache();
                }
            }
        }

        /// <summary>Gets or starts the session for one configured endpoint instance.</summary>
        /// <param name="endpoint">The endpoint whose session is needed.</param>
        /// <returns>The current player session until logout or endpoint reinitialization.</returns>
        /// <exception cref="ArgumentNullException">The endpoint is null.</exception>
        /// <exception cref="ArgumentException">The API root is invalid.</exception>
        /// <exception cref="ObjectDisposedException">The game has released the registry.</exception>
        internal ApiEndpointContext GetContext(ApiEndpoint endpoint)
        {
            lock (_contexts)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(OnlineSessions));
                }
                if (!_contexts.TryGetValue(endpoint, out var context))
                {
                    context = new ApiEndpointContext(endpoint, _createHandler, _downloads);
                    _contexts.Add(endpoint, context);
                }
                return context;
            }
        }

        /// <summary>Reads an existing session without adding a guest endpoint to logout or heartbeat requests.</summary>
        /// <param name="endpoint">The endpoint to look up.</param>
        /// <returns>The session, or null if the endpoint has not been used.</returns>
        /// <exception cref="ArgumentNullException">The endpoint is null.</exception>
        internal ApiEndpointContext? FindContext(ApiEndpoint endpoint)
        {
            lock (_contexts)
            {
                return _contexts.TryGetValue(endpoint, out var context) ? context : null;
            }
        }

        /// <summary>Cancels scene-owned requests without interrupting background recommendations.</summary>
        public void CancelForegroundRequests()
        {
            using var contexts = new PooledList<ApiEndpointContext>();
            CopyContexts(contexts);
            foreach (var context in contexts)
            {
                context.CancelForegroundRequests();
            }
        }

        /// <summary>Retires the previous sessions and their cached responses when settings are reloaded.</summary>
        public void Reset()
        {
            using var previous = new PooledList<ApiEndpointContext>();
            lock (_contexts)
            {
                foreach (var context in _contexts.Values)
                {
                    previous.Add(context);
                }
                _contexts.Clear();
            }
            // Disposing a client can trigger callbacks. Do not hold the registry lock while they run.
            foreach (var context in previous)
            {
                context.Dispose();
            }
        }

        /// <summary>Closes both channels of every session and the anonymous download client.</summary>
        public void Dispose()
        {
            lock (_contexts)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
            }
            Reset();
            _downloads.Dispose();
        }

        /// <summary>Snapshots the active sessions before issuing requests without holding the registry lock.</summary>
        /// <param name="buffer">The list receiving the contexts.</param>
        private void CopyContexts(PooledList<ApiEndpointContext> buffer)
        {
            lock (_contexts)
            {
                foreach (var context in _contexts.Values)
                {
                    buffer.Add(context);
                }
            }
        }
    }
}
