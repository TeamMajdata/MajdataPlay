using MajdataNet.Client;
using MajdataNet.Client.Models;
using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Exercises the SDK's changes response and ID batching without opening a network connection.</summary>
    internal sealed class ChartRequests : HttpMessageHandler
    {
        /// <summary>Handles all requests inside the validation process.</summary>
        private static readonly HttpClient s_http = new(new ChartRequests());

        /// <summary>Gets the SDK client for the fixture's metadata requests.</summary>
        internal static MajdataNetClient Client { get; } = new(new Uri("https://chart-storage.invalid/api/"), s_http, s_http, s_http);

        /// <summary>Gets or sets the scripted changes page, or null for an unsupported endpoint.</summary>
        internal static ChartChanges? Changes { get; set; }

        /// <summary>Gets the IDs actually posted by the SDK in the latest metadata batch.</summary>
        internal static Guid[] RequestedIds { get; private set; } = Array.Empty<Guid>();

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.RequestUri?.AbsolutePath == "/api/maichart/changes" && Changes is { } changes)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(changes) };
            }
            if (request.RequestUri?.AbsolutePath == "/api/maichart/info" && request.Method == HttpMethod.Post)
            {
                RequestedIds = await request.Content!.ReadFromJsonAsync<Guid[]>(cancellationToken) ?? Array.Empty<Guid>();
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<ChartInfo>()) };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
