using Cysharp.Threading.Tasks;
using MajdataPlay.Net;
using MajdataPlay.Settings.Sync;
using MajdataPlay.Net.Models;
using MajdataPlay.Tests.Game.Misc.Support;
using Newtonsoft.Json;
using NUnit.Framework;
using System;
using System.Collections;
using System.Net;
using System.Threading.Tasks;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Net
{
    /// <summary>Verifies ownership, isolation and lifecycle of online endpoint sessions.</summary>
    public class ApiEndpointContextTests
    {
        /// <summary>Creates a fresh configuration sharing the same URL as all other instances in a test.</summary>
        /// <returns>A configured endpoint with no session.</returns>
        private static ApiEndpoint CreateEndpoint()
        {
            return new ApiEndpoint
            {
                Name = "Server",
                Url = new Uri("https://api.invalid/api/"),
                Username = "configured",
                Password = "configured-password",
                AutoLogin = true
            };
        }

        /// <summary>Releases all sessions created by the test.</summary>
        [TearDown]
        public void TearDown()
        {
            Online.ResetEndpointContexts();
        }

        /// <summary>Checks that concurrent requests converge on one session per instance, including for equal URLs.</summary>
        [Test]
        public void GetContext_SharesOnlyTheSameInstance()
        {
            var endpoint = CreateEndpoint();
            var contexts = new ApiEndpointContext[32];
            Parallel.For(0, contexts.Length, index =>
            {
                contexts[index] = Online.GetContext(endpoint);
            });

            var first = contexts[0];
            Assert.That(contexts, Is.All.SameAs(first));
            Assert.That(first.Endpoint, Is.SameAs(endpoint));
            first.SetAuthentication(NetAuthMethodOption.Plain, "entered", "entered-password");
            first.SetLoggedIn(true);
            first.SetProfile(new UserProfile { Username = "player", Nickname = "Player" }, null);
            first.Machine.IsRegistered = true;

            var other = Online.GetContext(CreateEndpoint());
            Assert.That(other, Is.Not.SameAs(first));
            Assert.That(first.Client, Is.SameAs(Online.GetContext(endpoint).Client));
            Assert.That(first.Client.ApiRoot, Is.EqualTo(endpoint.Url));
            Assert.That(other.Client, Is.Not.SameAs(first.Client));
            Assert.That(other.IsLoggedIn, Is.False);
            Assert.That(other.Machine.IsRegistered, Is.Null);
            Assert.That(other.AuthMethod, Is.EqualTo(NetAuthMethodOption.None));
            Assert.That(other.AuthUsername, Is.EqualTo("configured"));
            Assert.That(other.AuthPassword, Is.EqualTo("configured-password"));
            Assert.That(other.Username, Is.Empty);
            Assert.That(other.Nickname, Is.Empty);
            Assert.That(other.Avatar, Is.Null);
            Assert.That(Online.Account.IsLoggedIn(endpoint), Is.True);
            Assert.That(Online.FindContext(endpoint)?.Machine.IsRegistered == true, Is.True);
        }

        /// <summary>Checks that sign-in and profile updates cannot reach the serialized settings.</summary>
        [Test]
        public void EndpointRoundTrip_ExcludesSessionAndTemporaryCredentials()
        {
            var endpoint = CreateEndpoint();
            var original = JsonConvert.SerializeObject(endpoint);
            var context = Online.GetContext(endpoint);
            context.SetLoggedIn(true);
            context.SetAuthentication(NetAuthMethodOption.Plain, "entered", "entered-password");
            context.SetProfile(new UserProfile { Username = "account", Nickname = "Player" }, null);

            var json = JsonConvert.SerializeObject(endpoint);
            Assert.That(json, Is.EqualTo(original));
            var copy = JsonConvert.DeserializeObject<ApiEndpoint>(json)!;
            Assert.That(Online.FindContext(copy), Is.Null);
            Assert.That(Online.GetContext(copy).AuthUsername, Is.EqualTo("configured"));
            Assert.That(Online.GetContext(copy).AuthPassword, Is.EqualTo("configured-password"));
            Assert.That(Online.Account.IsLoggedIn(copy), Is.False);
        }

        /// <summary>Checks display fallbacks, identity and rejection of a profile that arrives after expiry.</summary>
        [Test]
        public void Profile_UsesTheCurrentAccountAndIgnoresLateUpdates()
        {
            var context = Online.GetContext(CreateEndpoint());
            context.SetLoggedIn(true);
            context.SetAuthentication(NetAuthMethodOption.Plain, "email", "password");
            context.SetProfile(null, null);
            Assert.That(context.Nickname, Is.EqualTo("email"));

            var profile = new UserProfile { Username = "id", Nickname = "display" };
            context.SetProfile(profile, null);
            Assert.That(context.Username, Is.EqualTo("id"));
            Assert.That(context.Nickname, Is.EqualTo("display"));
            context.SetLoggedIn(false);
            context.SetProfile(profile, null);
            Assert.That(context.Username, Is.Empty);
            Assert.That(context.Nickname, Is.Empty);

            context.ResetAccount();
            context.SetAuthentication(NetAuthMethodOption.QRCode);
            context.SetLoggedIn(true);
            context.SetProfile(null, null);
            Assert.That(context.Username, Is.EqualTo("???"));
            Assert.That(context.AuthUsername, Is.EqualTo("configured"));
        }

        /// <summary>Checks that reading a guest and resetting a session both leave no requests to send.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ReadOnlyQueries_DoNotEnrollGuestsOrReviveRetiredSessions()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var http = new StubHttpScope();
                var endpoint = CreateEndpoint();
                var prior = Online.GetContext(endpoint);
                prior.SetLoggedIn(true);
                prior.SetAuthentication(NetAuthMethodOption.Plain, "entered", "entered-password");
                prior.SetProfile(new UserProfile { Username = "player" }, null);
                prior.Machine.IsRegistered = true;
                Online.ResetEndpointContexts();

                Assert.That(prior.IsLoggedIn, Is.False);
                Assert.That(prior.AuthMethod, Is.EqualTo(NetAuthMethodOption.None));
                Assert.That(prior.AuthPassword, Is.EqualTo(endpoint.Password));
                Assert.That(Online.FindContext(endpoint)?.Machine.IsRegistered == true, Is.False);
                Assert.That(Online.Account.IsLoggedIn(endpoint), Is.False);
                Assert.That(Online.Account.HasSignInMethod(endpoint), Is.False);
                Assert.That(await Online.Account.GetFavoriteCollectionsAsync(endpoint), Is.Null);
                Assert.That(await Online.Recommend.GetFeedAsync(endpoint, 1, 10), Is.Null);
                Assert.That(await OnlineUserSettingApi.Shared.FetchAsync(endpoint), Is.Null);
                Assert.That(await OnlineUserSettingApi.Shared.StoreAsync(endpoint, "{}"), Is.False);
                Assert.That(Online.FindContext(endpoint), Is.Null);
                await Online.HeartbeatAsync();
                await Online.Account.LogoutAllAsync();
                Assert.That(http.Requests, Is.Empty);
                Assert.That(Online.GetContext(endpoint), Is.Not.SameAs(prior));
            });
        }

        /// <summary>Checks that a settings rejection expires the same session used by the profile and feed APIs.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator UnauthorizedSettings_ExpireOnlyTheRequestingAccount()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var http = new StubHttpScope();
                var endpoint = CreateEndpoint();
                var other = CreateEndpoint();
                Online.GetContext(endpoint).SetLoggedIn(true);
                Online.GetContext(other).SetLoggedIn(true);
                http.RespondWith(HttpStatusCode.Unauthorized);

                Assert.That(await OnlineUserSettingApi.Shared.FetchAsync(endpoint), Is.Null);
                Assert.That(Online.Account.IsLoggedIn(endpoint), Is.False);
                Assert.That(Online.Account.IsLoggedIn(other), Is.True);
                Assert.That(await OnlineUserSettingApi.Shared.StoreAsync(endpoint, "{}"), Is.False);
                Assert.That(await Online.Recommend.GetFeedAsync(endpoint, 1, 10), Is.Null);
                Assert.That(http.Requests, Has.Length.EqualTo(1));
            });
        }

        /// <summary>Checks raw settings transport, validation and uncertain write results.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Settings_UsesTheSessionAndDoesNotReplayWrites()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var http = new StubHttpScope();
                var endpoint = new ApiEndpoint { Url = new Uri("https://api.invalid/proxy/api") };
                var api = OnlineUserSettingApi.Shared;
                var context = Online.GetContext(endpoint);
                context.SetLoggedIn(true);
                const string json = "{ \"name\" : \"テスト\" }\n";
                http.RespondWith(HttpStatusCode.OK, json);
                Assert.That(await api.FetchAsync(endpoint), Is.EqualTo(json));
                Assert.That(http.Requests[0].Uri.AbsolutePath, Is.EqualTo("/proxy/api/account/gamesetting"));
                http.RespondWith(HttpStatusCode.OK, "{\"userSettingJson\":\"e30=\"}");
                Assert.That(await api.StoreAsync(endpoint, json), Is.True);
                Assert.That(http.Requests[1].Body, Is.EqualTo(json));
                Assert.That(await api.StoreAsync(endpoint, " "), Is.False);
                Assert.That(await api.StoreAsync(endpoint, new string('語', 400000)), Is.False);
                Assert.That(http.Requests, Has.Length.EqualTo(2));
                http.Responder = _ => throw new System.Net.Http.HttpRequestException();
                Assert.That(await api.StoreAsync(endpoint, json), Is.False);
                Assert.That(http.Requests, Has.Length.EqualTo(3));
                http.RespondWith(HttpStatusCode.Unauthorized);
                Assert.That(await api.StoreAsync(endpoint, json), Is.False);
                Assert.That(context.IsLoggedIn, Is.False);
            });
        }
    }
}
