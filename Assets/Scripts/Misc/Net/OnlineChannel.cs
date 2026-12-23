using Cysharp.Threading.Tasks;
using MajdataNet.Client;
using MajdataPlay.Diagnostics;
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Owns one SDK HTTP channel and the retry budget for its read-only requests.</summary>
    internal sealed class OnlineChannel : IDisposable
    {
        /// <summary>Identifies reads that started before the last bulk cancellation.</summary>
        private int _generation;

        /// <summary>Gets the HTTP client borrowed by the SDK.</summary>
        public HttpClient Client { get; }

        /// <summary>Creates an independent cancellation scope over the session's HTTP handler.</summary>
        /// <param name="handler">The shared session handler.</param>
        /// <param name="disposeHandler">Whether this channel owns the handler.</param>
        public OnlineChannel(HttpMessageHandler handler, bool disposeHandler)
        {
            Client = MajEnv.CreateHttpClient(handler, disposeHandler);
        }

        /// <summary>Stops pending transfers and prevents their timeout results from starting a new attempt.</summary>
        public void CancelPendingRequests()
        {
            Interlocked.Increment(ref _generation);
            Client.CancelPendingRequests();
        }

        /// <summary>Retires the channel, including any outstanding reads.</summary>
        public void Dispose()
        {
            Interlocked.Increment(ref _generation);
            Client.Dispose();
        }

        /// <summary>Retries transient read failures without replaying a write or logging response data.</summary>
        /// <typeparam name="T">The SDK response type.</typeparam>
        /// <param name="read">Starts one read using the supplied cancellation token.</param>
        /// <param name="token">Cancels the current request and all remaining attempts.</param>
        /// <param name="attempts">The maximum number of attempts including the first request.</param>
        /// <param name="retryServerErrors">Whether a server failure is retryable for this read.</param>
        /// <returns>The successful result or the last failure with its HTTP and business codes.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the read.</exception>
        public async ValueTask<ApiResult<T>> ReadAsync<T>(Func<CancellationToken, Task<ApiResult<T>>> read,
            CancellationToken token, int attempts = MajEnv.HttpRequestMaxRetry, bool retryServerErrors = false) where T : class
        {
            var generation = Volatile.Read(ref _generation);
            await UniTask.SwitchToThreadPool();
            for (var attempt = 1; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                if (generation != Volatile.Read(ref _generation))
                {
                    throw new OperationCanceledException();
                }
                var result = await read(token).ConfigureAwait(false);
                if (generation != Volatile.Read(ref _generation))
                {
                    throw new OperationCanceledException();
                }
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
