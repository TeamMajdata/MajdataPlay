#nullable enable
using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MajdataPlay.Net.Curl;
using MajdataPlay.Net.Curl.Core;
using MajdataPlay.Net.Curl.Core.PInvoke;
using MajdataPlay.Net.Curl.Diagnostics;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace MajdataPlay.Tests.Plugins.Net.Curl
{
    /// <summary>
    /// Covers complete HTTP exchanges through the libcurl handler against a server on 127.0.0.1 that the test starts
    /// itself; no request leaves the machine.
    /// </summary>
    public class CurlHttpMessageHandlerTests
    {
        /// <summary>The upper bound for every exchange, generous enough for a loaded machine.</summary>
        private const int TimeoutMs = 10000;

        /// <summary>Sends a request with a timeout so a broken exchange fails instead of hanging the run.</summary>
        /// <param name="client">The client.</param>
        /// <param name="request">The request.</param>
        /// <param name="option">When the response is published.</param>
        /// <param name="token">The cancellation token.</param>
        /// <returns>The response.</returns>
        private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request,
            HttpCompletionOption option = HttpCompletionOption.ResponseContentRead, CancellationToken token = default)
        {
            var send = client.SendAsync(request, option, token);
            await NetAsyncAssert.CompletesWithin(send, TimeoutMs, "The request");
            return await send;
        }

        /// <summary>
        /// Asserts that an exception reports a libcurl timeout the way HttpClient reports its own: a cancellation whose
        /// token was not cancelled, with a <see cref="TimeoutException"/> wrapping the curl error, whose message names the
        /// limit that expired.
        /// </summary>
        /// <param name="exception">The exception the request or body read failed with.</param>
        /// <param name="detailPattern">A regular expression for libcurl's error-buffer description of the expired limit.</param>
        private static void AssertCurlTimeout(TaskCanceledException exception, string detailPattern)
        {
            const string Prefix = "Curl Error 28 (OperationTimedOut): ";
            Assert.That(exception.CancellationToken.IsCancellationRequested, Is.False);
            Assert.That(exception.InnerException, Is.InstanceOf<TimeoutException>());
            Assert.That(exception.InnerException!.InnerException, Is.InstanceOf<CurlException>());
            var curl = (CurlException)exception.InnerException.InnerException!;
            Assert.That(curl.ErrorCode, Is.EqualTo(CurlCode.OperationTimedOut));
            Assert.That(exception.Message, Is.EqualTo(curl.Message));
            Assert.That(curl.Message, Does.StartWith(Prefix));
            Assert.That(curl.Message.Substring(Prefix.Length), Does.Match(detailPattern));
        }

        /// <summary>Gets the libcurl features bitmask.</summary>
        /// <returns>The features reported by <c>curl_version_info</c>.</returns>
        private static int Features()
        {
            MajdataPlay.Net.Curl.Lifecycle.LibCurlLifecycle.Retain();
            try
            {
                return LibCurl.GetVersionInfo(0).Features;
            }
            finally
            {
                MajdataPlay.Net.Curl.Lifecycle.LibCurlLifecycle.Release();
            }
        }

        /// <summary>Checks a GET exchange: status, body, response and content headers, request headers and the result code.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Get_ReturnsStatusHeadersAndBody() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(200, "hello", "Content-Type: text/plain; charset=utf-8", "X-Test: one");
            using var handler = new CurlHttpMessageHandler();
            using var client = new HttpClient(handler);
            const string UserAgent = "TestClient Android/1.0";
            client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            using var request = new HttpRequestMessage(HttpMethod.Get, server.Url + "path?q=1");
            request.Headers.Add("X-Request", "abc");

            using var response = await SendAsync(client, request);
            var body = await response.Content.ReadAsStringAsync();
            server.Requests.TryPeek(out var received);

            Assert.That(response, Is.InstanceOf<CurlResponse>());
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Version, Is.EqualTo(HttpVersion.Version11));
            Assert.That(body, Is.EqualTo("hello"));
            Assert.That(response.Headers.GetValues("X-Test").Single(), Is.EqualTo("one"));
            Assert.That(response.Content.Headers.ContentType!.MediaType, Is.EqualTo("text/plain"));
            Assert.That(response.RequestMessage, Is.SameAs(request));
            Assert.That(((CurlResponse)response).ResultCode, Is.EqualTo(CurlCode.Ok));
            Assert.That(((CurlResponse)response).Config.MaxConnectionsPerServer, Is.EqualTo(8));
            Assert.That(received!.Method, Is.EqualTo("GET"));
            Assert.That(received.Target, Is.EqualTo("/path?q=1"));
            Assert.That(received.GetHeader("X-Request"), Is.EqualTo("abc"));
            Assert.That(received.GetHeader("User-Agent"), Is.EqualTo(UserAgent));
        });

        /// <summary>Checks that the response reports the HTTP version of the server's status line.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Get_ReportsHttp10Version() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) =>
                LoopbackHttpServer.WriteAsync(stream, "HTTP/1.0 200 OK\r\nContent-Length: 2\r\n\r\nok"));
            using var client = new HttpClient(new CurlHttpMessageHandler());

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));

            Assert.That(response.Version, Is.EqualTo(HttpVersion.Version10));
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("ok"));
        });

        /// <summary>Checks that each request uses the HTTP/1.x version currently preferred by its handler.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator HttpVersions_ApplyChangedPreferenceToNextRequest() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) =>
                LoopbackHttpServer.WriteAsync(stream, $"{request.Protocol} 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
            using var handler = new CurlHttpMessageHandler
            {
                EnabledHttpVersions = CurlHttpVersions.Http10 | CurlHttpVersions.Http11,
                PreferredHttpVersion = CurlHttpVersions.Http10
            };
            using var client = new HttpClient(handler);

            using var first = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));
            handler.PreferredHttpVersion = CurlHttpVersions.Http11;
            using var second = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));

            Assert.That(server.Requests.Select(request => request.Protocol), Is.EqualTo(new[] { "HTTP/1.0", "HTTP/1.1" }));
        });

        /// <summary>Checks that preferring HTTP/2 still permits a successful exchange with an HTTP/1.1-only peer.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator HttpVersions_AllowHttp11WithHttp2Preferred() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(200, "ok");
            using var client = new HttpClient(new CurlHttpMessageHandler
            {
                EnabledHttpVersions = CurlHttpVersions.Http11 | CurlHttpVersions.Http2,
                PreferredHttpVersion = CurlHttpVersions.Http2
            });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));

            Assert.That(server.Requests.Single().Protocol, Is.EqualTo("HTTP/1.1"));
            Assert.That(response.Version, Is.EqualTo(HttpVersion.Version11));
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("ok"));
        });

        /// <summary>Checks that an error status is returned as a response rather than an exception.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Get_ReturnsErrorStatus() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(404, "missing");
            using var client = new HttpClient(new CurlHttpMessageHandler());

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(response.IsSuccessStatusCode, Is.False);
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("missing"));
        });

        /// <summary>Checks that HEAD preserves the GET representation length without waiting for its body.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Head_ReturnsRepresentationHeadersWithoutBody() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) =>
            {
                const string headers = "HTTP/1.1 200 OK\r\nContent-Length: 5\r\nContent-Type: text/plain\r\nConnection: close\r\n\r\n";
                var hasBody = request.Method == "GET" && request.Target == "/";
                return LoopbackHttpServer.WriteAsync(stream, hasBody ? headers + "hello" : headers);
            });
            using var client = new HttpClient(new CurlHttpMessageHandler());
            using var headRequest = new HttpRequestMessage(HttpMethod.Head, server.Url);

            using var head = await SendAsync(client, headRequest, HttpCompletionOption.ResponseHeadersRead);

            Assert.That(server.Requests.Single().Method, Is.EqualTo("HEAD"));
            Assert.That(head.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(head.Content.Headers.ContentLength, Is.EqualTo(5));
            Assert.That(head.Content.Headers.ContentType!.MediaType, Is.EqualTo("text/plain"));
            Assert.That(await head.Content.ReadAsByteArrayAsync(), Is.Empty);

            using var emptyHeadRequest = new HttpRequestMessage(HttpMethod.Head, server.Url) { Content = new ByteArrayContent(Array.Empty<byte>()) };
            using var emptyHead = await SendAsync(client, emptyHeadRequest, HttpCompletionOption.ResponseHeadersRead);
            Assert.That(await emptyHead.Content.ReadAsByteArrayAsync(), Is.Empty);

            using var getRequest = new HttpRequestMessage(HttpMethod.Get, server.Url);
            using var get = await SendAsync(client, getRequest);
            Assert.That(await get.Content.ReadAsStringAsync(), Is.EqualTo("hello"));

            using var truncatedGet = new HttpRequestMessage(HttpMethod.Get, server.Url + "truncated");
            var exception = await NetAsyncAssert.ThrowsAsync<HttpRequestException>(() => SendAsync(client, truncatedGet));
            Assert.That(exception.InnerException, Is.InstanceOf<CurlException>());
            Assert.That(((CurlException)exception.InnerException!).ErrorCode, Is.EqualTo(CurlCode.PartialFile));
        });

        /// <summary>Checks that a HEAD request with nonempty or unknown-length content fails before data reaches the server.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Head_RejectsNonemptyOrUnknownLengthContentBeforeSending() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(200, string.Empty);
            using var client = new HttpClient(new CurlHttpMessageHandler());
            using var known = new HttpRequestMessage(HttpMethod.Head, server.Url) { Content = new ByteArrayContent(new byte[] { 1 }) };
            using var body = new UnseekableStream(new byte[] { 1 });
            using var unknown = new HttpRequestMessage(HttpMethod.Head, server.Url) { Content = new StreamContent(body) };

            await NetAsyncAssert.ThrowsAsync<NotSupportedException>(() => SendAsync(client, known));
            await NetAsyncAssert.ThrowsAsync<NotSupportedException>(() => SendAsync(client, unknown));

            Assert.That(body.Position, Is.Zero);
            Assert.That(server.RequestCount, Is.Zero);
        });

        /// <summary>Checks that an empty body publishes the response when the transfer completes.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Get_HandlesEmptyBody() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(204, string.Empty);
            using var client = new HttpClient(new CurlHttpMessageHandler());

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url),
                HttpCompletionOption.ResponseHeadersRead);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.Empty);
        });

        /// <summary>Checks that a seekable request body is uploaded with its content headers and length.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Post_UploadsSeekableContent() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(201, "created");
            using var client = new HttpClient(new CurlHttpMessageHandler());
            using var request = new HttpRequestMessage(HttpMethod.Post, server.Url)
            {
                Content = new StringContent("{\"a\":1}", Encoding.UTF8, "application/json")
            };

            using var response = await SendAsync(client, request);
            server.Requests.TryPeek(out var received);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(received!.Method, Is.EqualTo("POST"));
            Assert.That(received.BodyText, Is.EqualTo("{\"a\":1}"));
            Assert.That(received.GetHeader("Content-Type"), Does.StartWith("application/json"));
            Assert.That(received.GetHeader("Content-Length"), Is.EqualTo("7"));
        });

        /// <summary>Checks that a body of unknown length is uploaded with chunked transfer encoding.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Put_UploadsNonSeekableContentChunked() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(200, "ok");
            using var client = new HttpClient(new CurlHttpMessageHandler());
            var payload = Encoding.ASCII.GetBytes(new string('p', 5000));
            using var request = new HttpRequestMessage(HttpMethod.Put, server.Url)
            {
                Content = new StreamContent(new UnseekableStream(payload))
            };

            using var response = await SendAsync(client, request);
            server.Requests.TryPeek(out var received);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(received!.Method, Is.EqualTo("PUT"));
            Assert.That(received.GetHeader("Transfer-Encoding"), Is.EqualTo("chunked"));
            Assert.That(received.Body, Is.EqualTo(payload));
        });

        /// <summary>Checks that redirects are followed by default and the final block's headers replace the redirect's.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Redirect_IsFollowedByDefault() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) => request.Target == "/start"
                ? LoopbackHttpServer.WriteResponseAsync(stream, 302, Array.Empty<byte>(), "Location: /final", "X-Redirect: yes")
                : LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.ASCII.GetBytes("done")));
            using var client = new HttpClient(new CurlHttpMessageHandler());

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url + "start"));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("done"));
            Assert.That(response.Headers.Contains("X-Redirect"), Is.False);
            Assert.That(server.Requests.Select(x => x.Target), Is.EqualTo(new[] { "/start", "/final" }));
        });

        /// <summary>Checks that disabling redirects returns the redirect response itself.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Redirect_CanBeDisabled() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) =>
                LoopbackHttpServer.WriteResponseAsync(stream, 302, Array.Empty<byte>(), "Location: /final"));
            using var client = new HttpClient(new CurlHttpMessageHandler { AllowAutoRedirect = false });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url + "start"));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(response.Headers.Location!.OriginalString, Is.EqualTo("/final"));
            Assert.That(server.RequestCount, Is.EqualTo(1));
        });

        /// <summary>Checks that exceeding the redirect limit fails the request with a curl error.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Redirect_LimitFailsRequest() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) =>
                LoopbackHttpServer.WriteResponseAsync(stream, 302, Array.Empty<byte>(), "Location: /again"));
            using var client = new HttpClient(new CurlHttpMessageHandler { MaxAutomaticRedirections = 1 });

            var exception = await NetAsyncAssert.ThrowsAsync<HttpRequestException>(
                () => SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url)));

            Assert.That(exception.InnerException, Is.InstanceOf<CurlException>());
            Assert.That(server.RequestCount, Is.EqualTo(2));
        });

        /// <summary>Checks that an oversized header block aborts the transfer.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator HeaderLimit_FailsRequest() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(200, "x", "X-Large: " + new string('a', 600));
            using var client = new HttpClient(new CurlHttpMessageHandler { MaxResponseHeadersLength = 256 });

            var exception = await NetAsyncAssert.ThrowsAsync<HttpRequestException>(
                () => SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url)));

            Assert.That(exception.InnerException, Is.InstanceOf<CurlException>());
        });

        /// <summary>Checks that a refused connection fails with a coded curl error that carries the OS error.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ConnectionRefused_FailsWithCurlError() => UniTask.ToCoroutine(async () =>
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            using var client = new HttpClient(new CurlHttpMessageHandler());

            var exception = await NetAsyncAssert.ThrowsAsync<HttpRequestException>(
                () => SendAsync(client, new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/")));
            var curl = (CurlException)exception.InnerException!;

            Assert.That(curl.ErrorCode, Is.EqualTo(CurlCode.CouldNotConnect));
            Assert.That(curl.Message, Does.Contain("OS Error"));
        });

        /// <summary>Checks that the transfer timeout fails a request whose server never answers.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Timeout_WhileWaitingForHeadersFailsRequest() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) => Task.Delay(Timeout.Infinite, token));
            using var client = new HttpClient(new CurlHttpMessageHandler { Timeout = TimeSpan.FromMilliseconds(500) });

            var exception = await NetAsyncAssert.ThrowsAsync<TaskCanceledException>(
                () => SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url)));

            AssertCurlTimeout(exception, @"^Operation timed out after \d+ milliseconds");
        });

        /// <summary>
        /// Checks that a timeout while HttpClient buffers the body surfaces from SendAsync as the same timeout, so the
        /// usual "cancelled although my token was not" check recognises it.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Timeout_WhileBufferingContentFailsSend() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer(async (request, stream, token) =>
            {
                await LoopbackHttpServer.WriteAsync(stream, "HTTP/1.1 200 OK\r\nContent-Length: 100000\r\n\r\npartial");
                await stream.FlushAsync(token);
                await Task.Delay(Timeout.Infinite, token);
            });
            using var client = new HttpClient(new CurlHttpMessageHandler { Timeout = TimeSpan.FromSeconds(1) });
            using var cancellation = new CancellationTokenSource();

            var exception = await NetAsyncAssert.ThrowsAsync<TaskCanceledException>(
                () => SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url), token: cancellation.Token));

            Assert.That(cancellation.IsCancellationRequested, Is.False);
            AssertCurlTimeout(exception, @"^Operation timed out after \d+ milliseconds");
        });

        /// <summary>Checks that the transfer timeout keeps running after the headers and fails a stalled body read.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Timeout_CoversBodyRead() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer(async (request, stream, token) =>
            {
                await LoopbackHttpServer.WriteAsync(stream, "HTTP/1.1 200 OK\r\nContent-Length: 100000\r\n\r\npartial");
                await stream.FlushAsync(token);
                await Task.Delay(Timeout.Infinite, token);
            });
            using var client = new HttpClient(new CurlHttpMessageHandler { Timeout = TimeSpan.FromSeconds(1) });
            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url),
                HttpCompletionOption.ResponseHeadersRead);
            var body = await response.Content.ReadAsStreamAsync();

            var read = Task.Run(() => body.CopyTo(Stream.Null));
            var exception = await NetAsyncAssert.ThrowsAsync<TaskCanceledException>(async () =>
            {
                await NetAsyncAssert.CompletesWithin(read.ContinueWith(_ => { }), TimeoutMs, "Reading the body");
                await read;
            });

            AssertCurlTimeout(exception, @"^Operation timed out after \d+ milliseconds");
        });

        /// <summary>Checks that the connect timeout fails a request whose server accepts TCP but never answers the TLS handshake.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ConnectTimeout_StalledHandshakeFailsRequest() => UniTask.ToCoroutine(async () =>
        {
            // The kernel completes the TCP handshake from the backlog, so the TLS ClientHello simply goes unanswered.
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                using var client = new HttpClient(new CurlHttpMessageHandler { ConnectTimeout = TimeSpan.FromMilliseconds(500) });

                var exception = await NetAsyncAssert.ThrowsAsync<TaskCanceledException>(
                    () => SendAsync(client, new HttpRequestMessage(HttpMethod.Get, $"https://127.0.0.1:{port}/")));

                AssertCurlTimeout(exception, "(?i)(connection timed out after|connection timeout)");
            }
            finally
            {
                listener.Stop();
            }
        });

        /// <summary>
        /// Checks that the low-speed timeout fails a body read once the server stops sending. libcurl averages the speed
        /// over about five seconds, so the failure arrives roughly six to seven seconds after the headers.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LowSpeedTimeout_StalledBodyFailsRead() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer(async (request, stream, token) =>
            {
                await LoopbackHttpServer.WriteAsync(stream, "HTTP/1.1 200 OK\r\nContent-Length: 100000\r\n\r\npartial");
                await stream.FlushAsync(token);
                await Task.Delay(Timeout.Infinite, token);
            });
            using var client = new HttpClient(new CurlHttpMessageHandler { LowSpeedTimeout = TimeSpan.FromSeconds(1) });
            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url),
                HttpCompletionOption.ResponseHeadersRead);
            var body = await response.Content.ReadAsStreamAsync();

            var read = Task.Run(() => body.CopyTo(Stream.Null));
            var exception = await NetAsyncAssert.ThrowsAsync<TaskCanceledException>(async () =>
            {
                await NetAsyncAssert.CompletesWithin(read.ContinueWith(_ => { }), TimeoutMs, "Reading the body");
                await read;
            });

            AssertCurlTimeout(exception, @"^Operation too slow\. Less than 1 bytes/sec transferred the last 1 seconds$");
        });

        /// <summary>Writes headers after a delay, then a body at a steady rate of 48 KiB/s in 4.8 KiB pieces.</summary>
        /// <param name="stream">The connection stream.</param>
        /// <param name="headerDelayMs">How long to wait before the headers.</param>
        /// <param name="token">The server's cancellation token.</param>
        /// <returns>A task completing once 240 KiB of body have been written.</returns>
        private static async Task WriteSteadyBodyAsync(Stream stream, int headerDelayMs, CancellationToken token)
        {
            const int PieceLength = 4915;
            const int PieceCount = 50;
            await Task.Delay(headerDelayMs, token);
            await LoopbackHttpServer.WriteAsync(stream, $"HTTP/1.1 200 OK\r\nContent-Length: {PieceLength * PieceCount}\r\n\r\n");
            var piece = new byte[PieceLength];
            for (var i = 0; i < PieceCount; i++)
            {
                await stream.WriteAsync(piece, 0, piece.Length, token);
                await stream.FlushAsync(token);
                await Task.Delay(100, token);
            }
        }

        /// <summary>Checks that a body arriving steadily faster than the low-speed limit completes.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LowSpeedTimeout_SteadyBodyAboveLimitCompletes() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) => WriteSteadyBodyAsync(stream, 0, token));
            using var client = new HttpClient(new CurlHttpMessageHandler
            {
                LowSpeedTimeout = TimeSpan.FromSeconds(4),
                LowSpeedLimit = 32 * 1024
            });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));

            Assert.That((await response.Content.ReadAsByteArrayAsync()).Length, Is.EqualTo(4915 * 50));
        });

        /// <summary>
        /// Checks that the wait for the response counts towards the low-speed timeout: libcurl averages the speed over up
        /// to five seconds from the start of the transfer, so 2.3 s without a byte keep the average below the limit even
        /// after the same steady body starts arriving faster than it, and the transfer is aborted 4 s after it started.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LowSpeedTimeout_CountsWaitForResponse() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) => WriteSteadyBodyAsync(stream, 2300, token));
            using var client = new HttpClient(new CurlHttpMessageHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(2),
                LowSpeedTimeout = TimeSpan.FromSeconds(4),
                LowSpeedLimit = 32 * 1024
            });
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            var exception = await NetAsyncAssert.ThrowsAsync<TaskCanceledException>(
                () => SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url)));

            AssertCurlTimeout(exception, @"^Operation too slow\. Less than 32768 bytes/sec transferred the last 4 seconds$");
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)), "The steady body would need about 7.3 s in total.");
        });

        /// <summary>Checks that time spent paused on a full body buffer does not count towards the low-speed timeout.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LowSpeedTimeout_IgnoresPausedTransfer() => UniTask.ToCoroutine(async () =>
        {
            var payload = Enumerable.Range(0, 512 * 1024).Select(x => (byte)(x % 251)).ToArray();
            using var server = new LoopbackHttpServer((request, stream, token) => LoopbackHttpServer.WriteResponseAsync(stream, 200, payload));
            using var client = new HttpClient(new CurlHttpMessageHandler
            {
                ResponseBodyBufferSize = 4096,
                LowSpeedTimeout = TimeSpan.FromSeconds(1)
            });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url), HttpCompletionOption.ResponseHeadersRead);
            await Task.Delay(TimeSpan.FromSeconds(3));
            var read = Task.Run(async () =>
            {
                using var body = await response.Content.ReadAsStreamAsync();
                using var copy = new MemoryStream();
                body.CopyTo(copy);
                return copy.ToArray();
            });
            await NetAsyncAssert.CompletesWithin(read, TimeoutMs, "Reading the body");

            Assert.That(read.Result, Is.EqualTo(payload));
        });

        /// <summary>Checks that cancelling while waiting for headers cancels the request.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Cancellation_WhileWaitingForHeadersCancelsRequest() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) => Task.Delay(Timeout.Infinite, token));
            using var client = new HttpClient(new CurlHttpMessageHandler());
            using var cancellation = new CancellationTokenSource();

            var send = client.SendAsync(new HttpRequestMessage(HttpMethod.Get, server.Url), cancellation.Token);
            Assert.That(await server.WaitForRequestsAsync(1), Is.True);
            cancellation.Cancel();

            await NetAsyncAssert.CompletesWithin(send.ContinueWith(_ => { }), TimeoutMs, "The cancelled request");
            Assert.That(send.IsCanceled, Is.True);
        });

        /// <summary>Checks that an already cancelled token cancels the request before it is sent.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Cancellation_PreCancelledTokenCancelsRequest() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(200, "x");
            using var handler = new CurlHttpMessageHandler();
            using var invoker = new HttpMessageInvoker(handler);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            var send = invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, server.Url), cancellation.Token);
            await NetAsyncAssert.CompletesWithin(send.ContinueWith(_ => { }), TimeoutMs, "The cancelled request");

            Assert.That(send.IsCanceled, Is.True);
        });

        /// <summary>Checks that disposing a response mid-body releases the transfer and keeps the handler usable.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ResponseDisposal_MidBodyReleasesTransfer() => UniTask.ToCoroutine(async () =>
        {
            var calls = 0;
            using var server = new LoopbackHttpServer(async (request, stream, token) =>
            {
                if (Interlocked.Increment(ref calls) > 1)
                {
                    await LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.ASCII.GetBytes("second"));
                    return;
                }
                await LoopbackHttpServer.WriteAsync(stream, "HTTP/1.1 200 OK\r\nContent-Length: 100000\r\n\r\npartial");
                await stream.FlushAsync(token);
                await Task.Delay(Timeout.Infinite, token);
            });
            using var client = new HttpClient(new CurlHttpMessageHandler());

            var first = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url), HttpCompletionOption.ResponseHeadersRead);
            var stream = await first.Content.ReadAsStreamAsync();
            var buffer = new byte[7];
            var read = await Task.Run(() => stream.Read(buffer, 0, buffer.Length));
            first.Dispose();
            using var second = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));

            Assert.That(Encoding.ASCII.GetString(buffer, 0, read), Is.EqualTo("partial".Substring(0, read)));
            Assert.That(await second.Content.ReadAsStringAsync(), Is.EqualTo("second"));
        });

        /// <summary>Checks that aborting a published response makes its body fail with cancellation.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Abort_FailsBodyReads() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer(async (request, stream, token) =>
            {
                await LoopbackHttpServer.WriteAsync(stream, "HTTP/1.1 200 OK\r\nContent-Length: 100000\r\n\r\npartial");
                await stream.FlushAsync(token);
                await Task.Delay(Timeout.Infinite, token);
            });
            using var client = new HttpClient(new CurlHttpMessageHandler());
            using var response = (CurlResponse)await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url),
                HttpCompletionOption.ResponseHeadersRead);
            var stream = await response.Content.ReadAsStreamAsync();

            response.Abort();

            Assert.Throws<OperationCanceledException>(() => stream.Read(new byte[16], 0, 16));
        });

        /// <summary>Checks that a large body streams completely through a small buffer, pausing and resuming the transfer.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LargeBody_StreamsThroughSmallBuffer() => UniTask.ToCoroutine(async () =>
        {
            var payload = Enumerable.Range(0, 512 * 1024).Select(x => (byte)(x % 251)).ToArray();
            using var server = new LoopbackHttpServer((request, stream, token) => LoopbackHttpServer.WriteResponseAsync(stream, 200, payload));
            using var client = new HttpClient(new CurlHttpMessageHandler { ResponseBodyBufferSize = 4096 });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url), HttpCompletionOption.ResponseHeadersRead);
            var read = Task.Run(async () =>
            {
                using var body = await response.Content.ReadAsStreamAsync();
                using var copy = new MemoryStream();
                var buffer = new byte[1024];
                int count;
                while ((count = body.Read(buffer, 0, buffer.Length)) > 0)
                {
                    copy.Write(buffer, 0, count);
                }
                return copy.ToArray();
            });
            await NetAsyncAssert.CompletesWithin(read, TimeoutMs, "Reading the body");

            Assert.That(read.Result, Is.EqualTo(payload));
        });

        /// <summary>Checks that chunked responses with trailers are decoded and trailers stay out of the headers.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ChunkedResponse_IgnoresTrailers() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) => LoopbackHttpServer.WriteAsync(stream,
                "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nTrailer: X-Checksum\r\nConnection: close\r\n\r\n" +
                "5\r\nhello\r\n6\r\n world\r\n0\r\nX-Checksum: 42\r\n\r\n"));
            using var client = new HttpClient(new CurlHttpMessageHandler());

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));

            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("hello world"));
            Assert.That(response.Headers.Contains("X-Checksum"), Is.False);
        });

        /// <summary>Checks that request cookies are sent and response cookies are stored.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Cookies_AreSentAndStored() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(200, "ok", "Set-Cookie: token=xyz; Path=/");
            var cookies = new CookieContainer();
            var uri = new Uri(server.Url);
            cookies.Add(uri, new Cookie("session", "abc"));
            using var client = new HttpClient(new CurlHttpMessageHandler { CookieContainer = cookies });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));
            server.Requests.TryPeek(out var received);

            Assert.That(received!.GetHeader("Cookie"), Is.EqualTo("session=abc"));
            Assert.That(cookies.GetCookies(uri)["token"]!.Value, Is.EqualTo("xyz"));
        });

        /// <summary>Checks cookie isolation and manual redirects while the parent transport keeps its defaults.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Sessions_ShareTransportWithoutSharingCookieStores()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var server = new LoopbackHttpServer((request, stream, token) => request.Target == "/redirect"
                    ? LoopbackHttpServer.WriteResponseAsync(stream, 302, Array.Empty<byte>(), "Location: /target", "Set-Cookie: player=one; Path=/")
                    : LoopbackHttpServer.WriteResponseAsync(stream, 200, Array.Empty<byte>()));
                using var transport = new CurlHttpMessageHandler { CookieContainer = new CookieContainer() };
                var cookies = new CookieContainer();
                using (var signedIn = new HttpClient(transport.CreateSessionHandler(cookies)))
                {
                    using var redirect = await SendAsync(signedIn, new HttpRequestMessage(HttpMethod.Get, server.Url + "redirect"));
                    Assert.That(redirect.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                }
                using var background = new HttpClient(transport.CreateSessionHandler(cookies));
                using var guest = new HttpClient(transport.CreateSessionHandler(new CookieContainer()));
                using var download = new HttpClient(transport.CreateSessionHandler(null));
                using var memberResponse = await SendAsync(background, new HttpRequestMessage(HttpMethod.Get, server.Url + "feed"));
                using var guestResponse = await SendAsync(guest, new HttpRequestMessage(HttpMethod.Get, server.Url + "guest"));
                using var publicResponse = await SendAsync(download, new HttpRequestMessage(HttpMethod.Get, server.Url + "public"));
                var requests = server.Requests.ToArray();
                Assert.That(requests, Has.Length.EqualTo(4));
                Assert.That(requests[1].GetHeader("Cookie"), Is.EqualTo("player=one"));
                Assert.That(requests[2].GetHeader("Cookie"), Is.Null);
                Assert.That(requests[3].GetHeader("Cookie"), Is.Null);
                Assert.That(transport.CookieContainer!.Count, Is.Zero);
                Assert.That(transport.AllowAutoRedirect, Is.True);
            });
        }

        /// <summary>Checks that pre-authentication sends basic credentials with the first request.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Credentials_PreAuthenticateSendsBasicAuth() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(200, "ok");
            using var client = new HttpClient(new CurlHttpMessageHandler
            {
                Credentials = new NetworkCredential("user", "pass"),
                PreAuthenticate = true
            });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));
            server.Requests.TryPeek(out var received);

            Assert.That(received!.GetHeader("Authorization"), Is.EqualTo("Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("user:pass"))));
        });

        /// <summary>Checks that without pre-authentication credentials are sent after the server's challenge.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Credentials_AnswerChallenge() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) => request.GetHeader("Authorization") is null
                ? LoopbackHttpServer.WriteResponseAsync(stream, 401, Array.Empty<byte>(), "WWW-Authenticate: Basic realm=\"test\"")
                : LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.ASCII.GetBytes("authorized")));
            using var client = new HttpClient(new CurlHttpMessageHandler { Credentials = new NetworkCredential("user", "pass") });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("authorized"));
            Assert.That(server.Requests.First().GetHeader("Authorization"), Is.Null);
        });

        /// <summary>Checks that default credentials request Windows authentication when libcurl supports it, or fail as not built in.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Credentials_DefaultCredentialsDependOnBuildFeatures() => UniTask.ToCoroutine(async () =>
        {
            const int ntlm = 1 << 4;
            const int spnego = 1 << 8;
            using var server = LoopbackHttpServer.Respond(200, "ok");
            using var client = new HttpClient(new CurlHttpMessageHandler { UseDefaultCredentials = true });
            var supported = (Features() & (ntlm | spnego)) != 0;

            if (supported)
            {
                using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
            else
            {
                var exception = await NetAsyncAssert.ThrowsAsync<CurlException>(
                    () => SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url)));
                Assert.That(exception.ErrorCode, Is.EqualTo(CurlCode.NotBuiltIn));
            }
        });

        /// <summary>Checks that requests go through a configured proxy with proxy credentials.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Proxy_ForwardsAbsoluteRequestWithCredentials() => UniTask.ToCoroutine(async () =>
        {
            using var proxy = LoopbackHttpServer.Respond(200, "proxied");
            using var client = new HttpClient(new CurlHttpMessageHandler
            {
                UseProxy = true,
                Proxy = new WebProxy(proxy.Url),
                DefaultProxyCredentials = new NetworkCredential("proxy", "secret")
            });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, "http://target.invalid/resource"));
            proxy.Requests.TryPeek(out var received);

            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("proxied"));
            Assert.That(received!.Target, Is.EqualTo("http://target.invalid/resource"));
            Assert.That(received.GetHeader("Proxy-Authorization"), Is.EqualTo("Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("proxy:secret"))));
        });

        /// <summary>Checks that an HTTP/1.1 proxy cannot forward an HTTP/2-only request as an HTTP/1.1 GET.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Proxy_Http2OnlyRequestsRequireTunnel() => UniTask.ToCoroutine(async () =>
        {
            if (((CurlFeatures)Features() & CurlFeatures.Http2) == 0)
            {
                Assert.Ignore("The loaded libcurl lacks HTTP/2 support.");
            }

            using var proxy = LoopbackHttpServer.Respond(403, "tunnel refused");
            using var client = new HttpClient(new CurlHttpMessageHandler
            {
                EnabledHttpVersions = CurlHttpVersions.Http2,
                UseProxy = true,
                Proxy = new WebProxy(proxy.Url)
            });

            await NetAsyncAssert.ThrowsAsync<HttpRequestException>(
                () => SendAsync(client, new HttpRequestMessage(HttpMethod.Get, "http://target.invalid/resource")));

            var received = proxy.Requests.Single();
            Assert.That(received.Method, Is.EqualTo("CONNECT"));
            Assert.That(received.Target, Is.EqualTo("target.invalid:80"));
        });

        /// <summary>Checks that a proxy which bypasses local addresses lets loopback requests go directly.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Proxy_BypassedForLocalAddresses() => UniTask.ToCoroutine(async () =>
        {
            using var server = LoopbackHttpServer.Respond(200, "direct");
            using var client = new HttpClient(new CurlHttpMessageHandler
            {
                UseProxy = true,
                Proxy = new WebProxy("http://127.0.0.1:1", true)
            });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));

            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("direct"));
            Assert.That(server.Requests.Single().Target, Is.EqualTo("/"));
        });

        /// <summary>Checks that gzip decompression is requested and applied when enabled.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Decompression_DecodesGzip() => UniTask.ToCoroutine(async () =>
        {
            using var compressed = new MemoryStream();
            using (var gzip = new GZipStream(compressed, CompressionMode.Compress, true))
            {
                var text = Encoding.ASCII.GetBytes("decompressed text");
                gzip.Write(text, 0, text.Length);
            }
            var bytes = compressed.ToArray();
            using var server = new LoopbackHttpServer((request, stream, token) =>
                LoopbackHttpServer.WriteResponseAsync(stream, 200, bytes, "Content-Encoding: gzip"));
            using var client = new HttpClient(new CurlHttpMessageHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate });

            using var response = await SendAsync(client, new HttpRequestMessage(HttpMethod.Get, server.Url));
            server.Requests.TryPeek(out var received);

            Assert.That(received!.GetHeader("Accept-Encoding"), Is.EqualTo("gzip,deflate"));
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("decompressed text"));
        });

        /// <summary>Checks that concurrent requests on one handler all complete.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ConcurrentRequests_AllComplete() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) =>
                LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.ASCII.GetBytes(request.Target)));
            using var client = new HttpClient(new CurlHttpMessageHandler { MaxConnectionsPerServer = 2 });

            var requests = Enumerable.Range(0, 6).Select(i => client.GetStringAsync(server.Url + i)).ToArray();
            var all = Task.WhenAll(requests);
            await NetAsyncAssert.CompletesWithin(all, TimeoutMs, "The concurrent requests");

            Assert.That(all.Result, Is.EqualTo(Enumerable.Range(0, 6).Select(i => "/" + i).ToArray()));
        });

        /// <summary>Checks that disposing the handler fails a request that is still waiting for its response.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator HandlerDisposal_FailsPendingRequest() => UniTask.ToCoroutine(async () =>
        {
            using var server = new LoopbackHttpServer((request, stream, token) => Task.Delay(Timeout.Infinite, token));
            var handler = new CurlHttpMessageHandler();
            using var invoker = new HttpMessageInvoker(handler);

            var send = invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, server.Url), CancellationToken.None);
            Assert.That(await server.WaitForRequestsAsync(1), Is.True);
            handler.Dispose();
            await NetAsyncAssert.CompletesWithin(send.ContinueWith(_ => { }), TimeoutMs, "The abandoned request");

            Assert.That(send.IsFaulted, Is.True);
            Assert.That(send.Exception!.InnerException, Is.InstanceOf<HttpRequestException>());
            Assert.That(send.Exception.InnerException!.InnerException, Is.InstanceOf<ObjectDisposedException>());
            Assert.ThrowsAsync<ObjectDisposedException>(() => invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, server.Url), CancellationToken.None));
        });

        /// <summary>A readable stream that cannot seek, so uploads of it have no known length.</summary>
        private sealed class UnseekableStream : MemoryStream
        {
            /// <summary>Creates a stream over the given bytes.</summary>
            /// <param name="bytes">The bytes to read.</param>
            public UnseekableStream(byte[] bytes) : base(bytes)
            {
            }

            /// <inheritdoc />
            public override bool CanSeek => false;
        }
    }
}
