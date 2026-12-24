using MajdataNet.Client;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Exposes the stream and integrity metadata needed by the object store for one attempt.</summary>
    internal readonly struct DownloadResponse : IDisposable
    {
        /// <summary>The raw response or SDK download whose lifetime covers the content stream.</summary>
        private readonly IDisposable? _owner;

        /// <summary>Gets the HTTP status, including missing resources and rejected ranges.</summary>
        public HttpStatusCode StatusCode { get; }

        /// <summary>Gets the stream of a successful download.</summary>
        public Stream? Content { get; }

        /// <summary>Gets the number of bytes in the response body when known.</summary>
        public long? ContentLength { get; }

        /// <summary>Gets the range of a partial response, when supplied.</summary>
        public ContentRangeHeaderValue? ContentRange { get; }

        /// <summary>Gets the first SHA-256 digest advertised for this transfer, in Base64.</summary>
        public string? Sha256Base64 { get; }

        /// <summary>Takes ownership of a direct public file response.</summary>
        /// <param name="response">The response to dispose when copying finishes.</param>
        /// <param name="content">The opened body, or null for a failed request.</param>
        public DownloadResponse(HttpResponseMessage response, Stream? content)
        {
            _owner = response;
            StatusCode = response.StatusCode;
            Content = content;
            var headers = response.Content?.Headers;
            var isEncoded = headers != null && headers.ContentEncoding.Any(
                value => !string.Equals(value, "identity", StringComparison.OrdinalIgnoreCase));
            ContentLength = isEncoded ? null : headers?.ContentLength;
            ContentRange = response.Content?.Headers.ContentRange;
            Sha256Base64 = null;
            if (response.Headers.TryGetValues("hash", out var hashes))
            {
                Sha256Base64 = hashes.FirstOrDefault(value => !string.IsNullOrEmpty(value));
            }
        }

        /// <summary>Takes ownership of an SDK resource after any anonymous redirects.</summary>
        /// <param name="statusCode">The final HTTP status.</param>
        /// <param name="download">The download, or null for a failed request.</param>
        public DownloadResponse(HttpStatusCode statusCode, ResourceDownload? download)
        {
            _owner = download;
            StatusCode = statusCode;
            Content = download?.Content;
            ContentLength = download?.ContentLength;
            ContentRange = download?.ContentRange;
            Sha256Base64 = download?.Sha256Base64;
        }

        /// <summary>Closes the response and its content stream.</summary>
        public void Dispose()
        {
            _owner?.Dispose();
        }
    }
}
