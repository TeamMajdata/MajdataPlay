using Cysharp.Threading.Tasks;
using MajdataNet.Client;
using MajdataPlay.Diagnostics;
using System;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Applies the game's retry budget to read-only SDK calls.</summary>
    internal static class OnlineRequest
    {
        /// <summary>Retries transient read failures without replaying a write or logging response data.</summary>
        /// <typeparam name="T">The SDK response type.</typeparam>
        /// <param name="read">Starts one read using the supplied cancellation token.</param>
        /// <param name="token">Cancels the current request and all remaining attempts.</param>
        /// <param name="attempts">The maximum number of attempts including the first request.</param>
        /// <param name="retryServerErrors">Whether a server failure is retryable for this read.</param>
        /// <returns>The successful result or the last failure with its HTTP and business codes.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the read.</exception>
        public static async ValueTask<ApiResult<T>> ReadAsync<T>(Func<CancellationToken, Task<ApiResult<T>>> read,
            CancellationToken token, int attempts = MajEnv.HttpRequestMaxRetry, bool retryServerErrors = false) where T : class
        {
            await UniTask.SwitchToThreadPool();
            for (var attempt = 1; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                var result = await read(token).ConfigureAwait(false);
                if (result.Error is not { } error)
                {
                    return result;
                }

                var retry = error.Kind is ApiErrorKind.Timeout or ApiErrorKind.Transport or ApiErrorKind.InvalidResponse
                    || (retryServerErrors && (int?)result.StatusCode >= 500);
                if (!retry || error.OutcomeUnknown || attempt >= attempts)
                {
                    MajDebug.LogWarning("Network", $"[Online] {typeof(T).Name} read failed after {attempt} attempt(s). Status={result.StatusCode}, error={error.Kind}, code={error.Code}");
                    return result;
                }
            }
        }
    }
}
