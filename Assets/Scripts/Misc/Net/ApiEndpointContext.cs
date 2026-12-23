using MajdataPlay.Collections;
using MajdataNet.Client;
using MajdataNet.Client.Models;
using Nito.AsyncEx;
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Holds the transient account and machine state of one endpoint for the current run.</summary>
    internal sealed class ApiEndpointContext : IDisposable
    {
        /// <summary>How long player-specific chart responses remain reusable.</summary>
        private static readonly TimeSpan s_cacheLifetime = TimeSpan.FromSeconds(MajEnv.ONLINE_RESPONSE_CACHE_TTL_SEC);

        /// <summary>Gets the votes and counts for charts in this session.</summary>
        internal TtlCache<Guid, InteractionSummary> Summaries { get; } = new(s_cacheLifetime);

        /// <summary>Gets the discussion pages for this player and server.</summary>
        internal TtlCache<(Guid ChartId, CommentSort Sort, int Page), CommentPage> CommentPages { get; } = new(s_cacheLifetime);

        /// <summary>Gets the leaderboards by chart identifier in this session.</summary>
        internal TtlCache<Guid, ChartLeaderboard> Leaderboards { get; } = new(s_cacheLifetime);

        /// <summary>The requests that leave with the list scene.</summary>
        internal OnlineChannel Foreground { get; }

        /// <summary>The same authenticated handler with independent request cancellation.</summary>
        internal OnlineChannel Background { get; }

        /// <summary>Prevents late responses from reviving a retired endpoint.</summary>
        private volatile bool _disposed;

        /// <summary>The private cookie jar for one player on this endpoint.</summary>
        private readonly CookieContainer _cookies = new();

        /// <summary>Serializes requests that change the session or machine registration.</summary>
        private readonly AsyncLock _lock = new();

        /// <summary>Publishes the login state to the UI and background consumers.</summary>
        private volatile bool _isLoggedIn;

        /// <summary>Gets the configuration used to connect and restore the original credentials.</summary>
        public ApiEndpoint Endpoint { get; }

        /// <summary>Gets the SDK for this endpoint, including its complete API path prefix.</summary>
        public MajdataNetClient Client { get; }

        /// <summary>Gets whether the server has confirmed a login that has not expired.</summary>
        public bool IsLoggedIn => !_disposed && _isLoggedIn;

        /// <summary>Gets the sign-in method selected for this session.</summary>
        public NetAuthMethodOption AuthMethod { get; private set; }

        /// <summary>Gets the last sign-in name, which can differ from the account username.</summary>
        public string? AuthUsername { get; private set; }

        /// <summary>Gets the password for the current sign-in form.</summary>
        public string? AuthPassword { get; private set; }

        /// <summary>Gets the account name used to identify the player in rankings.</summary>
        public string Username { get; private set; } = string.Empty;

        /// <summary>Gets the display name, falling back to the account name.</summary>
        public string Nickname { get; private set; } = string.Empty;

        /// <summary>Gets the downloaded avatar to display on the main thread.</summary>
        public Sprite? Avatar { get; private set; }

        /// <summary>Gets the public catalog and this player's recommendations.</summary>
        public ChartCatalog Catalog { get; }

        /// <summary>Gets the player operations sharing the cabinet and account cookies.</summary>
        public AccountSession Account { get; }

        /// <summary>Gets the machine registration shared by QR sign-in and heartbeat.</summary>
        public MachineSession Machine { get; }

        /// <summary>Starts a signed-out session with the configured credentials.</summary>
        /// <param name="endpoint">The configuration of this endpoint.</param>
        /// <param name="createHandler">Wraps the shared transport with this session's private cookie store.</param>
        /// <param name="downloads">The shared anonymous client owned by the registry.</param>
        /// <exception cref="ArgumentException">The endpoint is not a valid SDK API root.</exception>
        public ApiEndpointContext(ApiEndpoint endpoint, Func<CookieContainer, HttpMessageHandler> createHandler, HttpClient downloads)
        {
            Endpoint = endpoint;
            var handler = createHandler(_cookies);
            Foreground = new OnlineChannel(handler, disposeHandler: true);
            Background = new OnlineChannel(handler, disposeHandler: false);
            try
            {
                Client = new MajdataNetClient(endpoint.Url, Foreground.Client, Background.Client, downloads);
            }
            catch
            {
                Background.Dispose();
                Foreground.Dispose();
                throw;
            }
            Catalog = new ChartCatalog(this);
            Account = new AccountSession(this);
            Machine = new MachineSession(this);
            AuthUsername = endpoint.Username;
            AuthPassword = endpoint.Password;
        }

        /// <summary>Records a server login check and drops user-specific responses when the login changes.</summary>
        /// <param name="isLoggedIn">Whether the server still recognizes the account.</param>
        public void SetLoggedIn(bool isLoggedIn)
        {
            if (_disposed && isLoggedIn)
            {
                return;
            }
            if (!isLoggedIn)
            {
                Avatar = null;
                Username = string.Empty;
                Nickname = string.Empty;
            }
            if (_isLoggedIn != isLoggedIn)
            {
                _isLoggedIn = isLoggedIn;
                ClearResponseCache();
            }
        }

        /// <summary>Invalidates this account's cached responses and any loads still in flight.</summary>
        public void ClearResponseCache()
        {
            Summaries.Clear();
            CommentPages.Clear();
            Leaderboards.Clear();
        }

        /// <summary>Records how the player signed in without overwriting the configured credentials.</summary>
        /// <param name="method">The method used by the login scene.</param>
        /// <param name="username">The submitted username or email for a password login.</param>
        /// <param name="password">The submitted password for a password login.</param>
        public void SetAuthentication(NetAuthMethodOption method, string? username = null, string? password = null)
        {
            AuthMethod = method;
            if (method == NetAuthMethodOption.Plain)
            {
                AuthUsername = username;
                AuthPassword = password;
            }
        }

        /// <summary>Updates the identity and avatar together after the login scene loads the profile.</summary>
        /// <param name="profile">The account profile, or null when unavailable.</param>
        /// <param name="avatar">The downloaded avatar, or null when unavailable.</param>
        public void SetProfile(UserProfile? profile, Sprite? avatar)
        {
            if (!IsLoggedIn)
            {
                return;
            }
            var fallback = AuthMethod == NetAuthMethodOption.Plain && AuthUsername is { Length: > 0 } name
                ? name
                : "???";
            Username = profile?.Username ?? fallback;
            Nickname = profile?.Nickname is { Length: > 0 } nickname ? nickname : Username;
            Avatar = avatar;
        }

        /// <summary>Transfers only the cabinet registration into a fresh, signed-out SDK session.</summary>
        /// <param name="previous">The retiring session for this same API root.</param>
        internal void RestoreCabinet(ApiEndpointContext previous)
        {
            if (Client.ApiRoot != previous.Client.ApiRoot)
            {
                return;
            }
            Machine.IsSupported = previous.Machine.IsSupported;
            Machine.IsRegistered = previous.Machine.IsRegistered;
            if (Machine.IsRegistered != true)
            {
                return;
            }

            // The server refreshes cookies on ordinary responses. A late reply must only touch the old jar.
            foreach (Cookie cookie in previous._cookies.GetCookies(Client.ApiRoot))
            {
                if (cookie.Name is "machine-id" or "machine-token")
                {
                    _cookies.Add(Client.ApiRoot, cookie);
                }
            }
        }

        /// <summary>Forgets the session after explicit logout, retaining the machine registration.</summary>
        public void ResetAccount()
        {
            SetLoggedIn(false);
            AuthMethod = NetAuthMethodOption.None;
            Username = "???";
            Nickname = "???";
            AuthUsername = Endpoint.Username;
            AuthPassword = Endpoint.Password;
        }

        /// <summary>Clears a rejected login before a later request can use it.</summary>
        /// <param name="token">Cancels the wait for the session lock.</param>
        /// <returns>A task that completes after the account has been invalidated.</returns>
        /// <exception cref="OperationCanceledException">The wait was canceled.</exception>
        public async ValueTask ExpireLoginAsync(CancellationToken token)
        {
            using (await LockAsync(token))
            {
                SetLoggedIn(false);
            }
        }

        /// <summary>Cancels only the requests bound to the current scene.</summary>
        public void CancelForegroundRequests()
        {
            try
            {
                Foreground.CancelPendingRequests();
            }
            catch (ObjectDisposedException) when (_disposed)
            {
                // An endpoint reset already canceled all of this session's requests.
            }
        }

        /// <summary>Releases the SDK and forgets credentials entered during this session.</summary>
        public void Dispose()
        {
            _disposed = true;
            ResetAccount();
            ClearResponseCache();
            Client.Dispose();
            Background.Dispose();
            Foreground.Dispose();
        }

        /// <summary>Waits for exclusive access to the endpoint's network state.</summary>
        /// <param name="token">Cancels the wait.</param>
        /// <returns>A lease that releases the lock when disposed.</returns>
        /// <exception cref="OperationCanceledException">The wait was canceled.</exception>
        public AwaitableDisposable<IDisposable> LockAsync(CancellationToken token = default)
        {
            return _lock.LockAsync(token);
        }
    }
}
