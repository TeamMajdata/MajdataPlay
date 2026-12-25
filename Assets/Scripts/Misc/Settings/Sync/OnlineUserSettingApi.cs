using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.Net;
using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Settings.Sync
{
    /// <summary>Exchanges the original settings text in the current SDK session.</summary>
    internal sealed class OnlineUserSettingApi : IUserSettingApi
    {
        /// <summary>Gets the settings adapter used by the game.</summary>
        internal static OnlineUserSettingApi Shared { get; } = new();

        /// <inheritdoc />
        public async ValueTask<string?> FetchAsync(ApiEndpoint endpoint, CancellationToken token = default)
        {
            if (MajEnv.Online.FindContext(endpoint) is not { IsLoggedIn: true } context)
            {
                return null;
            }
            var result = await context.Foreground.ReadAsync(context.Client.Settings.GetRawAsync, token, retryServerErrors: true);
            if (result.StatusCode == HttpStatusCode.Unauthorized)
            {
                await context.ExpireLoginAsync(token);
            }
            return result.Value;
        }

        /// <inheritdoc />
        public async ValueTask<bool> StoreAsync(ApiEndpoint endpoint, string json, CancellationToken token = default)
        {
            if (MajEnv.Online.FindContext(endpoint) is not { IsLoggedIn: true } context)
            {
                return false;
            }
            await UniTask.SwitchToThreadPool();
            try
            {
                var result = await context.Client.Settings.SaveRawAsync(json, token).ConfigureAwait(false);
                if (result.StatusCode == HttpStatusCode.Unauthorized)
                {
                    await context.ExpireLoginAsync(token);
                }
                if (!result.IsSuccess)
                {
                    MajDebug.LogWarning("Network", $"[Online] Settings upload failed. Status={result.StatusCode}, error={result.Error?.Kind}");
                }
                return result.IsSuccess;
            }
            catch (ArgumentException)
            {
                MajDebug.LogWarning("Network", "[Online] The settings document is empty, invalid or too large.");
                return false;
            }
        }
    }
}
