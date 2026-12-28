using Sdk = MajdataNet.Client.Models;
using ChartChangeKind = MajdataNet.Client.Models.ChartChangeKind;
using CommentSort = MajdataNet.Client.Models.CommentSort;
using UserProfile = MajdataNet.Client.Models.UserProfile;
using MajdataNet.Client;
using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using MajdataPlay.Diagnostics;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Settings;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.Misc.Support;
using MajdataPlay.Tests.Game.Scenes.PlayMode.Support;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Net
{
    /// <summary>
    /// Covers request building, response handling, retries and caching of <see cref="OnlineSessions"/>. Every request is answered
    /// by a stub HTTP handler, so no network access happens.
    /// </summary>
    public class OnlineTests
    {
        /// <summary>The text identifying the warning about a score refused as too large.</summary>
        private const string TooLargeWarning = "refused the score with its recording as too large";

        /// <summary>The stub HTTP clients.</summary>
        private StubHttpScope _http = null!;

        /// <summary>The endpoint used by the test.</summary>
        private ApiEndpoint _endpoint = null!;

        /// <summary>The temporary storage for online song caches.</summary>
        private TemporaryDirectory _temporary = null!;

        /// <summary>Installs the stub clients and a fresh endpoint.</summary>
        [SetUp]
        public void SetUp()
        {
            _http = new StubHttpScope();
            _temporary = new TemporaryDirectory();
            _endpoint = new ApiEndpoint
            {
                Name = "Server",
                Url = new Uri("https://api.invalid/api/"),
                Username = "user",
                Password = "pass"
            };
        }

        /// <summary>Restores the HTTP clients.</summary>
        [TearDown]
        public void TearDown()
        {
            _http.Dispose();
            _temporary.Dispose();
        }

        /// <summary>Gets the same session used by the account, machine and chart APIs.</summary>
        private ApiEndpointContext Context => MajEnv.Online.GetContext(_endpoint);

        /// <summary>Creates an online song served by the test endpoint.</summary>
        /// <param name="chartId">The identifier of the chart, or null for a new one.</param>
        /// <returns>The online song.</returns>
        private OnlineSongDetail CreateSong(string? chartId = null)
        {
            var detail = new MajnetSongDetail
            {
                Id = chartId ?? Guid.NewGuid().ToString(),
                Title = "Song",
                Artist = "Artist",
                Hash = "aGFzaA==",
                Levels = new[] { "1", "2" },
                Uploader = "uploader",
                Designer = "designer",
                Tags = new[] { "tag" },
            };
            var cache = new OnlineChartCache(
                new ObjectStore(_temporary.Directory.CreateDirectory("Objects"), _temporary.Directory.CreateDirectory("Partials")),
                false);
            return new OnlineSongDetail(_endpoint, detail, cache.CreateTransientRecord(_endpoint, detail));
        }

        /// <summary>Checks that a missing endpoint and unset credentials are rejected without a request.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoginAsync_RejectsMissingCredentials()
        {
            return UniTask.ToCoroutine(async () =>
            {
                Assert.Throws<ArgumentNullException>(() => MajEnv.Online.GetContext(null!));
                var placeholder = await Context.Account.LoginAsync("YourUsername", "x");
                var empty = await Context.Account.LoginAsync("user", string.Empty);

                Assert.That(placeholder, Is.EqualTo("MAJTEXT_ONLINE_USERNAME_OR_PASSWORD_UNSET"));
                Assert.That(empty, Is.Not.Null);
                Assert.That(_http.Requests, Is.Empty);
            });
        }

        /// <summary>Checks that a successful login posts the hashed password and marks the user as logged in.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoginAsync_SucceedsOnce()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.Responder = request => request.Method == HttpMethod.Get
                    ? StubHttpScope.Respond(HttpStatusCode.OK, "{\"username\":\"player\",\"nickname\":\"Player\"}")
                    : StubHttpScope.Respond(HttpStatusCode.OK, "{}");

                var first = await Context.Account.LoginAsync("player@example.invalid", "secret-password");
                var second = await Context.Account.LoginAsync("player@example.invalid", "secret-password");

                Assert.That(first, Is.Null);
                Assert.That(second, Is.Null);
                Assert.That(Context.IsLoggedIn, Is.True);
                Assert.That(Context.UserProfile!.Username, Is.EqualTo("player"));
                Assert.That(Context.AuthUsername, Is.EqualTo("player@example.invalid"));
                Assert.That(_http.Requests, Has.Length.EqualTo(2));
                Assert.That(_http.Requests[1].Uri.AbsolutePath, Is.EqualTo("/api/account/profile"));
                var request = _http.Requests[0];
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.Uri.AbsoluteUri, Is.EqualTo("https://api.invalid/api/account/Login"));
                Assert.That(request.Body, Does.Contain("player@example.invalid"));
                Assert.That(request.Body, Does.Not.Contain("secret-password"));
            });
        }

        /// <summary>Checks that concurrent logins share the confirmed session and logouts reset local state.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ConcurrentLogins_ShareOneProfileAndCanceledLogoutClearsTheSession()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.OK, "{\"username\":\"user\"}");
                var account = Context.Account;
                var results = await Task.WhenAll(account.LoginAsync("user", "pass").AsTask(), account.LoginAsync("user", "pass").AsTask());
                Assert.That(results, Is.All.Null);
                Assert.That(_http.Requests, Has.Length.EqualTo(2));
                Assert.That(Context.IsLoggedIn, Is.True);
                var canceled = false;
                try
                {
                    await MajEnv.Online.LogoutAllAsync(new CancellationToken(true));
                }
                catch (OperationCanceledException)
                {
                    canceled = true;
                }
                Assert.That(canceled, Is.True);
                Assert.That(Context.IsLoggedIn, Is.False);
                Assert.That(Context.UserProfile, Is.Null);
                Assert.That(_http.Requests.Count(request => request.Method == HttpMethod.Post), Is.EqualTo(1));
                Assert.That(_http.Requests, Has.Length.EqualTo(2));
            });
        }

        /// <summary>Checks the messages produced for each kind of rejected login.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoginAsync_MapsRejectionMessages()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var cases = new (HttpStatusCode Status, string Body, string Message)[]
                {
                    (HttpStatusCode.Unauthorized, "{}", "MAJTEXT_ONLINE_USERNAME_OR_PASSWORD_INCORRECT"),
                    (HttpStatusCode.Forbidden, "{\"code\":11}", "MAJTEXT_ONLINE_ACCOUNT_PENDING_VERIFICATION"),
                    (HttpStatusCode.Forbidden, "{\"code\":12}", "MAJTEXT_ONLINE_ACCOUNT_BANNED"),
                    (HttpStatusCode.Forbidden, "{\"code\":60004}", "MAJTEXT_ONLINE_ACCOUNT_PENDING_VERIFICATION"),
                    (HttpStatusCode.Forbidden, "{\"code\":60005}", "MAJTEXT_ONLINE_ACCOUNT_BANNED"),
                    (HttpStatusCode.Forbidden, "{\"code\":69999}", "MAJTEXT_ONLINE_ACCESS_FORBIDDEN"),
                    (HttpStatusCode.Forbidden, "{}", "MAJTEXT_ONLINE_ACCESS_FORBIDDEN"),
                    (HttpStatusCode.Forbidden, "{\"code\":null}", "MAJTEXT_ONLINE_ACCESS_FORBIDDEN"),
                    (HttpStatusCode.Forbidden, "not json", "MAJTEXT_ONLINE_ACCESS_FORBIDDEN"),
                };
                foreach (var (status, body, message) in cases)
                {
                    _http.RespondWith(status, body);

                    var response = await Context.Account.LoginAsync("user", "pass");

                    Assert.That(response, Is.EqualTo(message));
                    Assert.That(Context.IsLoggedIn, Is.False);
                }
            });
        }

        /// <summary>Checks that a forbidden response meaning "already logged in" counts as success.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoginAsync_AlreadyLoggedIn()
        {
            return UniTask.ToCoroutine(async () =>
            {
                foreach (var code in new[] { 60001, 0 })
                {
                    Context.SetUserProfile(null);
                    _http.Responder = request => request.Method == HttpMethod.Get
                        ? StubHttpScope.Respond(HttpStatusCode.OK, "{\"username\":\"player\"}")
                        : StubHttpScope.Respond(HttpStatusCode.Forbidden, "{\"code\":" + code + "}");
                    var before = _http.Requests.Length;

                    var response = await Context.Account.LoginAsync("user", "pass");

                    Assert.That(response, Is.Null, "Business code: " + code);
                    Assert.That(Context.IsLoggedIn, Is.True);
                    Assert.That(Context.UserProfile!.Username, Is.EqualTo("player"));
                    Assert.That(_http.Requests.Length - before, Is.EqualTo(2));
                }
            });
        }

        /// <summary>Checks that an accepted password without a usable server profile cannot supply a ranking identity.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoginAsync_UnconfirmedProfileNeverUsesTheSubmittedEmail()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.Responder = request => request.Method == HttpMethod.Get
                    ? StubHttpScope.Respond(HttpStatusCode.ServiceUnavailable, "{}")
                    : StubHttpScope.Respond(HttpStatusCode.OK, "{}");

                Assert.That(await Context.Account.LoginAsync("test@example.invalid", "password"), Is.Not.Null);
                Assert.That(Context.UserProfile, Is.Null);
                Assert.That(Context.IsLoggedIn, Is.False);
                Assert.That(_http.Requests.Count(request => request.Method == HttpMethod.Post), Is.EqualTo(1));
            });
        }

        /// <summary>Checks the granted profile fallback, full profile refresh and definitive rejection.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ConfirmAuthorizationAsync_ResolvesTheGrantedAccount()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var grant = new UserProfile { Username = "player", Nickname = "QR" };
                _http.RespondWith(HttpStatusCode.ServiceUnavailable);
                Assert.That(await Context.Account.ConfirmAuthorizationAsync(grant), Is.SameAs(grant));
                Assert.That(Context.UserProfile, Is.SameAs(grant));
                Assert.That(Context.AuthMethod, Is.EqualTo(NetAuthMethodOption.QRCode));

                _http.RespondWith(HttpStatusCode.OK, "{\"username\":\"player\",\"avatarId\":\"picture\"}");
                var profile = await Context.Account.ConfirmAuthorizationAsync(grant);
                Assert.That(profile!.AvatarId, Is.EqualTo("picture"));
                Assert.That(Context.UserProfile, Is.SameAs(profile));

                _http.RespondWith(HttpStatusCode.Unauthorized);
                Assert.That(await Context.Account.ConfirmAuthorizationAsync(grant), Is.Null);
                Assert.That(Context.UserProfile, Is.Null);
            });
        }

        /// <summary>Checks that heartbeat refreshes metadata, retains it on transient failures and expires a rejected session.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator HeartbeatAsync_PublishesTheCurrentServerProfile()
        {
            return UniTask.ToCoroutine(async () =>
            {
                Context.SetUserProfile(new UserProfile { Username = "player", Nickname = "old" });
                _http.RespondWith(HttpStatusCode.OK, "{\"username\":\"player\",\"nickname\":\"updated\"}");
                await MajEnv.Online.HeartbeatAsync();
                var profile = Context.UserProfile;
                Assert.That(profile!.Nickname, Is.EqualTo("updated"));

                _http.RespondWith(HttpStatusCode.ServiceUnavailable);
                await MajEnv.Online.HeartbeatAsync();
                Assert.That(Context.UserProfile, Is.SameAs(profile));

                _http.RespondWith(HttpStatusCode.Unauthorized);
                await MajEnv.Online.HeartbeatAsync();
                Assert.That(Context.UserProfile, Is.Null);
                Assert.That(Context.IsLoggedIn, Is.False);
            });
        }

        /// <summary>Checks that the profile request updates the login state.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetProfileAsync_TracksLoginState()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.OK, "{\"username\":\"player\",\"nickname\":\"Nick\"}");
                var profile = await Context.Account.GetProfileAsync();
                Assert.That(profile, Is.Not.Null);
                Assert.That(profile!.Nickname, Is.EqualTo("Nick"));
                Assert.That(Context.IsLoggedIn, Is.True);
                Assert.That(Context.UserProfile, Is.SameAs(profile));

                _http.RespondWith(HttpStatusCode.Unauthorized, "{}");
                var unauthorized = await Context.Account.GetProfileAsync();
                Assert.That(unauthorized, Is.Null);
                Assert.That(Context.IsLoggedIn, Is.False);
                Assert.That(Context.UserProfile, Is.Null);

                _http.RespondWith(HttpStatusCode.InternalServerError, "{}");
                var failed = await Context.Account.GetProfileAsync();
                Assert.That(failed, Is.Null);
                Assert.That(_http.Requests.Length, Is.EqualTo(2 + MajEnv.HttpRequestMaxRetry + 1));
            });
        }

        /// <summary>Checks the user score request, its unauthorized result and its retries.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetScoresAsync_HandlesResponses()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.OK, "[{\"hash\":\"h\",\"dxScore\":12,\"chartLevel\":4,\"comboState\":2,\"acc\":{\"dx\":100.5,\"classic\":98.25}}]");
                var scores = await Context.Account.GetScoresAsync();
                Assert.That(scores.Single().Hash, Is.EqualTo("h"));
                Assert.That(scores.Single().DxScore, Is.EqualTo(12u));
                Assert.That(scores.Single().ChartLevel, Is.EqualTo((int)ChartLevel.Master));
                Assert.That(scores.Single().ComboState, Is.EqualTo(MajdataNet.Client.Models.ComboState.FCPlus));
                var local = MaiScore.FromOnlineScore(scores.Single(), "resolved");
                Assert.That(local.Acc.DX, Is.EqualTo(100.5));
                Assert.That(local.Acc.Classic, Is.EqualTo(98.25));
                Assert.That(local.ComboState, Is.EqualTo(ComboState.FCPlus));
                Assert.That(scores.Single().LevelHash, Is.Null, "Released endpoints omit the level identity.");

                var levelHash = new string('a', 64);
                _http.RespondWith(HttpStatusCode.OK, "[{\"hash\":\"h\",\"levelHash\":\"" + levelHash + "\",\"dxScore\":4294967296,\"chartLevel\":4,\"chartInfo\":{\"id\":\"00112233-4444-5555-6666-777788889999\"}}]");
                var currentScore = (await Context.Account.GetScoresAsync()).Single();
                Assert.That(currentScore.LevelHash, Is.EqualTo(levelHash));
                Assert.That(currentScore.ChartInfo!.Id, Is.EqualTo(Guid.Parse("00112233-4444-5555-6666-777788889999")));
                Assert.That(currentScore.DxScore, Is.EqualTo(4294967296L));

                Context.SetUserProfile(new UserProfile { Username = "player" });
                _http.RespondWith(HttpStatusCode.Unauthorized);
                Assert.That(await Context.Account.GetScoresAsync(), Is.Empty);
                Assert.That(Context.UserProfile, Is.Null);

                _http.RespondWith(HttpStatusCode.BadGateway);
                var before = _http.Requests.Length;
                Assert.That(await Context.Account.GetScoresAsync(), Is.Empty);
                Assert.That(_http.Requests.Length - before, Is.EqualTo(MajEnv.HttpRequestMaxRetry + 1));
            });
        }

        /// <summary>Checks that registration is shared by QR refreshes and a missing route is remembered.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator RegisterAsync_TracksSupport()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var info = new MachineInfo { Name = "Cabinet", Description = "Private" };
                _http.Responder = request =>
                {
                    if (request.RequestUri!.AbsolutePath.EndsWith("/register"))
                    {
                        return StubHttpScope.Respond(HttpStatusCode.OK, "{}");
                    }
                    var response = StubHttpScope.Respond(HttpStatusCode.Created, "{\"requestId\":\"request\"}");
                    response.Headers.Location = new Uri("https://portal.invalid/approve");
                    return response;
                };
                var first = await Context.Machine.RequestAuthorizationAsync(info);
                var second = await Context.Machine.RequestAuthorizationAsync(info);
                Assert.That(first!.Value!.RequestId, Is.EqualTo("request"));
                Assert.That(second!.Location, Is.EqualTo(new Uri("https://portal.invalid/approve")));
                Assert.That(Context.Machine.IsRegistered, Is.True);
                Assert.That(_http.Requests, Has.Length.EqualTo(3));
                var request = _http.Requests[0];
                Assert.That(request.Uri.AbsolutePath, Is.EqualTo("/api/machine/register"));
                var body = JObject.Parse(request.Body);
                Assert.That((string?)body["name"], Is.EqualTo("Cabinet"));
                Assert.That((string?)body["description"], Is.EqualTo("Private"));
                Assert.That(_http.Requests[1].Uri.AbsolutePath, Is.EqualTo("/api/machine/auth/request"));
                Assert.That(_http.Requests[2].Uri.AbsolutePath, Is.EqualTo("/api/machine/auth/request"));

                StubHttpScope.ClearOnlineState();
                _http.RespondWith(HttpStatusCode.NotFound);
                Assert.That(await Context.Machine.RequestAuthorizationAsync(info), Is.Null);
                Assert.That(await Context.Machine.RequestAuthorizationAsync(info), Is.Null);
                Assert.That(Context.Machine.IsSupported, Is.False);
                Assert.That(Context.Machine.IsRegistered, Is.False);
                Assert.That(_http.Requests, Has.Length.EqualTo(4));
            });
        }

        /// <summary>Checks that malformed authorizations cannot advance the QR sign-in flow.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Authorization_RequiresLocationAndACompleteGrant()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var info = new MachineInfo();
                _http.RespondWith(HttpStatusCode.ServiceUnavailable);
                Assert.That(await Context.Machine.RequestAuthorizationAsync(info), Is.Null);
                Assert.That(Context.Machine.IsSupported, Is.True);
                _http.Responder = request => request.RequestUri!.AbsolutePath.EndsWith("/register")
                    ? StubHttpScope.Respond(HttpStatusCode.OK, "{}")
                    : StubHttpScope.Respond(HttpStatusCode.Created, "{\"requestId\":\"id\"}");
                var invalid = await Context.Machine.RequestAuthorizationAsync(info);
                Assert.That(invalid!.Error!.Kind, Is.EqualTo(ApiErrorKind.InvalidResponse));
                Assert.That(Context.Machine.IsRegistered, Is.True);
                var api = Context.Client.Machine;
                const string id = "a+b/=&?";
                _http.RespondWith(HttpStatusCode.Accepted);
                Assert.That((await api.CheckAuthorizationAsync(id)).Value!.IsPending, Is.True);
                Assert.That(_http.Requests.Last().Uri.Query, Is.EqualTo("?auth-id=" + Uri.EscapeDataString(id)));
                _http.RespondWith(HttpStatusCode.OK, "{}");
                Assert.That((await api.CheckAuthorizationAsync(id)).IsSuccess, Is.False);
                _http.RespondWith(HttpStatusCode.OK, "{\"token\":\"00112233-4444-5555-6666-777788889999\",\"userInfo\":{\"username\":\"player\"}}");
                var grant = await api.CheckAuthorizationAsync(id);
                Assert.That(grant.Value!.IsPending, Is.False);
                Assert.That(grant.Value.UserInfo!.Username, Is.EqualTo("player"));
                Assert.That((await api.RevokeAuthorizationAsync(id)).IsSuccess, Is.True);
                var revoke = _http.Requests.Last();
                Assert.That(revoke.Uri.AbsolutePath, Is.EqualTo("/api/machine/auth/revoke"));
                Assert.That(revoke.Uri.Query, Is.EqualTo("?auth-id=" + Uri.EscapeDataString(id)));
                Assert.That(revoke.Method, Is.EqualTo(HttpMethod.Post));
            });
        }

        /// <summary>Checks that the heartbeat only revalidates confirmed registrations.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CheckRegistrationAsync_FollowsStatus()
        {
            return UniTask.ToCoroutine(async () =>
            {
                await Context.Machine.RevalidateAsync(default);
                Assert.That(_http.Requests, Is.Empty);
                Context.Machine.IsRegistered = true;
                _http.RespondWith(HttpStatusCode.OK, "{}");
                await Context.Machine.RevalidateAsync(default);
                Assert.That(Context.Machine.IsRegistered, Is.True);
                _http.RespondWith(HttpStatusCode.Forbidden);
                await Context.Machine.RevalidateAsync(default);
                Assert.That(Context.Machine.IsRegistered, Is.False);
                Assert.That(_http.Requests[0].Uri.AbsolutePath, Is.EqualTo("/api/machine/info"));
            });
        }

        /// <summary>Checks that cancellations propagate separately from transport and timeout failures.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Requests_ReportTransportFailures()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.Responder = _ => throw new HttpRequestException("offline");
                var api = Context.Client.Machine;
                var post = await api.RevokeAuthorizationAsync("id");
                Assert.That(post.Error!.Kind, Is.EqualTo(ApiErrorKind.Transport));
                _http.Responder = _ => throw new System.Threading.Tasks.TaskCanceledException("timeout");
                var timeout = await api.RevokeAuthorizationAsync("id");
                Assert.That(timeout.Error!.Kind, Is.EqualTo(ApiErrorKind.Timeout));
                var token = new CancellationToken(true);
                var canceled = 0;
                foreach (var request in new Func<Task>[]
                {
                    () => api.CheckAuthorizationAsync("id", token),
                    () => api.RevokeAuthorizationAsync("id", token),
                    () => Context.Machine.RequestAuthorizationAsync(new MachineInfo(), token)
                })
                {
                    try
                    {
                        await request();
                    }
                    catch (OperationCanceledException)
                    {
                        canceled++;
                    }
                }
                Assert.That(canceled, Is.EqualTo(3));
                Assert.That(_http.Requests, Has.Length.EqualTo(2));
            });
        }

        /// <summary>Checks that logging out resets every known endpoint.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LogoutAllAsync_ResetsEndpoints()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.OK, "{\"username\":\"player\",\"nickname\":\"Player\"}");
                await Context.Account.LoginAsync("user", "pass");
                Context.SetAuthentication(NetAuthMethodOption.Plain, "temporary", "temporary-password");
                var previous = Context;
                Assert.That(previous.UserProfile!.Username, Is.EqualTo("player"));
                Context.Machine.IsRegistered = true;
                _http.RespondWith(HttpStatusCode.ServiceUnavailable);

                await MajEnv.Online.LogoutAllAsync();

                Assert.That(Context.IsLoggedIn, Is.False);
                Assert.That(previous.UserProfile, Is.Null);
                Assert.That(Context.UserProfile, Is.Null);
                Assert.That(Context.AuthMethod, Is.EqualTo(NetAuthMethodOption.None));
                Assert.That(Context.Machine.IsRegistered, Is.True);
                Assert.That(Context.AuthUsername, Is.EqualTo("user"));
                Assert.That(Context.AuthPassword, Is.EqualTo("pass"));
                Assert.That(_http.Requests.Last().Uri.AbsolutePath, Is.EqualTo("/api/account/logout"));
            });
        }

        /// <summary>Checks that the heartbeat revalidates registration and login.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator HeartbeatAsync_RevalidatesState()
        {
            return UniTask.ToCoroutine(async () =>
            {
                Context.Machine.IsRegistered = true;
                Context.SetUserProfile(new UserProfile { Username = "player" });
                _http.Responder = request => request.RequestUri!.AbsolutePath.EndsWith("profile")
                    ? StubHttpScope.Respond(HttpStatusCode.Unauthorized, "{}")
                    : StubHttpScope.Respond(HttpStatusCode.NotFound, "{}");

                await MajEnv.Online.HeartbeatAsync();

                Assert.That(Context.Machine.IsRegistered, Is.False);
                Assert.That(MajEnv.Online.IsLoggedIn(_endpoint), Is.False);
                Assert.That(Context.IsLoggedIn, Is.False);
            });
        }

        /// <summary>Checks the chart list request, its invalid responses and its retries.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetListAsync_HandlesResponses()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.OK, "[{\"id\":\"00000000-0000-0000-0000-000000000001\",\"title\":\"A\",\"hash\":\"h\"}]");
                var list = await Context.Catalog.GetListAsync();
                Assert.That(list!.Single().Title, Is.EqualTo("A"));

                _http.RespondWith(HttpStatusCode.NotFound);
                var before = _http.Requests.Length;
                Assert.That(await Context.Catalog.GetListAsync(), Is.Null);
                Assert.That(_http.Requests.Length - before, Is.EqualTo(1));

                _http.RespondWith(HttpStatusCode.OK, "{ broken");
                before = _http.Requests.Length;
                Assert.That(await Context.Catalog.GetListAsync(), Is.Null);
                Assert.That(_http.Requests.Length - before, Is.EqualTo(MajEnv.HttpRequestMaxRetry));
            });
        }

        /// <summary>
        /// Checks that chart info is posted in batches of chart identities without blank ones, and that the files of every
        /// batch are parsed in request order.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetInfosAsync_PostsBatchesAndParsesFiles()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.Responder = request =>
                {
                    var ids = JArray.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                    var infos = new JArray(ids.Select(id => new JObject
                    {
                        ["metadata"] = new JObject { ["id"] = id, ["hash"] = "h" },
                        ["levelHashes"] = JArray.FromObject(new string?[] { null, new string('b', 64), null, null, null, null, null }),
                        ["resources"] = new JObject
                        {
                            ["maidata"] = new JObject
                            {
                                ["url"] = $"https://cdn.invalid/MaiCharts/{id}/maidata.txt",
                                ["md5"] = "0123456789abcdef0123456789abcdef",
                                ["sha256"] = new string('a', 64),
                                ["length"] = 3
                            },
                            ["track"] = null,
                            ["video"] = null,
                            ["coverArt"] = null,
                            ["thumbnail"] = null
                        }
                    }));
                    return StubHttpScope.Respond(HttpStatusCode.OK, infos.ToString());
                };
                var ids = Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()).ToArray();

                var infos = await Context.Catalog.GetInfosAsync(ids.Append(ids[0]).ToArray());

                Assert.That(_http.Requests.Length, Is.EqualTo(2));
                Assert.That(_http.Requests.All(request => request.Method == HttpMethod.Post), Is.True);
                Assert.That(_http.Requests.All(request => request.Uri.AbsoluteUri == "https://api.invalid/api/maichart/info"), Is.True);
                // The batches are posted concurrently, so the requests are recorded in no particular order.
                var batches = _http.Requests.Select(request => JArray.Parse(request.Body)).OrderByDescending(batch => batch.Count).ToArray();
                Assert.That(batches[0].Count, Is.EqualTo(500));
                Assert.That(batches[1].Single().ToString(), Is.EqualTo(ids[500].ToString()));
                Assert.That(infos!.Select(info => info.Metadata!.Id), Is.EqualTo(ids));
                var resources = infos![7].Resources!;
                Assert.That(resources.Maidata!.Url, Is.EqualTo(new Uri($"https://cdn.invalid/MaiCharts/{ids[7]}/maidata.txt")));
                Assert.That(resources.Maidata.Md5, Is.EqualTo("0123456789abcdef0123456789abcdef"));
                Assert.That(resources.Maidata.Sha256, Is.EqualTo(new string('a', 64)));
                Assert.That(resources.Maidata.Length, Is.EqualTo(3));
                Assert.That(resources.Track, Is.Null);
                Assert.That(infos[7].LevelHashes, Is.EqualTo(new string?[] { null, new string('b', 64), null, null, null, null, null }));
            });
        }

        /// <summary>Checks single-chart metadata and level identities, including responses from older endpoints.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetInfoAsync_ReadsLevelHashesAndAcceptsLegacyInfo()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var levelHash = new string('c', 64);
                var chartId = Guid.NewGuid();
                _http.RespondWith(HttpStatusCode.OK, "{\"metadata\":{\"id\":\"" + chartId + "\"},\"resources\":{},\"levelHashes\":[null,\"" + levelHash + "\",null,null,null,null,null]}");
                var info = (await Context.Client.Charts.GetInfoAsync(chartId)).Value;
                Assert.That(info!.LevelHashes[1], Is.EqualTo(levelHash));
                Assert.That(info.LevelHashes[0], Is.Null);
                Assert.That(_http.Requests.Single().Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{chartId}/info"));

                _http.RespondWith(HttpStatusCode.OK, "{\"metadata\":{\"id\":\"" + chartId + "\"},\"resources\":{}}");
                Assert.That((await Context.Client.Charts.GetInfoAsync(chartId)).Value!.LevelHashes, Is.Empty);
                _http.RespondWith(HttpStatusCode.NotFound);
                Assert.That((await Context.Client.Charts.GetInfoAsync(Guid.NewGuid())).Value, Is.Null);
            });
        }

        /// <summary>Checks that the server identity is read from <c>GET info</c>, and that a server without the API yields null.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetServerInfoAsync_ReadsIdentity()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.OK, "{\"id\":\"majnet\",\"name\":\"MajdataNET\"}");
                var serverInfo = await Context.Catalog.GetServerInfoAsync();
                Assert.That(serverInfo!.Id, Is.EqualTo("majnet"));
                Assert.That(serverInfo.Name, Is.EqualTo("MajdataNET"));
                Assert.That(_http.Requests.Single().Uri.AbsoluteUri, Is.EqualTo("https://api.invalid/api/info"));

                _http.RespondWith(HttpStatusCode.NotFound);
                var before = _http.Requests.Length;
                Assert.That(await Context.Catalog.GetServerInfoAsync(), Is.Null);
                Assert.That(_http.Requests.Length - before, Is.EqualTo(1));
            });
        }

        /// <summary>Checks that an endpoint without the info API, or a failed batch, yields null.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetInfosAsync_ReturnsNullWhenBatchFails()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.NotFound);
                Assert.That(await Context.Catalog.GetInfosAsync(new[] { Guid.NewGuid() }), Is.Null);
                Assert.That(_http.Requests.Length, Is.EqualTo(1));

                _http.RespondWith(HttpStatusCode.OK, "{ broken");
                Assert.That(await Context.Catalog.GetInfosAsync(new[] { Guid.NewGuid() }), Is.Null);

                var before = _http.Requests.Length;
                Assert.That(await Context.Catalog.GetInfosAsync(Array.Empty<Guid>()), Is.Empty);
                Assert.That(_http.Requests.Length, Is.EqualTo(before));
            });
        }

        /// <summary>
        /// Checks that the chart changes query sends the range in UTC with milliseconds, and that every kind of change,
        /// its changed files and its changed metadata are parsed.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetChangesAsync_SendsRangeAndParsesChanges()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var sha256 = new string('a', 64);
                var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
                _http.RespondWith(HttpStatusCode.OK, new JObject
                {
                    ["to"] = "2026-11-02T08:00:00.123Z",
                    ["isComplete"] = true,
                    ["changes"] = new JArray
                    {
                        new JObject { ["chartId"] = ids[0], ["kind"] = 0, ["changedAt"] = "2026-11-02T07:00:00Z", ["resources"] = null, ["metadata"] = null },
                        new JObject
                        {
                            ["chartId"] = ids[1],
                            ["kind"] = 1,
                            ["changedAt"] = "2026-11-02T07:30:00Z",
                            ["resources"] = new JObject
                            {
                                ["track"] = new JObject { ["url"] = "https://cdn.invalid/track.mp3", ["md5"] = "0123456789abcdef0123456789abcdef", ["sha256"] = sha256, ["length"] = 4 },
                                ["video"] = null
                            },
                            ["metadata"] = new JObject { ["publicTags"] = new JArray("爆发") }
                        },
                        new JObject { ["chartId"] = ids[2], ["kind"] = 2, ["changedAt"] = "2026-11-02T07:45:00Z", ["resources"] = null, ["metadata"] = null }
                    }
                }.ToString());
                var from = new DateTime(2026, 11, 1, 0, 0, 0, 5, DateTimeKind.Utc);

                var response = await Context.Catalog.GetChangesAsync(from.ToLocalTime(), new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Unspecified));

                Assert.That(response.TryGetValue(out var changes), Is.True);
                var request = _http.Requests.Single();
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
                Assert.That(request.Uri.GetLeftPart(UriPartial.Path), Is.EqualTo("https://api.invalid/api/maichart/changes"));
                Assert.That(Uri.UnescapeDataString(request.Uri.Query), Is.EqualTo("?from=2026-11-01T00:00:00.005Z&to=2026-11-02T00:00:00.000Z"));
                Assert.That(changes!.To.UtcDateTime, Is.EqualTo(new DateTime(2026, 11, 2, 8, 0, 0, 123, DateTimeKind.Utc)));
                Assert.That(changes.To.UtcDateTime.Kind, Is.EqualTo(DateTimeKind.Utc));
                Assert.That(changes.IsComplete, Is.True);
                Assert.That(changes.Changes.Select(change => change.ChartId), Is.EqualTo(ids));
                Assert.That(changes.Changes.Select(change => change.Kind), Is.EqualTo(new[] { ChartChangeKind.Added, ChartChangeKind.Modified, ChartChangeKind.Deleted }));
                Assert.That(changes.Changes[0].Resources, Is.Null);
                Assert.That(changes.Changes[0].Metadata, Is.Null);

                var modified = changes.Changes[1];
                Assert.That(modified.ChangedAt.UtcDateTime, Is.EqualTo(new DateTime(2026, 11, 2, 7, 30, 0, DateTimeKind.Utc)));
                Assert.That(modified.Resources!.TryGetValue("track", out var track), Is.True);
                Assert.That(track!.Url, Is.EqualTo(new Uri("https://cdn.invalid/track.mp3")));
                Assert.That(track.Sha256, Is.EqualTo(sha256));
                Assert.That(track.Length, Is.EqualTo(4));
                Assert.That(modified.Resources!.TryGetValue("video", out var video), Is.True);
                Assert.That(video, Is.Null);
                Assert.That(modified.Resources!.TryGetValue("coverArt", out _), Is.False);
                Assert.That(modified.Metadata!.PublicTags, Is.EqualTo(new[] { "爆发" }));
                Assert.That(modified.Metadata.Tags, Is.Null);
            });
        }

        /// <summary>
        /// Checks that an incomplete range is returned without changes, that the end of the range is left to the server
        /// when omitted, and that a refused, unreadable or unreachable response is returned after the expected attempts.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetChangesAsync_HandlesIncompleteAndFailedResponses()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var from = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
                _http.RespondWith(HttpStatusCode.OK, "{\"to\":\"2026-11-02T08:00:00Z\",\"isComplete\":false,\"changes\":[]}");
                var incomplete = await Context.Catalog.GetChangesAsync(from);
                Assert.That(incomplete.TryGetValue(out var changes), Is.True);
                Assert.That(changes!.IsComplete, Is.False);
                Assert.That(changes.Changes, Is.Empty);
                Assert.That(Uri.UnescapeDataString(_http.Requests.Single().Uri.Query), Is.EqualTo("?from=2026-11-01T00:00:00.000Z"));

                _http.RespondWith(HttpStatusCode.BadRequest, "{\"code\":6}");
                var before = _http.Requests.Length;
                var refused = await Context.Catalog.GetChangesAsync(from);
                Assert.That(refused.IsSuccess, Is.False);
                Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(_http.Requests.Length - before, Is.EqualTo(1));

                _http.RespondWith(HttpStatusCode.OK, "{ broken");
                before = _http.Requests.Length;
                var broken = await Context.Catalog.GetChangesAsync(from);
                Assert.That(broken.TryGetValue(out _), Is.False);
                Assert.That(_http.Requests.Length - before, Is.EqualTo(MajEnv.HttpRequestMaxRetry));

                _http.Responder = _ => throw new HttpRequestException("offline");
                before = _http.Requests.Length;
                var offline = await Context.Catalog.GetChangesAsync(from);
                Assert.That(offline.Error!.Kind, Is.EqualTo(ApiErrorKind.Transport));
                Assert.That(offline.StatusCode, Is.Null);
                Assert.That(_http.Requests.Length - before, Is.EqualTo(MajEnv.HttpRequestMaxRetry));
            });
        }

        /// <summary>Checks the favorite collection request, which requires a logged-in user.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetFavoriteCollectionsAsync_RequiresLogin()
        {
            return UniTask.ToCoroutine(async () =>
            {
                Assert.That(await Context.Account.GetFavoriteCollectionsAsync(), Is.Null);
                Assert.That(_http.Requests, Is.Empty);

                Context.SetUserProfile(new UserProfile { Username = "player" });
                _http.RespondWith(HttpStatusCode.OK, "[{\"id\":\"1\",\"name\":\"Fav\",\"createdBy\":\"u\",\"description\":\"d\",\"songHashs\":[\"a\"],\"isPlayList\":true}]");
                var collections = await Context.Account.GetFavoriteCollectionsAsync();
                Assert.That(collections!.Single().Name, Is.EqualTo("Fav"));
                var favorite = collections!.Single();
                Assert.That(favorite.IsPlayList, Is.True);
                Assert.That(favorite.SongHashes, Is.EqualTo(new[] { "a" }));
                Assert.That(favorite.CreatedBy, Is.EqualTo("u"));
                Assert.That(favorite.IsForceGameover, Is.False);

                _http.RespondWith(HttpStatusCode.InternalServerError);
                Assert.That(await Context.Account.GetFavoriteCollectionsAsync(), Is.Null);

                _http.RespondWith(HttpStatusCode.Unauthorized);
                Assert.That(await Context.Account.GetFavoriteCollectionsAsync(), Is.Null);
                Assert.That(Context.IsLoggedIn, Is.False);
            });
        }

        /// <summary>Checks the recommendation feed request.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetFeedAsync_HandlesResponses()
        {
            return UniTask.ToCoroutine(async () =>
            {
                Assert.That(await Context.Catalog.GetFeedAsync(0, 10), Is.Null);

                Context.SetUserProfile(new UserProfile { Username = "player" });
                _http.RespondWith(HttpStatusCode.OK, "[{\"id\":\"00000000-0000-0000-0000-000000000001\",\"title\":\"R\",\"hash\":\"h\"}]");
                var feed = await Context.Catalog.GetFeedAsync(1, 50);
                Assert.That(feed!.Single().Title, Is.EqualTo("R"));
                Assert.That(_http.Requests.Single().Uri.Query, Is.EqualTo("?source=play-feed&page=1&pageSize=50"));

                _http.RespondWith(HttpStatusCode.InternalServerError);
                Assert.That(await Context.Catalog.GetFeedAsync(0, 10), Is.Null);

                _http.RespondWith(HttpStatusCode.Unauthorized);
                Assert.That(await Context.Catalog.GetFeedAsync(0, 10), Is.Null);
                Assert.That(Context.IsLoggedIn, Is.False);
            });
        }

        /// <summary>Checks that impressions are posted with the play feed source and the chart hashes.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostImpressionsAsync_PostsHashes()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.NoContent);

                var response = await Context.Client.Recommendations.ReportImpressionsAsync(new[] { "a", "b" });

                Assert.That(response.IsSuccess, Is.True);
                var request = _http.Requests.Single();
                Assert.That(request.Uri.AbsolutePath, Is.EqualTo("/api/recommend/impressions"));
                Assert.That(request.Body, Does.Contain("play-feed"));
                Assert.That(request.Body, Does.Contain("\"a\"").And.Contain("\"b\""));
            });
        }

        /// <summary>Checks that the chart counts are cached until a vote invalidates them, and that the vote is sent as JSON.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator InteractSummary_IsCachedUntilVoted()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.Responder = request => request.Method == HttpMethod.Put
                    ? StubHttpScope.Respond(HttpStatusCode.OK, "{\"score\":4,\"upvotes\":5,\"downvotes\":1,\"myVote\":1}")
                    : StubHttpScope.Respond(HttpStatusCode.OK, "{\"chartId\":\"" + song.Id + "\",\"plays\":3,\"score\":3,\"upvotes\":4,\"downvotes\":1,\"comments\":2,\"myVote\":0}");

                var first = await song.Activity.GetSummaryAsync();
                var cached = await song.Activity.GetSummaryAsync();
                Assert.That(first!.ChartId, Is.EqualTo(Guid.Parse(song.Id)));
                Assert.That(first.Plays, Is.EqualTo(3));
                Assert.That(first.Comments, Is.EqualTo(2));
                Assert.That(cached!.Score, Is.EqualTo(3));
                Assert.That(_http.Requests.Length, Is.EqualTo(1));
                Assert.That(_http.Requests[0].Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{song.Id}/interactsum"));

                var vote = await song.Activity.VoteAsync(1);
                Assert.That(vote.IsSuccess, Is.True);
                Assert.That(vote.Value!.MyVote, Is.EqualTo(1));
                Assert.That(vote.Value!.Upvotes, Is.EqualTo(5));
                var request = _http.Requests[1];
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Put));
                Assert.That(request.Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{song.Id}/vote"));
                Assert.That(JObject.Parse(request.Body)["value"]!.Value<int>(), Is.EqualTo(1));
                await song.Activity.GetSummaryAsync();
                Assert.That(_http.Requests.Length, Is.EqualTo(3), "A stored vote refreshes the counts.");

                MajEnv.Online.ClearResponseCache();
                await song.Activity.GetSummaryAsync();
                Assert.That(_http.Requests.Length, Is.EqualTo(4));
            });
        }

        /// <summary>
        /// Checks that a withdrawn vote is sent as 0 in a JSON body, that an invalid vote is rejected without a request, and
        /// that a refused vote keeps the cached counts.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator VoteAsync_SendsWantedVote()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                var mediaType = string.Empty;
                _http.Responder = request =>
                {
                    if (request.Method == HttpMethod.Get)
                    {
                        return StubHttpScope.Respond(HttpStatusCode.OK, "{\"plays\":1}");
                    }
                    mediaType = request.Content?.Headers.ContentType?.MediaType ?? string.Empty;
                    return StubHttpScope.Respond(HttpStatusCode.OK, "{\"score\":0,\"upvotes\":0,\"downvotes\":0,\"myVote\":0}");
                };

                var withdrawn = await song.Activity.VoteAsync(0);
                Assert.That(withdrawn.IsSuccess, Is.True);
                Assert.That(JObject.Parse(_http.Requests[0].Body)["value"]!.Value<int>(), Is.EqualTo(0));
                Assert.That(mediaType, Is.EqualTo("application/json"));

                var failure = default(Exception);
                try
                {
                    await song.Activity.VoteAsync(2);
                }
                catch (ArgumentOutOfRangeException exception)
                {
                    failure = exception;
                }
                Assert.That(failure, Is.Not.Null);
                Assert.That(_http.Requests.Length, Is.EqualTo(1));

                await song.Activity.GetSummaryAsync();
                _http.RespondWith(HttpStatusCode.Forbidden, "{\"code\":-127,\"message\":\"The uploader disabled interactions on their charts\"}");
                var refused = await song.Activity.VoteAsync(1);
                Assert.That(refused.IsSuccess, Is.False);
                Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That((await song.Activity.GetSummaryAsync())!.Plays, Is.EqualTo(1));
                Assert.That(_http.Requests.Length, Is.EqualTo(3), "A refused vote keeps the cached counts.");
            });
        }

        /// <summary>
        /// Checks that comment pages are read per order and page, keep placeholders and replies, and are cached until a
        /// comment is posted as JSON.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Comments_AreCachedPerPageUntilCommentPosted()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                const string page = "{\"items\":[{\"id\":\"65f0c0ffee0000000000000a\",\"chartId\":null,\"chartHash\":\"h\",\"parentId\":null,"
                    + "\"depth\":0,\"authorId\":null,\"author\":\"\",\"body\":\"\",\"createdAt\":\"2026-01-02T03:04:05Z\",\"editedAt\":null,"
                    + "\"deleted\":true,\"removed\":false,\"score\":0,\"myVote\":0,\"replyCount\":1,\"replies\":["
                    + "{\"id\":\"65f0c0ffee0000000000000b\",\"parentId\":\"65f0c0ffee0000000000000a\",\"depth\":1,\"author\":\"bob\","
                    + "\"body\":\"reply\",\"deleted\":false,\"removed\":false,\"score\":2,\"myVote\":1,\"replyCount\":0,\"replies\":[]}]}],"
                    + "\"total\":1,\"commentCount\":1,\"page\":1,\"pageSize\":20,\"sort\":\"best\"}";
                const string created = "{\"id\":\"65f0c0ffee0000000000000c\",\"author\":\"me\",\"body\":\"Nice chart\",\"score\":1,\"myVote\":1,\"replies\":[]}";
                _http.Responder = request =>
                {
                    if (request.Method == HttpMethod.Post)
                    {
                        return StubHttpScope.Respond(HttpStatusCode.Created, created);
                    }
                    return request.RequestUri!.AbsolutePath.EndsWith("interactsum")
                        ? StubHttpScope.Respond(HttpStatusCode.OK, "{\"comments\":1}")
                        : StubHttpScope.Respond(HttpStatusCode.OK, page);
                };

                var first = await song.Activity.GetCommentsAsync();
                await song.Activity.GetCommentsAsync();
                Assert.That(_http.Requests.Length, Is.EqualTo(1));
                Assert.That(_http.Requests[0].Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{song.Id}/comments"));
                Assert.That(_http.Requests[0].Uri.Query, Is.EqualTo("?sort=best&page=1"));
                var placeholder = first!.Items.Single();
                Assert.That(placeholder.Deleted, Is.True);
                Assert.That(placeholder.Replies.Single().Author, Is.EqualTo("bob"));
                Assert.That(placeholder.Replies.Single().ParentId, Is.EqualTo(placeholder.Id));
                Assert.That(first.Sort, Is.EqualTo(CommentSort.Best));

                await song.Activity.GetCommentsAsync(CommentSort.Controversial, 2);
                Assert.That(_http.Requests[1].Uri.Query, Is.EqualTo("?sort=controversial&page=2"));
                var failure = default(Exception);
                try
                {
                    await song.Activity.GetCommentsAsync(CommentSort.Best, 0);
                }
                catch (ArgumentOutOfRangeException exception)
                {
                    failure = exception;
                }
                Assert.That(failure, Is.Not.Null);

                await song.Activity.GetSummaryAsync();
                var posted = await song.Activity.PostCommentAsync("Nice chart");
                Assert.That(posted.StatusCode, Is.EqualTo(HttpStatusCode.Created));
                Assert.That(posted.Value!.Body, Is.EqualTo("Nice chart"));
                var post = _http.Requests[3];
                Assert.That(post.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(post.Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{song.Id}/comments"));
                Assert.That(JObject.Parse(post.Body)["body"]!.Value<string>(), Is.EqualTo("Nice chart"));

                await song.Activity.GetCommentsAsync();
                await song.Activity.GetSummaryAsync();
                Assert.That(_http.Requests.Length, Is.EqualTo(6), "A posted comment refreshes the comments and the counts.");
            });
        }

        /// <summary>
        /// Checks that responses are shared by chart within a session and that a change
        /// of the login drops them, since they carry the votes of the user who read them.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ResponseCache_IsSharedPerChartAndDroppedOnLoginChange()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                using var sameChart = CreateSong(song.Id);
                _http.RespondWith(HttpStatusCode.OK, "{\"plays\":1,\"myVote\":0}");

                await song.Activity.GetSummaryAsync();
                Assert.That((await sameChart.Activity.GetSummaryAsync())!.Plays, Is.EqualTo(1));
                Assert.That(_http.Requests.Length, Is.EqualTo(1));

                Context.SetUserProfile(new UserProfile { Username = "player" });
                await song.Activity.GetSummaryAsync();
                Assert.That(_http.Requests.Length, Is.EqualTo(2), "A login drops the cached responses.");

                Context.SetUserProfile(new UserProfile { Username = "player", Nickname = "changed" });
                await song.Activity.GetSummaryAsync();
                Assert.That(_http.Requests.Length, Is.EqualTo(2), "A nickname change keeps the current account.");

                Context.SetUserProfile(new UserProfile { Username = "other", Nickname = "changed" });
                await song.Activity.GetSummaryAsync();
                Assert.That(_http.Requests.Length, Is.EqualTo(3), "An account change drops the previous votes.");

                Context.SetUserProfile(null);
                await song.Activity.GetSummaryAsync();
                Assert.That(_http.Requests.Length, Is.EqualTo(4), "A logout drops them.");
            });
        }

        /// <summary>Checks that the same chart at the same address does not share two players' responses.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ResponseCache_IsolatedAcrossEndpointInstances()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                var owner = Context;
                _http.RespondWith(HttpStatusCode.OK, "{\"myVote\":1}");
                await song.Activity.GetSummaryAsync();
                _endpoint = new ApiEndpoint { Url = _endpoint.Url };
                using var other = CreateSong(song.Id);
                _http.RespondWith(HttpStatusCode.OK, "{\"myVote\":-1}");
                Assert.That((await other.Activity.GetSummaryAsync())!.MyVote, Is.EqualTo(-1));
                Assert.That((await song.Activity.GetSummaryAsync())!.MyVote, Is.EqualTo(1));
                owner.SetUserProfile(new UserProfile { Username = "player" });
                Assert.That((await other.Activity.GetSummaryAsync())!.MyVote, Is.EqualTo(-1));
                Assert.That(_http.Requests, Has.Length.EqualTo(2));
            });
        }

        /// <summary>Checks that an explicit refresh bypasses live cached counts and replaces them.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator InteractSummary_ForceRefreshReplacesCachedResponse()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.RespondWith(HttpStatusCode.OK, "{\"plays\":1}");
                await song.Activity.GetSummaryAsync();
                _http.RespondWith(HttpStatusCode.OK, "{\"plays\":2}");

                var cached = await song.Activity.GetSummaryAsync();
                Assert.That(cached!.Plays, Is.EqualTo(1));
                Assert.That(_http.Requests.Length, Is.EqualTo(1));

                var refreshed = await song.Activity.GetSummaryAsync(forceRefresh: true);
                Assert.That(refreshed!.Plays, Is.EqualTo(2));
                var next = await song.Activity.GetSummaryAsync();
                Assert.That(next!.Plays, Is.EqualTo(2));
                Assert.That(_http.Requests.Length, Is.EqualTo(2));
            });
        }

        /// <summary>Checks that a failed comment is sent only once, even when its response is lost or the server fails.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostCommentAsync_DoesNotRetryFailures()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.Responder = _ => throw new HttpRequestException("lost comment response");

                var lost = await song.Activity.PostCommentAsync("First comment");

                Assert.That(lost.Error!.Kind, Is.EqualTo(ApiErrorKind.Transport));
                Assert.That(_http.Requests.Length, Is.EqualTo(1));
                _http.RespondWith(HttpStatusCode.TooManyRequests, "{}");

                var failed = await song.Activity.PostCommentAsync("Second comment");

                Assert.That(failed.IsSuccess, Is.False);
                Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
                Assert.That(_http.Requests.Length, Is.EqualTo(2));
            });
        }

        /// <summary>Checks the failures of chart interaction requests.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ChartInteract_Failures()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.RespondWith(HttpStatusCode.NotFound);
                Assert.That(await song.Activity.GetSummaryAsync(), Is.Null);
                Assert.That(await song.Activity.GetCommentsAsync(), Is.Null);
                Assert.That((await song.Activity.VoteAsync(1)).IsSuccess, Is.False);

                _http.RespondWith(HttpStatusCode.InternalServerError);
                Assert.That(await song.Activity.GetSummaryAsync(), Is.Null);
                Assert.That((await song.Activity.VoteAsync(1)).IsSuccess, Is.False);

                using var canceled = new CancellationTokenSource();
                canceled.Cancel();
                _http.RespondWith(HttpStatusCode.OK, "{}");
                await AssertCanceledAsync(song.Activity.VoteAsync(1, canceled.Token).AsTask());
            });
        }

        /// <summary>Asserts that caller cancellation is preserved across the SDK boundary.</summary>
        /// <param name="request">The operation started with a canceled token.</param>
        /// <returns>A task completing after cancellation is observed.</returns>
        private static async Task AssertCanceledAsync(Task request)
        {
            try
            {
                await request;
                Assert.Fail("The request should have been canceled.");
            }
            catch (OperationCanceledException)
            {
                Assert.That(request.IsCanceled, Is.True);
            }
        }

        /// <summary>
        /// Checks that chart requests retry an unreadable successful response and an unreachable server, but stop at the
        /// first status code that refuses them.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ChartInteract_RetriesOnlyUnreadableOrUnansweredResponses()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.RespondWith(HttpStatusCode.OK, "{ broken");
                Assert.That(await song.Activity.GetSummaryAsync(), Is.Null);
                Assert.That(_http.Requests.Length, Is.EqualTo(MajEnv.HttpRequestMaxRetry + 1));

                _http.Responder = _ => throw new HttpRequestException("offline");
                var before = _http.Requests.Length;
                Assert.That(await song.Activity.GetLeaderboardAsync(), Is.Null);
                Assert.That(_http.Requests.Length - before, Is.EqualTo(MajEnv.HttpRequestMaxRetry + 1));

                _http.RespondWith(HttpStatusCode.ServiceUnavailable, "{}");
                before = _http.Requests.Length;
                Assert.That(await song.Activity.GetCommentsAsync(), Is.Null);
                Assert.That(_http.Requests.Length - before, Is.EqualTo(1));
            });
        }

        /// <summary>Checks that chart score information is cached until a score is posted.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ChartScores_AreCachedUntilScorePosted()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.RespondWith(HttpStatusCode.OK, "{\"hash\":\"h\",\"scores\":[[{\"player\":{\"username\":\"p\"},\"acc\":100.5}]]}");

                var first = await song.Activity.GetLeaderboardAsync();
                await song.Activity.GetLeaderboardAsync();
                Assert.That(first!.Scores[0][0].Player.Username, Is.EqualTo("p"));
                Assert.That(_http.Requests.Length, Is.EqualTo(1));
                Assert.That(_http.Requests[0].Method, Is.EqualTo(HttpMethod.Get));
                Assert.That(_http.Requests[0].Uri.AbsolutePath, Is.EqualTo($"/api/maiscore/leaderboard/chart/by-id/{song.Id}"));

                var levelHash = new string('a', 64);
                var score = new MaiScore
                {
                    LevelHash = levelHash,
                    Acc = new Accurate { DX = 100.75, Classic = 99.5 },
                    DXScore = 10,
                    ComboState = ComboState.APPlus
                };
                var posted = await song.Activity.SubmitScoreAsync(score, ChartLevel.Master);
                Assert.That(posted.IsSuccess, Is.True);
                Assert.That(_http.Requests[1].Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(_http.Requests[1].Uri.AbsolutePath, Is.EqualTo($"/api/maiscore/level/{levelHash}"));
                var body = JObject.Parse(_http.Requests[1].Body);
                Assert.That(body.Properties().Select(property => property.Name), Is.EquivalentTo(new[] { "chartId", "acc", "dxScore", "comboState" }));
                Assert.That((string?)body["chartId"], Is.EqualTo(song.Id));
                Assert.That((double?)body["acc"]?["dx"], Is.EqualTo(100.75));
                Assert.That((double?)body["acc"]?["classic"], Is.EqualTo(99.5));
                Assert.That((int?)body["comboState"], Is.EqualTo(4));
                await song.Activity.GetLeaderboardAsync();
                Assert.That(_http.Requests.Length, Is.EqualTo(3));
                Assert.That(_http.Requests[2].Uri.AbsolutePath, Is.EqualTo($"/api/maiscore/leaderboard/chart/by-id/{song.Id}"));

                MajEnv.Online.ClearResponseCache();
                _http.RespondWith(HttpStatusCode.Unauthorized);
                Assert.That(await song.Activity.GetLeaderboardAsync(), Is.Null);
                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master)).IsSuccess, Is.False);
                _http.RespondWith(HttpStatusCode.ServiceUnavailable);
                Assert.That(await song.Activity.GetLeaderboardAsync(), Is.Null);
                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master)).StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            });
        }

        /// <summary>Checks the legacy request body and warning when an endpoint lacks the level score route.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_UnsupportedRouteUsesLegacyBodyAndWarns()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                var score = new MaiScore
                {
                    LevelHash = new string('a', 64),
                    Acc = new Accurate { DX = 98.25, Classic = 97.5 },
                    DXScore = 42,
                    ComboState = ComboState.FC
                };
                var warningsBefore = CountQueuedLegacyScoreWarnings();
                var cases = new (HttpStatusCode Status, string Body)[]
                {
                    (HttpStatusCode.NotFound, string.Empty),
                    (HttpStatusCode.MethodNotAllowed, string.Empty),
                    (HttpStatusCode.NotImplemented, string.Empty),
                    (HttpStatusCode.NotFound, "{\"code\":40499}"),
                    (HttpStatusCode.NotFound, "{\"code\":\"40499\"}"),
                };
                foreach (var (status, responseBody) in cases)
                {
                    _http.Responder = request => request.RequestUri!.AbsolutePath.Contains("maiscore/level/")
                        ? StubHttpScope.Respond(status, responseBody)
                        : StubHttpScope.Respond(HttpStatusCode.OK, string.Empty);
                    var before = _http.Requests.Length;
                    Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master)).IsSuccess, Is.True);
                    Assert.That(_http.Requests.Length - before, Is.EqualTo(2));
                    var legacy = _http.Requests.Last();
                    Assert.That(legacy.Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{song.Id}/score"));
                    var body = JObject.Parse(legacy.Body);
                    Assert.That(body.Properties().Select(property => property.Name), Is.EquivalentTo(new[] { "hash", "chartLevel", "acc", "dxScore", "comboState" }));
                    Assert.That((string?)body["hash"], Is.EqualTo(song.Hash));
                    Assert.That((int?)body["chartLevel"], Is.EqualTo((int)ChartLevel.Master));
                    Assert.That((long?)body["dxScore"], Is.EqualTo(42));
                    Assert.That((double?)body["acc"]?["dx"], Is.EqualTo(98.25));
                    Assert.That((double?)body["acc"]?["classic"], Is.EqualTo(97.5));
                    Assert.That((int?)body["comboState"], Is.EqualTo(1));
                }
                Assert.That(CountQueuedLegacyScoreWarnings() - warningsBefore, Is.EqualTo(cases.Length));
            });
        }

        /// <summary>Checks that a score rejection and transport failures do not cause a second legacy submission.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_RejectedLevelDoesNotUseLegacyRoute()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                var score = new MaiScore { LevelHash = new string('a', 64) };
                foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.ServiceUnavailable })
                {
                    _http.RespondWith(status, "{\"code\":13,\"message\":\"No such level on server\"}");
                    var before = _http.Requests.Length;
                    Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master)).StatusCode, Is.EqualTo(status));
                    Assert.That(_http.Requests.Length - before, Is.EqualTo(1));
                }

                _http.RespondWith(HttpStatusCode.NotFound, "{\"code\":40400}");
                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

                _http.Responder = _ => throw new HttpRequestException("offline");
                var count = _http.Requests.Length;
                var failed = await song.Activity.SubmitScoreAsync(score, ChartLevel.Master);
                Assert.That(failed.Error!.Kind, Is.EqualTo(ApiErrorKind.Transport));
                Assert.That(failed.Error.OutcomeUnknown, Is.True);
                Assert.That(_http.Requests, Has.Length.EqualTo(count + 1));
                Assert.That(_http.Requests.All(request => request.Uri.AbsolutePath.Contains("maiscore/level/")), Is.True);
            });
        }

        /// <summary>Checks old endpoints without level hashes and cancellation before submission.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_WithoutLevelHashUsesLegacyRoute()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                var warningsBefore = CountQueuedLegacyScoreWarnings();
                _http.RespondWith(HttpStatusCode.OK);
                var score = new MaiScore();
                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master)).IsSuccess, Is.True);
                Assert.That(_http.Requests.Single().Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{song.Id}/score"));
                Assert.That(CountQueuedLegacyScoreWarnings() - warningsBefore, Is.EqualTo(1));

                using var cancellation = new CancellationTokenSource();
                cancellation.Cancel();
                await AssertCanceledAsync(song.Activity.SubmitScoreAsync(score, ChartLevel.Master, null, cancellation.Token).AsTask());
                await AssertCanceledAsync(song.Activity.SubmitScoreAsync(score, ChartLevel.Master, token: cancellation.Token).AsTask());
                Assert.That(_http.Requests.Length, Is.EqualTo(1));
            });
        }

        /// <summary>Checks the fifteen raw grades and all five groups on the level route and its legacy fallback.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_BothRoutesKeepIndividualJudgments()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.Responder = request => request.RequestUri!.AbsolutePath.Contains("maiscore/level/")
                    ? StubHttpScope.Respond(HttpStatusCode.NotFound, string.Empty)
                    : StubHttpScope.Respond(HttpStatusCode.OK, string.Empty);
                var score = new MaiScore
                {
                    LevelHash = new string('a', 64),
                    JudgeStyle = JudgeStyleOption.GACHI,
                    JudgeDetail = JudgeRecords.Detail(
                        tap: JudgeRecords.Info(
                            (JudgeGrade.Miss, 1), (JudgeGrade.LateGood, 2), (JudgeGrade.LateGreat3rd, 3),
                            (JudgeGrade.LateGreat2nd, 4), (JudgeGrade.LateGreat, 5), (JudgeGrade.LatePerfect3rd, 6),
                            (JudgeGrade.LatePerfect2nd, 7), (JudgeGrade.Perfect, 8), (JudgeGrade.FastPerfect2nd, 9),
                            (JudgeGrade.FastPerfect3rd, 10), (JudgeGrade.FastGreat, 11), (JudgeGrade.FastGreat2nd, 12),
                            (JudgeGrade.FastGreat3rd, 13), (JudgeGrade.FastGood, 14), (JudgeGrade.TooFast, 15)),
                        hold: JudgeRecords.Info((JudgeGrade.Perfect, 16)),
                        slide: JudgeRecords.Info((JudgeGrade.Perfect, 17)),
                        breakInfo: JudgeRecords.Info((JudgeGrade.Perfect, 18)),
                        touch: JudgeRecords.Info((JudgeGrade.Perfect, 19)))
                };

                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master)).IsSuccess, Is.True);

                var expectedTap = JObject.Parse(@"{
                    ""miss"":1, ""lateGood"":2, ""lateGreat3rd"":3, ""lateGreat2nd"":4, ""lateGreat"":5,
                    ""latePerfect3rd"":6, ""latePerfect2nd"":7, ""perfect"":8, ""fastPerfect2nd"":9,
                    ""fastPerfect3rd"":10, ""fastGreat"":11, ""fastGreat2nd"":12, ""fastGreat3rd"":13,
                    ""fastGood"":14, ""tooFast"":15
                }");
                Assert.That(_http.Requests, Has.Length.EqualTo(2));
                foreach (var request in _http.Requests)
                {
                    var body = JObject.Parse(request.Body);
                    Assert.That((int?)body["judge_style"], Is.EqualTo(2));
                    Assert.That(body.ContainsKey("playback_record"), Is.False);
                    var detail = body["detail"]!;
                    Assert.That(JToken.DeepEquals(detail["tap"], expectedTap), Is.True, request.Body);
                    Assert.That((int?)detail["hold"]!["perfect"], Is.EqualTo(16));
                    Assert.That((int?)detail["slide"]!["perfect"], Is.EqualTo(17));
                    Assert.That((int?)detail["break"]!["perfect"], Is.EqualTo(18));
                    Assert.That((int?)detail["touch"]!["perfect"], Is.EqualTo(19));
                }
            });
        }

        /// <summary>Checks that the level route carries the IO events in play order with the exact protocol fields.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_LevelRouteSendsPlayback()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.RespondWith(HttpStatusCode.OK);
                var score = new MaiScore { LevelHash = new string('a', 64) };

                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, CreatePlayback())).IsSuccess, Is.True);

                var request = _http.Requests.Single();
                Assert.That(request.Uri.AbsolutePath, Is.EqualTo($"/api/maiscore/level/{score.LevelHash}"));
                var body = JObject.Parse(request.Body);
                Assert.That(body.Properties().Select(property => property.Name),
                    Is.EquivalentTo(new[] { "chartId", "acc", "dxScore", "comboState", "playback_record" }));
                AssertPlayback(body);
            });
        }

        /// <summary>Checks that the legacy fallback carries the same IO events as the unsupported level route.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_LegacyFallbackSendsPlayback()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.Responder = request => request.RequestUri!.AbsolutePath.Contains("maiscore/level/")
                    ? StubHttpScope.Respond(HttpStatusCode.NotFound, string.Empty)
                    : StubHttpScope.Respond(HttpStatusCode.OK, string.Empty);
                var score = new MaiScore { LevelHash = new string('a', 64) };

                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, CreatePlayback())).IsSuccess, Is.True);

                var requests = _http.Requests;
                Assert.That(requests, Has.Length.EqualTo(2));
                AssertPlayback(JObject.Parse(requests[0].Body));
                Assert.That(requests[1].Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{song.Id}/score"));
                var legacy = JObject.Parse(requests[1].Body);
                Assert.That(legacy.Properties().Select(property => property.Name),
                    Is.EquivalentTo(new[] { "hash", "chartLevel", "acc", "dxScore", "comboState", "playback_record" }));
                AssertPlayback(legacy);
            });
        }

        /// <summary>Checks on both routes that a missing recording is omitted and an idle recording retains its frames.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_DistinguishesMissingAndEmptyRecording()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.RespondWith(HttpStatusCode.OK);
                var scores = new[] { new MaiScore { LevelHash = new string('a', 64) }, new MaiScore() };
                foreach (var score in scores)
                {
                    Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, null)).IsSuccess, Is.True);
                    Assert.That(JObject.Parse(_http.Requests.Last().Body).ContainsKey("playback_record"), Is.False);

                    var idle = new Sdk.PlaybackRecord { Frames = new[] { new Sdk.PlaybackFrame { Time = 1f, Delta = 0.016f } } };
                    Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, idle)).IsSuccess, Is.True);
                    var playback = JObject.Parse(_http.Requests.Last().Body)["playback_record"]!;
                    Assert.That(playback["frames"]!.Count(), Is.EqualTo(1));
                    var records = playback["records"];
                    Assert.That(records?.Type, Is.EqualTo(JTokenType.Array));
                    Assert.That(records!.Count(), Is.EqualTo(0));
                }
                Assert.That(_http.Requests, Has.Length.EqualTo(4));
            });
        }

        /// <summary>Checks that a score refused as too large is sent once more without its IO events, with a single warning.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_TooLargeRequestIsResentWithoutRecords()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                var warningsBefore = CountQueuedWarnings(TooLargeWarning);
                _http.Responder = _ => StubHttpScope.Respond(
                    _http.Requests.Length == 1 ? HttpStatusCode.RequestEntityTooLarge : HttpStatusCode.OK, string.Empty);
                var score = new MaiScore
                {
                    LevelHash = new string('a', 64),
                    DXScore = 42,
                    JudgeStyle = JudgeStyleOption.DEFAULT,
                    JudgeDetail = JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, 14)))
                };

                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, CreatePlayback())).IsSuccess, Is.True);

                var requests = _http.Requests;
                Assert.That(requests, Has.Length.EqualTo(2));
                Assert.That(requests[1].Uri, Is.EqualTo(requests[0].Uri));
                var refused = JObject.Parse(requests[0].Body);
                AssertPlayback(refused);
                Assert.That((int?)refused["judge_style"], Is.Zero);
                Assert.That((int?)refused["detail"]!["tap"]!["perfect"], Is.EqualTo(14));
                refused.Remove("playback_record");
                Assert.That(JToken.DeepEquals(JObject.Parse(requests[1].Body), refused), Is.True, "Only the recording is dropped.");
                Assert.That(CountQueuedWarnings(TooLargeWarning) - warningsBefore, Is.EqualTo(1));
            });
        }

        /// <summary>Checks that both rounds use the same fallback when the legacy route refuses the score as too large.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_TooLargeLegacyRequestRepeatsFallbackWithoutRecords()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.Responder = request =>
                {
                    if (request.RequestUri!.AbsolutePath.Contains("maiscore/level/"))
                    {
                        return StubHttpScope.Respond(HttpStatusCode.NotFound, string.Empty);
                    }
                    var hasRecords = JObject.Parse(_http.Requests.Last().Body).ContainsKey("playback_record");
                    return StubHttpScope.Respond(hasRecords ? HttpStatusCode.RequestEntityTooLarge : HttpStatusCode.OK, string.Empty);
                };
                var score = new MaiScore { LevelHash = new string('a', 64) };

                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, CreatePlayback())).IsSuccess, Is.True);

                var levelPath = $"/api/maiscore/level/{score.LevelHash}";
                var legacyPath = $"/api/maichart/{song.Id}/score";
                var requests = _http.Requests;
                Assert.That(requests.Select(request => request.Uri.AbsolutePath),
                    Is.EqualTo(new[] { levelPath, legacyPath, levelPath, legacyPath }));
                Assert.That(requests.Select(request => JObject.Parse(request.Body).ContainsKey("playback_record")),
                    Is.EqualTo(new[] { true, true, false, false }));
            });
        }

        /// <summary>Checks that a server refusing even the score without IO events receives no third request.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_PersistentTooLargeFailsAfterSecondRequest()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.RespondWith(HttpStatusCode.RequestEntityTooLarge);
                var score = new MaiScore { LevelHash = new string('a', 64) };

                var result = await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, CreatePlayback());

                Assert.That(result.IsSuccess, Is.False);
                Assert.That(result.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
                Assert.That(_http.Requests, Has.Length.EqualTo(2));
            });
        }

        /// <summary>Checks the failures that must not send a play again, because it may be stored already or cannot get smaller.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_OtherFailuresAreNotResentWithoutRecords()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                var score = new MaiScore { LevelHash = new string('a', 64) };
                foreach (var status in new[] { HttpStatusCode.BadRequest, HttpStatusCode.ServiceUnavailable })
                {
                    _http.RespondWith(status);
                    var before = _http.Requests.Length;
                    var rejected = await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, CreatePlayback());
                    Assert.That(rejected.StatusCode, Is.EqualTo(status));
                    Assert.That(_http.Requests.Length - before, Is.EqualTo(1), $"Status {status}");
                }

                _http.Responder = _ => throw new HttpRequestException("offline");
                var beforeTransport = _http.Requests.Length;
                var failed = await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, CreatePlayback());
                Assert.That(failed.Error!.OutcomeUnknown, Is.True);
                Assert.That(_http.Requests.Length - beforeTransport, Is.EqualTo(1), "Transport failure");

                _http.RespondWith(HttpStatusCode.RequestEntityTooLarge);
                var beforePlain = _http.Requests.Length;
                var plain = await song.Activity.SubmitScoreAsync(score, ChartLevel.Master);
                Assert.That(plain.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
                Assert.That(_http.Requests.Length - beforePlain, Is.EqualTo(1), "Too large without records");
            });
        }

        /// <summary>Checks that canceling while the server refuses the score as too large prevents the second request.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_CancellationPreventsResendWithoutRecords()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                using var cancellation = new CancellationTokenSource();
                _http.Responder = _ =>
                {
                    cancellation.Cancel();
                    return StubHttpScope.Respond(HttpStatusCode.RequestEntityTooLarge, string.Empty);
                };
                var score = new MaiScore { LevelHash = new string('a', 64) };

                await AssertCanceledAsync(song.Activity.SubmitScoreAsync(score, ChartLevel.Master, CreatePlayback(), cancellation.Token).AsTask());

                Assert.That(_http.Requests, Has.Length.EqualTo(1));
            });
        }

        /// <summary>Checks that a full recording fits the server's 32 MiB JSON limit, including randomized placements.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PostScoreAsync_LongestRecordingFitsRequestLimit()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                _http.RespondWith(HttpStatusCode.OK);
                var frames = new Sdk.PlaybackFrame[Sdk.PlaybackRecord.MaxFrames];
                var records = new Sdk.PlaybackInput[Sdk.PlaybackRecord.MaxRecords];
                const float duration = 1.2345679e-20f;
                Array.Fill(frames, new Sdk.PlaybackFrame { Time = -duration, Delta = duration });
                Array.Fill(records, new Sdk.PlaybackInput
                {
                    FrameIndex = frames.Length - 1,
                    InputId = 135,
                    State = 1,
                    PressTime = -duration
                });
                var areas = Enumerable.Range(0, 33).ToArray();
                var randomMaps = Enumerable.Range(0, Sdk.PlaybackRecord.MaxRandomMaps)
                    .Select(index => new Sdk.PlaybackRandomMap { PointIndex = index, Areas = areas }).ToArray();
                var playback = new Sdk.PlaybackRecord
                {
                    Frames = frames,
                    Records = records,
                    Settings = new Sdk.PlaybackSettings { RandomMaps = randomMaps }
                };
                var score = new MaiScore
                {
                    LevelHash = new string('a', 64),
                    JudgeStyle = JudgeStyleOption.DEFAULT,
                    JudgeDetail = JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, records.Length)))
                };

                Assert.That((await song.Activity.SubmitScoreAsync(score, ChartLevel.Master, playback)).IsSuccess, Is.True);
                // The body is ASCII, so its length equals the number of bytes sent.
                Assert.That(_http.Requests.Single().Body.Length, Is.LessThanOrEqualTo(32 * 1024 * 1024));
            });
        }

        /// <summary>Creates a short play with a mapped click, a held zone and a frame without changes.</summary>
        /// <returns>A playback record in processing order.</returns>
        private static Sdk.PlaybackRecord CreatePlayback()
        {
            return new Sdk.PlaybackRecord
            {
                Settings = new Sdk.PlaybackSettings
                {
                    AudioOffsetSec = 0.03125f,
                    InputTimestampJudge = false,
                    ContinuousSlidePath = true
                },
                Frames = new[]
                {
                    new Sdk.PlaybackFrame { Time = -0.125f, Delta = 0.015625f },
                    new Sdk.PlaybackFrame { Time = -0.0625f, Delta = 0.0625f },
                    new Sdk.PlaybackFrame { Time = 0.03125f, Delta = 0.0625f }
                },
                Records = new[]
                {
                    new Sdk.PlaybackInput { FrameIndex = 0, InputId = 16, State = 1, PressTime = -0.125125f },
                    new Sdk.PlaybackInput { FrameIndex = 2, InputId = 135, State = 2 },
                    new Sdk.PlaybackInput { FrameIndex = 2, InputId = 16, State = 1 },
                    new Sdk.PlaybackInput { FrameIndex = 2, InputId = 16, State = 0 }
                }
            };
        }

        /// <summary>Checks every field sent from the playback fixture to either score endpoint.</summary>
        /// <param name="body">The submitted JSON body.</param>
        private static void AssertPlayback(JObject body)
        {
            var expected = JObject.Parse(@"{
                ""version"":1,
                ""settings"":{
                    ""audio_offset_sec"":0.03125, ""display_offset_sec"":0,
                    ""judge_offset_sec"":0, ""touch_panel_offset_sec"":0,
                    ""input_timestamp_judge"":false, ""judge_mode"":""modern"",
                    ""mirror"":""off"", ""rotation"":0, ""slide_skipping"":true,
                    ""subdivide_slide_judge_grade"":false, ""button_ring_for_touch"":false,
                    ""continuous_slide_path"":true
                },
                ""frames"":[
                    {""time"":-0.125,""delta"":0.015625},
                    {""time"":-0.0625,""delta"":0.0625},
                    {""time"":0.03125,""delta"":0.0625}
                ],
                ""records"":[
                    {""frame_index"":0,""input_id"":16,""state"":1,""press_time"":-0.125125},
                    {""frame_index"":2,""input_id"":135,""state"":2},
                    {""frame_index"":2,""input_id"":16,""state"":1},
                    {""frame_index"":2,""input_id"":16,""state"":0}
                ]
            }");
            Assert.That(body.ContainsKey("records"), Is.False);
            var playback = body["playback_record"]!;
            // Mono may write more decimal digits than CoreCLR for the same binary32 press.
            var actualPress = playback["records"]![0]!["press_time"]!;
            var expectedPress = expected["records"]![0]!["press_time"]!;
            Assert.That(actualPress.Type, Is.EqualTo(JTokenType.Float));
            Assert.That((float)actualPress, Is.EqualTo((float)expectedPress));
            expectedPress.Replace(actualPress.DeepClone());
            Assert.That(JToken.DeepEquals(playback, expected), Is.True, body.ToString());
        }

        /// <summary>Counts queued warnings about submitting a score through an older API.</summary>
        /// <returns>The number of queued warnings for legacy score submissions.</returns>
        private static int CountQueuedLegacyScoreWarnings()
        {
            return CountQueuedWarnings("Submitting score through the legacy API");
        }

        /// <summary>Counts queued warnings containing a text.</summary>
        /// <param name="text">The text identifying the warning.</param>
        /// <returns>The number of matching queued warnings.</returns>
        private static int CountQueuedWarnings(string text)
        {
            var logs = PrivateMember.GetStaticField<IEnumerable>(typeof(MajDebug), "s_logQueue");
            return logs.Cast<object>().Count(log =>
                PrivateMember.GetProperty<LogLevel>(log, "Level") == LogLevel.Warning
                && PrivateMember.GetProperty<object>(log, "Condition").ToString()!.Contains(text));
        }

        /// <summary>Checks that the network assembly owns all wire contracts and has no dependency on the game.</summary>
        [Test]
        public void NetworkModels_AreIndependentOfTheGame()
        {
            var game = typeof(OnlineSessions).Assembly;
            var network = typeof(ApiEndpoint).Assembly;
            Assert.That(typeof(MajdataNet.Client.Models.ScoreRequest).Assembly, Is.SameAs(typeof(MajdataNetClient).Assembly));
            Assert.That(typeof(MajdataNet.Client.Models.AccountScore).Assembly, Is.SameAs(typeof(MajdataNetClient).Assembly));
            Assert.That(game.GetTypes().Where(type => type.Namespace == typeof(UserProfile).Namespace), Is.Empty);
            Assert.That(network.GetReferencedAssemblies().Select(name => name.Name), Does.Not.Contain(game.GetName().Name));
        }

        /// <summary>Checks that the submission captures the played level identity without persisting local score fields.</summary>
        [Test]
        public void MaiScore_ToOnlineScoreUsesPlayedLevel()
        {
            using var song = CreateSong();
            var levelHash = new string('b', 64);
            song.Record.SetLevelHashes(new string?[] { null, null, null, null, levelHash, null, null });
            var result = new GameResult
            {
                SongDetail = song,
                Acc = new Accurate { DX = 100.125, Classic = 99.25 },
                DXScore = 42,
                ComboState = ComboState.AP
            };

            var play = MaiScore.CreateFromResult(result, ChartLevel.Master);
            var score = play.ToOnlineScore(Guid.Parse(song.Id));

            Assert.That(score.ChartId, Is.EqualTo(Guid.Parse(song.Id)));
            Assert.That(play.LevelHash, Is.EqualTo(levelHash));
            Assert.That(play.ToLegacyScore(song.Hash, ChartLevel.Master).ChartLevel, Is.EqualTo((int)ChartLevel.Master));
            Assert.That(score.Acc.Dx, Is.EqualTo(result.Acc.DX));
            Assert.That(score.Acc.Classic, Is.EqualTo(result.Acc.Classic));
            Assert.That(score.DxScore, Is.EqualTo(42));
            Assert.That(score.ComboState, Is.EqualTo(MajdataNet.Client.Models.ComboState.AP));
        }

        /// <summary>Checks that a missing avatar identifier or avatar file yields no sprite.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetAvatarAsync_WithoutAvatar_ReturnsNull()
        {
            return UniTask.ToCoroutine(async () =>
            {
                Assert.That(await Context.Account.GetAvatarAsync(null), Is.Null);
                Assert.That(await Context.Account.GetAvatarAsync(string.Empty), Is.Null);
                Assert.That(_http.Requests, Is.Empty);

                _http.RespondWith(HttpStatusCode.NotFound);
                Assert.That(await Context.Account.GetAvatarAsync("a b"), Is.Null);
                Assert.That(_http.Requests.Single().Uri.AbsolutePath, Is.EqualTo("/api/avatar/a%20b"));
            });
        }
    }
}
