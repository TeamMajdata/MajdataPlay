using Cysharp.Threading.Tasks;
using MajdataNet.Client;
using MajdataNet.Client.Models;
using MajdataPlay.Diagnostics;
using MajdataPlay.Drawing;
using MajdataPlay.Utils;
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#if GODOT
using Sprite = Godot.Texture2D;
#else
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Coordinates player identity, sign-in feedback and personal data for one SDK session.</summary>
    internal sealed class AccountSession
    {
        /// <summary>The endpoint whose player state changes with this session.</summary>
        private readonly ApiEndpointContext _context;

        /// <summary>Connects the account operations to their endpoint state.</summary>
        /// <param name="context">The owner of the SDK client.</param>
        public AccountSession(ApiEndpointContext context)
        {
            _context = context;
        }

        /// <summary>Signs in once and resolves the server username, which can differ from the login email.</summary>
        /// <param name="username">The username or email supplied by the player.</param>
        /// <param name="password">The original password, transformed before submission.</param>
        /// <param name="token">Cancels the sign-in attempt.</param>
        /// <returns>Null on success, otherwise the localization key for the login scene.</returns>
        /// <exception cref="OperationCanceledException">The player canceled sign-in.</exception>
        public async ValueTask<string?> LoginAsync(string username, string password, CancellationToken token = default)
        {
            await UniTask.SwitchToThreadPool();
            using (await _context.LockAsync(token))
            {
                if (_context.IsLoggedIn)
                {
                    return null;
                }
                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)
                    || username == "YourUsername" || password == "YourUsername")
                {
                    return "MAJTEXT_ONLINE_USERNAME_OR_PASSWORD_UNSET";
                }

                var digest = await HashHelper.ComputeHashAsync(Encoding.UTF8.GetBytes(password));
                var credential = HashHelper.ToHexString(digest).Replace("-", string.Empty).ToLowerInvariant();
                var request = new LoginRequest(username, credential);
                var result = await _context.Client.Account.LoginAsync(request, token).ConfigureAwait(false);
                if (result.IsSuccess || (result.StatusCode == HttpStatusCode.Forbidden
                    && result.Error?.Code is ApiReturnCode.AlreadyLoggedIn or (ApiReturnCode)0))
                {
                    var profile = await ReadProfileAsync(token).ConfigureAwait(false);
                    if (profile is null)
                    {
                        return "MAJTEXT_LOGIN_UNKNOWN_ERROR";
                    }
                    _context.SetAuthentication(NetAuthMethodOption.Plain, username, password);
                    return null;
                }
                MajDebug.LogWarning("Network", $"[Login] Status={result.StatusCode}, error={result.Error?.Kind}, code={result.Error?.Code}");
                return GetFailureMessage(result);
            }
        }

        /// <summary>Maps current and pre-renumbering server codes to the existing player-facing messages.</summary>
        /// <param name="result">The rejected sign-in attempt.</param>
        /// <returns>The localization key for this failure.</returns>
        private static string GetFailureMessage(ApiResult result)
        {
            return result.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "MAJTEXT_ONLINE_USERNAME_OR_PASSWORD_INCORRECT",
                HttpStatusCode.MethodNotAllowed => "MAJTEXT_ONLINE_METHOD_NOT_ALLOWED",
                HttpStatusCode.Forbidden => result.Error?.Code switch
                {
                    ApiReturnCode.LoginFailedPendingVerification or (ApiReturnCode)11 => "MAJTEXT_ONLINE_ACCOUNT_PENDING_VERIFICATION",
                    ApiReturnCode.LoginFailedUserBanned or (ApiReturnCode)12 => "MAJTEXT_ONLINE_ACCOUNT_BANNED",
                    _ => "MAJTEXT_ONLINE_ACCESS_FORBIDDEN"
                },
                _ => result.Error?.Kind switch
                {
                    ApiErrorKind.Timeout => "MAJTEXT_LOGIN_CONNECT_TIMEOUT",
                    ApiErrorKind.Transport => "MAJTEXT_LOGIN_CONNECT_UNREACHABLE",
                    _ => "MAJTEXT_LOGIN_UNKNOWN_ERROR"
                }
            };
        }

        /// <summary>Confirms a new login or revalidates an existing session during a heartbeat.</summary>
        /// <param name="token">Cancels the profile request.</param>
        /// <param name="onlyIfLoggedIn">Skips a heartbeat when logout completed while it was waiting.</param>
        /// <returns>The verified profile or null when the request failed or was skipped.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the request.</exception>
        public async ValueTask<UserProfile?> GetProfileAsync(CancellationToken token = default, bool onlyIfLoggedIn = false)
        {
            using (await _context.LockAsync(token))
            {
                if (onlyIfLoggedIn && !_context.IsLoggedIn)
                {
                    return null;
                }
                return await ReadProfileAsync(token).ConfigureAwait(false);
            }
        }

        /// <summary>Resolves the full profile for a successful cabinet grant, which can omit the avatar.</summary>
        /// <param name="granted">The server-provided profile from the completed authorization.</param>
        /// <param name="token">Cancels the profile request.</param>
        /// <returns>The current player, or null if the authorization has expired.</returns>
        /// <exception cref="OperationCanceledException">The scene canceled authorization.</exception>
        public async ValueTask<UserProfile?> ConfirmAuthorizationAsync(UserProfile granted, CancellationToken token = default)
        {
            using (await _context.LockAsync(token))
            {
                var profile = await ReadProfileAsync(token, granted).ConfigureAwait(false);
                if (profile is not null)
                {
                    _context.SetAuthentication(NetAuthMethodOption.QRCode);
                }
                return profile;
            }
        }

        /// <summary>Refreshes the session under its account lock without discarding a valid profile on a transient failure.</summary>
        /// <param name="token">Cancels the read and its retries.</param>
        /// <param name="granted">A cabinet grant that can supply the identity if the profile service is unavailable.</param>
        /// <returns>The confirmed profile, or null if none was available for this request.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        private async ValueTask<UserProfile?> ReadProfileAsync(CancellationToken token, UserProfile? granted = null)
        {
            try
            {
                var result = await _context.Foreground.ReadAsync<UserProfile>(_context.Client.Account.GetProfileAsync, token,
                    MajEnv.HttpRequestMaxRetry + 1, retryServerErrors: true);
                if (result.StatusCode == HttpStatusCode.Unauthorized)
                {
                    _context.SetUserProfile(null);
                    return null;
                }

                var profile = result.Value;
                if (profile is null && (result.StatusCode is null || (int)result.StatusCode >= 500))
                {
                    profile = granted;
                }
                if (profile is null || string.IsNullOrWhiteSpace(profile.Username))
                {
                    return null;
                }

                _context.SetUserProfile(profile);
                return _context.UserProfile;
            }
            finally
            {
                if (!_context.IsLoggedIn)
                {
                    _context.DiscardUnconfirmedLogin();
                }
            }
        }

        /// <summary>Reads the account bests used for the online score overlay.</summary>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The bests, or an empty array if they were unavailable.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the request.</exception>
        public async ValueTask<AccountScore[]> GetScoresAsync(CancellationToken token = default)
        {
            var result = await _context.Foreground.ReadAsync<AccountScore[]>(_context.Client.Account.GetScoresAsync, token,
                MajEnv.HttpRequestMaxRetry + 1, retryServerErrors: true);
            if (result.StatusCode == HttpStatusCode.Unauthorized)
            {
                await _context.ExpireLoginAsync(token);
            }
            return result.Value ?? Array.Empty<AccountScore>();
        }

        /// <summary>Fetches the player's playlists and courses while signed in.</summary>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The collections or null if unavailable.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the request.</exception>
        public async ValueTask<FavoriteCollection[]?> GetFavoriteCollectionsAsync(CancellationToken token = default)
        {
            if (!_context.IsLoggedIn)
            {
                return null;
            }
            var result = await _context.Foreground.ReadAsync<FavoriteCollection[]>(_context.Client.Account.GetFavoritesAsync, token);
            if (result.StatusCode == HttpStatusCode.Unauthorized)
            {
                await _context.ExpireLoginAsync(token);
            }
            return result.Value;
        }

        /// <summary>Downloads an avatar through the SDK and creates its Unity sprite.</summary>
        /// <param name="avatarId">The unescaped avatar identifier, if present.</param>
        /// <param name="token">Cancels the download and decoding.</param>
        /// <param name="onError">Reports a failed attempt to the login scene on the main thread.</param>
        /// <returns>The avatar sprite, or null when the user has no avatar or loading failed.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled loading.</exception>
        public async ValueTask<Sprite?> GetAvatarAsync(string? avatarId, CancellationToken token = default, Action<string, bool>? onError = null)
        {
            if (avatarId is null or "." or ".." || string.IsNullOrWhiteSpace(avatarId))
            {
                return null;
            }
            for (var attempt = 1; attempt <= MajEnv.HttpRequestMaxRetry + 1; attempt++)
            {
                await UniTask.SwitchToThreadPool();
                token.ThrowIfCancellationRequested();
                try
                {
                    var result = await _context.Client.Files.OpenAvatarAsync(avatarId, token).ConfigureAwait(false);
                    if (result.StatusCode == HttpStatusCode.NotFound)
                    {
                        return null;
                    }
                    using var download = result.Value;
                    if (download is not null)
                    {
                        using var buffer = new MemoryStream();
                        await download.Content.CopyToAsync(buffer, MajEnv.HttpBufferSize, token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        var bytes = buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
#if GODOT
                        await UniTask.SwitchToSynchronizationContext(GodotPlayer.PlayerSession.MainThread, token);
                        return GodotPlayer.PlayerSession.Texture(bytes.Span);
#else
                        return await SpriteLoader.LoadFromMemoryAsync(bytes, token: token);
#endif
                    }
                }
                catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException)
                {
                    token.ThrowIfCancellationRequested();
                    MajDebug.LogWarning("Network", $"[Login] Avatar download failed. Error={e.GetType().Name}");
                }
                if (onError is not null)
                {
#if GODOT
                    await UniTask.SwitchToSynchronizationContext(GodotPlayer.PlayerSession.MainThread, token);
#else
                    await UniTask.SwitchToMainThread(token);
#endif
                    onError("MAJTEXT_LOGIN_DOWNLOAD_AVATAR_FAILED_RETRIED_TIMES_{0}/{1}".i18n(attempt, MajEnv.HttpRequestMaxRetry + 1), true);
                }
            }
            return null;
        }
    }
}
