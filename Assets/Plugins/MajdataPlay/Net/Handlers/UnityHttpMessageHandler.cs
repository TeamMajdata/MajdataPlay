using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.Networking;
#nullable enable
namespace MajdataPlay.Net.Handlers
{
    /// <summary>
    /// Sends <see cref="HttpClient"/> requests through <see cref="UnityWebRequest"/>, for platforms without a libcurl library.
    /// </summary>
    /// <remarks>
    /// Requests may start on any thread, but run on the Unity main thread: blocking that thread on a response deadlocks.
    /// The response is returned after its body was buffered completely, so <see cref="HttpClient.Timeout"/> also covers the
    /// download, even with <see cref="HttpCompletionOption.ResponseHeadersRead"/>.
    /// </remarks>
    public class UnityHttpMessageHandler : HttpMessageHandler
    {
        /// <summary>Gets or sets how many redirects one request follows while <see cref="AllowAutoRedirect"/> is set.</summary>
        public int MaxRedirects { get; set; } = 32;

        /// <summary>Gets or sets whether redirects are followed instead of being returned to the caller.</summary>
        public bool AllowAutoRedirect { get; set; } = true;

        /// <summary>Gets or sets the cookies sent with requests and updated by responses, or null to handle no cookies.</summary>
        public CookieContainer? CookieContainer { get; set; }

        /// <summary>Creates a handler with independent cookies and manual redirect handling.</summary>
        /// <param name="cookies">The session cookie store, or null for anonymous downloads.</param>
        /// <returns>A handler that shares no state with this one.</returns>
        public HttpMessageHandler CreateSessionHandler(CookieContainer? cookies)
        {
            return new UnityHttpMessageHandler()
            {
                AllowAutoRedirect = false,
                CookieContainer = cookies
            };
        }

        /// <summary>Sends a request on the main thread and returns to the caller's context with the buffered response.</summary>
        /// <param name="request">The request to send.</param>
        /// <param name="cancellationToken">Cancels the transfer in the next frame.</param>
        /// <returns>The response, including error statuses and redirects that are not followed.</returns>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
        /// <exception cref="HttpRequestException">No complete response was received.</exception>
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await using (UniTask.ReturnToCurrentSynchronizationContext(true, cancellationToken))
            {
                var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync();
                await UniTask.SwitchToMainThread(cancellationToken);
                using var uwr = CreateWebRequest(request, body);
                // Unity keeps one cookie store for the whole process, which would mix the sessions and repeat their cookies.
                UnityWebRequest.ClearCookieCache();
                try
                {
                    // The player loop polls the cancellation, so the request is aborted and disposed on the main thread.
                    await uwr.SendWebRequest().WithCancellation(cancellationToken);
                }
                catch (UnityWebRequestException)
                {
                    if (!HasResponse(uwr))
                    {
                        throw new HttpRequestException(uwr.error);
                    }
                }
                return CreateResponse(request, uwr);
            }
        }

        /// <summary>Checks whether a failed request still received a response that the caller must see.</summary>
        /// <param name="uwr">The failed request.</param>
        /// <returns>True for an HTTP error status and for a redirect that is not followed.</returns>
        private bool HasResponse(UnityWebRequest uwr)
        {
            // Unity reports a redirect beyond the limit as a connection error, although it received the response.
            var isUnfollowedRedirect = !AllowAutoRedirect && uwr.responseCode is >= 300 and < 400;
            return uwr.result == UnityWebRequest.Result.ProtocolError || isUnfollowedRedirect;
        }

        /// <summary>Builds the Unity request without sending it.</summary>
        /// <param name="request">The request to convert.</param>
        /// <param name="body">The serialized request content, or null without content.</param>
        /// <returns>The request, owned by the caller.</returns>
        /// <exception cref="InvalidOperationException">Unity rejects a header.</exception>
        private UnityWebRequest CreateWebRequest(HttpRequestMessage request, byte[]? body)
        {
            var uwr = new UnityWebRequest(request.RequestUri, request.Method.Method)
            {
                downloadHandler = new DownloadHandlerBuffer(),
                redirectLimit = AllowAutoRedirect ? MaxRedirects : 0
            };
            if (body is not null)
            {
                uwr.uploadHandler = new UploadHandlerRaw(body);
                foreach (var header in request.Content!.Headers)
                {
                    // Unity sizes the upload itself.
                    if (!string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
                    {
                        uwr.SetRequestHeader(header.Key, string.Join(", ", header.Value));
                    }
                }
            }
            foreach (var header in request.Headers)
            {
                // SetRequestHeader replaces the previous value, so all values of a header are sent in one call.
                var isUserAgent = string.Equals(header.Key, "User-Agent", StringComparison.OrdinalIgnoreCase);
                uwr.SetRequestHeader(header.Key, string.Join(isUserAgent ? " " : ", ", header.Value));
            }
            var cookies = CookieContainer?.GetCookieHeader(request.RequestUri);
            if (!string.IsNullOrEmpty(cookies))
            {
                uwr.SetRequestHeader("Cookie", cookies);
            }
            return uwr;
        }

        /// <summary>Copies the received response, so that it outlives the Unity request, and stores its cookies.</summary>
        /// <param name="request">The request that was sent.</param>
        /// <param name="uwr">The completed Unity request.</param>
        /// <returns>The response with its body in managed memory.</returns>
        private HttpResponseMessage CreateResponse(HttpRequestMessage request, UnityWebRequest uwr)
        {
            var response = new HttpResponseMessage((HttpStatusCode)uwr.responseCode)
            {
                RequestMessage = request,
                ReasonPhrase = uwr.error,
                Content = new ByteArrayContent(uwr.downloadHandler.data ?? Array.Empty<byte>())
            };
            var headers = uwr.GetResponseHeaders();
            if (headers is null)
            {
                return response;
            }
            foreach (var header in headers)
            {
                if (string.Equals(header.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
                {
                    StoreCookies(request.RequestUri, header.Value);
                }
                // Unity already decompressed the body, so the transferred length and encoding no longer describe it.
                var describesTransfer = string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(header.Key, "Content-Encoding", StringComparison.OrdinalIgnoreCase);
                if (describesTransfer)
                {
                    continue;
                }
                // Content headers such as Content-Type are rejected by the response headers and belong to the content.
                if (!response.Headers.TryAddWithoutValidation(header.Key, header.Value))
                {
                    response.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }
            return response;
        }

        /// <summary>Adds the cookies of a response to <see cref="CookieContainer"/>, ignoring a malformed header.</summary>
        /// <param name="uri">The address that set the cookies.</param>
        /// <param name="header">The Set-Cookie value, with repeated headers joined by commas.</param>
        private void StoreCookies(Uri uri, string header)
        {
            try
            {
                CookieContainer?.SetCookies(uri, header);
            }
            catch (CookieException)
            {
                MajDebug.LogWarning("Network", $"[UnityWebRequest] Ignored a malformed cookie from {uri.Host}");
            }
        }
    }
}
