using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes.PlayMode.Support
{
    /// <summary>Accepts and keeps every POST request and reports any other resource as missing, without network access.</summary>
    internal sealed class ScoreUploadStubHandler : HttpMessageHandler
    {
        /// <summary>Gets the bodies of the POST requests in the order they arrived.</summary>
        public ConcurrentQueue<string> Bodies { get; } = new();

        /// <summary>Answers a request.</summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The request cancellation token.</param>
        /// <returns>An empty 200 response for a POST request, otherwise an empty 404 response.</returns>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.Method != HttpMethod.Post)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(string.Empty) };
            }
            Bodies.Enqueue(await request.Content!.ReadAsStringAsync());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(string.Empty) };
        }
    }
}
