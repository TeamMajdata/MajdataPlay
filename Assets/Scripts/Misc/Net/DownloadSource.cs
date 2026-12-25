using MajdataNet.Client;
using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Identifies a public file or a chart resource that must first be requested through the SDK.</summary>
    internal sealed class DownloadSource
    {
        /// <summary>Opens a new SDK transfer on each attempt, including any resume offset.</summary>
        private readonly Func<RangeHeaderValue?, CancellationToken, Task<ApiResult<ResourceDownload>>>? _open;

        /// <summary>Gets the stable URI used for sharing an in-flight transfer and naming its partial file.</summary>
        public Uri Uri { get; }

        /// <summary>Creates a public download that never uses a player's cookie store.</summary>
        /// <param name="uri">The direct file address.</param>
        /// <exception cref="ArgumentNullException">The URI is null.</exception>
        public DownloadSource(Uri uri)
        {
            Uri = uri ?? throw new ArgumentNullException(nameof(uri));
        }

        /// <summary>Pairs an SDK address with its streaming operation.</summary>
        /// <param name="uri">The original API URI before any redirect.</param>
        /// <param name="open">The SDK operation for this resource.</param>
        private DownloadSource(Uri uri, Func<RangeHeaderValue?, CancellationToken, Task<ApiResult<ResourceDownload>>> open)
        {
            Uri = uri;
            _open = open;
        }

        /// <summary>Selects the SDK operation matching the file stored by the game.</summary>
        /// <param name="files">The endpoint's file API.</param>
        /// <param name="id">The chart identifier.</param>
        /// <param name="kind">The required resource.</param>
        /// <returns>A source whose range requests retain the server digest across redirects.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The resource kind is unknown.</exception>
        public static DownloadSource ForChart(FilesApi files, Guid id, OnlineChartResourceKind kind)
        {
            return kind switch
            {
                OnlineChartResourceKind.Maidata => new DownloadSource(files.GetChartUri(id),
                    (range, token) => files.OpenChartAsync(id, false, range, token)),
                OnlineChartResourceKind.Track => new DownloadSource(files.GetTrackUri(id),
                    (range, token) => files.OpenTrackAsync(id, range, token)),
                OnlineChartResourceKind.Video => new DownloadSource(files.GetVideoUri(id),
                    (range, token) => files.OpenVideoAsync(id, range, token)),
                OnlineChartResourceKind.CoverArt => new DownloadSource(files.GetImageUri(id, true),
                    (range, token) => files.OpenImageAsync(id, true, range, token)),
                OnlineChartResourceKind.Thumbnail => new DownloadSource(files.GetImageUri(id),
                    (range, token) => files.OpenImageAsync(id, false, range, token)),
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
            };
        }

        /// <summary>Opens a transfer at a partial file boundary without buffering the payload.</summary>
        /// <param name="offset">Bytes already present on disk. Zero requests a complete response.</param>
        /// <param name="token">Cancels opening the stream.</param>
        /// <returns>The response and the lifetime of its content stream.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the transfer.</exception>
        /// <exception cref="HttpRequestException">The server could not be reached.</exception>
        /// <exception cref="TimeoutException">The transfer timed out.</exception>
        /// <exception cref="HttpException">The file response or redirect was invalid.</exception>
        public async ValueTask<DownloadResponse> OpenAsync(long offset, CancellationToken token)
        {
            var range = offset > 0 ? HttpRange.From(offset).ToRangeHeaderValue() : null;
            if (_open is null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, Uri);
                request.Headers.Range = range;
                var response = await MajEnv.SharedHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                try
                {
                    var stream = response.IsSuccessStatusCode
                        ? await response.Content.ReadAsStreamAsync().ConfigureAwait(false)
                        : null;
                    return new DownloadResponse(response, stream);
                }
                catch
                {
                    response.Dispose();
                    throw;
                }
            }

            var result = await _open(range, token).ConfigureAwait(false);
            if (result.Error?.Kind == ApiErrorKind.Timeout)
            {
                throw new TimeoutException();
            }
            if (result.Error?.Kind == ApiErrorKind.Transport)
            {
                throw new HttpRequestException("The file transfer failed.");
            }
            if (result.Error?.Kind == ApiErrorKind.InvalidResponse || result.StatusCode is not { } status)
            {
                throw new HttpException(Uri.GetLeftPart(UriPartial.Path), HttpErrorCode.Unsuccessful, result.StatusCode);
            }
            return new DownloadResponse(status, result.Value);
        }
    }
}
