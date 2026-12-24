using UserProfile = MajdataNet.Client.Models.UserProfile;
using Cysharp.Threading.Tasks;
using MajdataPlay.Net;
using MajdataPlay.Net.Curl;
using MajdataPlay.Tests.Plugins.Net;
using NUnit.Framework;
using System;
using System.Collections;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Net
{
    /// <summary>Exercises the SDK, the host's HTTP channels and libcurl against local HTTP responses.</summary>
    public class OnlineSessionTransportTests
    {
        /// <summary>Checks account isolation, recommendation cookies and anonymous range redirects.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Cookies_AreSharedOnlyWithinOneEndpoint()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var token = timeout.Token;
                using var server = new LoopbackHttpServer((request, stream, _) =>
                {
                    if (request.Target.EndsWith("/account/Login"))
                    {
                        return LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.UTF8.GetBytes("{}"), "Set-Cookie: test=member; Path=/");
                    }
                    if (request.Target.EndsWith("/account/profile"))
                    {
                        return LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.UTF8.GetBytes("{\"username\":\"player\"}"));
                    }
                    if (request.Target.EndsWith("/track"))
                    {
                        return LoopbackHttpServer.WriteResponseAsync(stream, 302, Array.Empty<byte>(), "Location: /public", "hash: AQID");
                    }
                    if (request.Target == "/public")
                    {
                        return LoopbackHttpServer.WriteResponseAsync(stream, 206, new byte[] { 3 }, "Content-Range: bytes 2-2/3");
                    }
                    return LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.UTF8.GetBytes("[]"));
                });
                using var transport = new CurlHttpMessageHandler();
                using var sessions = new OnlineSessions(transport.CreateSessionHandler);
                var root = new Uri(server.Url + "proxy/api");
                var endpoint = new ApiEndpoint { Url = root };
                var member = sessions.GetContext(endpoint);
                var guest = sessions.GetContext(new ApiEndpoint { Url = root });
                Assert.That(await member.Account.LoginAsync("player", "test", token), Is.Null);
                Assert.That(await member.Catalog.GetFeedAsync(0, 10, token), Is.Empty);
                Assert.That(await guest.Catalog.GetListAsync(token), Is.Empty);
                var response = await member.Client.Files.OpenTrackAsync(Guid.NewGuid(), new RangeHeaderValue(2, null), token);
                using var download = response.Value;
                Assert.That(download, Is.Not.Null);
                Assert.That(download!.Sha256Base64, Is.EqualTo("AQID"));
                Assert.That(download.ContentRange!.From, Is.EqualTo(2));
                Assert.That(download.Content.ReadByte(), Is.EqualTo(3));
                var requests = server.Requests.ToArray();
                Assert.That(requests, Has.Length.EqualTo(6));
                foreach (var request in requests)
                {
                    Assert.That(request.GetHeader("User-Agent"), Is.EqualTo(MajEnv.HTTP_USER_AGENT), request.Target);
                }
                Assert.That(requests[0].Target, Is.EqualTo("/proxy/api/account/Login"));
                Assert.That(requests[1].Target, Is.EqualTo("/proxy/api/account/profile"));
                Assert.That(requests[1].GetHeader("Cookie"), Is.EqualTo("test=member"));
                Assert.That(member.UserProfile!.Username, Is.EqualTo("player"));
                Assert.That(guest.UserProfile, Is.Null);
                Assert.That(requests[2].GetHeader("Cookie"), Is.EqualTo("test=member"));
                Assert.That(requests[3].GetHeader("Cookie"), Is.Null);
                Assert.That(requests[4].GetHeader("Cookie"), Is.EqualTo("test=member"));
                Assert.That(requests[5].GetHeader("Cookie"), Is.Null);
                Assert.That(requests[5].GetHeader("Range"), Is.EqualTo("bytes=2-"));
                sessions.Reset();
                member.SetUserProfile(new UserProfile { Username = "player" });
                Assert.That(member.IsLoggedIn, Is.False);
                Assert.That(await sessions.GetContext(endpoint).Catalog.GetListAsync(token), Is.Empty);
                Assert.That(server.Requests.ToArray()[6].GetHeader("Cookie"), Is.Null);
            });
        }

        /// <summary>Checks that a missing login profile cannot leave the next attempt signed into the wrong account.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoginAsync_UnconfirmedProfileDropsOnlyTheAccountCookie()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var token = timeout.Token;
                using var server = new LoopbackHttpServer((request, stream, _) =>
                {
                    if (request.Target.EndsWith("/account/Login"))
                    {
                        return LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.UTF8.GetBytes("{}"),
                            "Set-Cookie: token=unconfirmed; Path=/", "Set-Cookie: machine-id=cabinet; Path=/");
                    }
                    return LoopbackHttpServer.WriteResponseAsync(stream, 404, Array.Empty<byte>());
                });
                using var transport = new CurlHttpMessageHandler();
                using var sessions = new OnlineSessions(transport.CreateSessionHandler);
                var context = sessions.GetContext(new ApiEndpoint { Url = new Uri(server.Url + "api/") });

                Assert.That(await context.Account.LoginAsync("first", "test", token), Is.Not.Null);
                Assert.That(context.UserProfile, Is.Null);
                Assert.That(await context.Account.LoginAsync("second", "test", token), Is.Not.Null);
                var requests = server.Requests.ToArray();
                Assert.That(requests, Has.Length.EqualTo(4));
                Assert.That(requests[1].GetHeader("Cookie"), Does.Contain("token=unconfirmed"));
                Assert.That(requests[2].GetHeader("Cookie"), Is.EqualTo("machine-id=cabinet"));
            });
        }

        /// <summary>Checks that a failed logout cannot give the next player the previous player's cookies.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LogoutAllAsync_RetainsOnlyCabinetCookiesAfterFailure()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var token = timeout.Token;
                using var server = new LoopbackHttpServer((request, stream, _) =>
                {
                    if (request.Target.EndsWith("/account/Login"))
                    {
                        return LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.UTF8.GetBytes("{}"),
                            "Set-Cookie: machine-id=cabinet; Path=/", "Set-Cookie: machine-token=registration; Path=/",
                            "Set-Cookie: token=player; Path=/", "Set-Cookie: other=private; Path=/api/");
                    }
                    if (request.Target.EndsWith("/account/profile"))
                    {
                        return LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.UTF8.GetBytes("{\"username\":\"player\"}"));
                    }
                    if (request.Target.EndsWith("/account/logout"))
                    {
                        return LoopbackHttpServer.WriteResponseAsync(stream, 503, Array.Empty<byte>());
                    }
                    return LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.UTF8.GetBytes("[]"));
                });
                using var transport = new CurlHttpMessageHandler();
                using var sessions = new OnlineSessions(transport.CreateSessionHandler);
                var endpoint = new ApiEndpoint { Url = new Uri(server.Url + "api") };
                var player = sessions.GetContext(endpoint);
                player.Machine.IsSupported = true;
                player.Machine.IsRegistered = true;
                Assert.That(await player.Account.LoginAsync("player", "test", token), Is.Null);

                await sessions.LogoutAllAsync(token);
                var guest = sessions.GetContext(endpoint);
                Assert.That(guest.IsLoggedIn, Is.False);
                Assert.That(guest.Machine.IsRegistered, Is.True);
                Assert.That(guest.Machine.IsSupported, Is.True);
                Assert.That(await guest.Catalog.GetListAsync(token), Is.Empty);
                var requests = server.Requests.ToArray();
                Assert.That(requests, Has.Length.EqualTo(4));
                Assert.That(requests[2].GetHeader("Cookie"), Does.Contain("token=player"));
                Assert.That(requests[3].GetHeader("Cookie")!.Split(new[] { "; " }, StringSplitOptions.None),
                    Is.EquivalentTo(new[] { "machine-id=cabinet", "machine-token=registration" }));
                player.SetUserProfile(new UserProfile { Username = "player" });
                Assert.That(sessions.IsLoggedIn(endpoint), Is.False);
            });
        }

        /// <summary>Checks that exiting the list interrupts foreground reads while the feed finishes normally.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CancelForegroundRequests_LeavesFeedRunning()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var token = timeout.Token;
                var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var server = new LoopbackHttpServer(async (request, stream, cancellation) =>
                {
                    await gate.Task.ConfigureAwait(false);
                    await LoopbackHttpServer.WriteResponseAsync(stream, 200, Encoding.UTF8.GetBytes("[]")).ConfigureAwait(false);
                });
                using var transport = new CurlHttpMessageHandler();
                using var sessions = new OnlineSessions(transport.CreateSessionHandler);
                var context = sessions.GetContext(new ApiEndpoint { Url = new Uri(server.Url) });
                context.SetUserProfile(new UserProfile { Username = "player" });
                var foreground = context.Catalog.GetListAsync(token).AsTask();
                var background = context.Catalog.GetFeedAsync(0, 10, token).AsTask();
                try
                {
                    Assert.That(await server.WaitForRequestsAsync(2), Is.True);
                    sessions.CancelForegroundRequests();
                    try
                    {
                        await foreground;
                        Assert.Fail("The foreground read should be canceled.");
                    }
                    catch (OperationCanceledException)
                    {
                        Assert.That(token.IsCancellationRequested, Is.False);
                    }
                    Assert.That(background.IsCompleted, Is.False);
                }
                finally
                {
                    gate.TrySetResult(true);
                }
                Assert.That(await background, Is.Empty);
                Assert.That(server.RequestCount, Is.EqualTo(2));
            });
        }
    }
}
