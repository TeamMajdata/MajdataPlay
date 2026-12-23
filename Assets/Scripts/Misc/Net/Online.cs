using Cysharp.Threading.Tasks;
using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Owns the endpoint sessions and coordinates their shared game lifecycle.</summary>
    internal static class Online
    {
        /// <summary>The tag of the log messages of the online APIs.</summary>
        private const string LOG_TAG = "Network";

        /// <summary>Sessions by endpoint instance. Hold the dictionary lock only for lookups, resets and snapshots.</summary>
        private static readonly Dictionary<ApiEndpoint, ApiEndpointContext> s_contexts = new();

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

        /// <summary>
        /// Drops every cached response, so the next requests reach the server. Requests still running are not cached when
        /// they complete.
        /// </summary>
        public static void ClearResponseCache()
        {
            lock (s_contexts)
            {
                foreach (var context in s_contexts.Values)
                {
                    context.ClearResponseCache();
                }
            }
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
    }
}
