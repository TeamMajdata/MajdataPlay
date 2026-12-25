using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MajdataPlay.Net;
using MajdataPlay.Tests;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Support
{
    /// <summary>One request received by <see cref="StubHttpScope"/>.</summary>
    internal sealed class RecordedRequest
    {
        /// <summary>Creates a request record.</summary>
        /// <param name="method">The HTTP method.</param>
        /// <param name="uri">The request URI.</param>
        /// <param name="body">The request body, or an empty string.</param>
        public RecordedRequest(HttpMethod method, Uri uri, string body)
        {
            Method = method;
            Uri = uri;
            Body = body;
        }

        /// <summary>Gets the HTTP method.</summary>
        public HttpMethod Method { get; }

        /// <summary>Gets the request URI.</summary>
        public Uri Uri { get; }

        /// <summary>Gets the request body.</summary>
        public string Body { get; }
    }

    /// <summary>
    /// Routes the shared HTTP clients of <see cref="MajEnv"/> to a handler answered by a test responder, so online code
    /// runs without network access. Disposing restores the original handler and clears the online response caches.
    /// </summary>
    internal sealed class StubHttpScope : IDisposable
    {
        /// <summary>The handler answering every request.</summary>
        private sealed class StubHandler : HttpMessageHandler
        {
            /// <summary>The owning scope.</summary>
            private readonly StubHttpScope _owner;

            /// <summary>Creates the handler.</summary>
            /// <param name="owner">The owning scope.</param>
            public StubHandler(StubHttpScope owner)
            {
                _owner = owner;
            }

            /// <summary>Records the request and returns the responder's answer.</summary>
            /// <param name="request">The request.</param>
            /// <param name="cancellationToken">The request cancellation token.</param>
            /// <returns>The response.</returns>
            /// <exception cref="OperationCanceledException">The request was canceled.</exception>
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync();
                _owner._requests.Enqueue(new RecordedRequest(request.Method, request.RequestUri!, body));
                return _owner.Responder(request);
            }
        }

        /// <summary>The recorded requests.</summary>
        private readonly ConcurrentQueue<RecordedRequest> _requests = new();

        /// <summary>The public client to restore when the scope exits.</summary>
        private readonly HttpClient _savedSharedClient;

        /// <summary>The live game registry, kept separate from the test sessions.</summary>
        private readonly OnlineSessions _savedSessions;

        /// <summary>Installs the stub handler, answering with 404 until <see cref="Responder"/> is replaced.</summary>
        public StubHttpScope()
        {
            Responder = _ => Respond(HttpStatusCode.NotFound, string.Empty);
            _savedSharedClient = MajEnv.SharedHttpClient;
            _savedSessions = MajEnv.Online;
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SharedHttpClient), new HttpClient(new StubHandler(this)));
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.Online), new OnlineSessions(_ => new StubHandler(this)));
        }

        /// <summary>Gets or sets the function answering requests.</summary>
        public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; }

        /// <summary>Gets the requests received so far.</summary>
        public RecordedRequest[] Requests => _requests.ToArray();

        /// <summary>Creates a response with a JSON or text body.</summary>
        /// <param name="status">The status code.</param>
        /// <param name="body">The body.</param>
        /// <returns>The response.</returns>
        public static HttpResponseMessage Respond(HttpStatusCode status, string body)
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }

        /// <summary>Answers every request with the same status and body.</summary>
        /// <param name="status">The status code.</param>
        /// <param name="body">The body.</param>
        public void RespondWith(HttpStatusCode status, string body = "")
        {
            Responder = _ => Respond(status, body);
        }

        /// <summary>Clears the endpoint sessions and cached responses kept by <see cref="OnlineSessions"/>.</summary>
        public static void ClearOnlineState()
        {
            MajEnv.Online.Reset();
        }

        /// <summary>Restores the original clients and clears the online state.</summary>
        public void Dispose()
        {
            MajEnv.Online.Dispose();
            MajEnv.SharedHttpClient.Dispose();
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.Online), _savedSessions);
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SharedHttpClient), _savedSharedClient);
        }
    }
}
