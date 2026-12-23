using UserProfile = MajdataNet.Client.Models.UserProfile;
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
            MajEnv.Online.Reset();
        }

        /// <summary>Checks that concurrent requests converge on one session per instance, including for equal URLs.</summary>
        [Test]
        public void GetContext_SharesOnlyTheSameInstance()
        {
            var endpoint = CreateEndpoint();
            var contexts = new ApiEndpointContext[32];
            Parallel.For(0, contexts.Length, index =>
            {
                contexts[index] = MajEnv.Online.GetContext(endpoint);
            });

            var first = contexts[0];
            Assert.That(contexts, Is.All.SameAs(first));
            Assert.That(first.Endpoint, Is.SameAs(endpoint));
            first.SetAuthentication(NetAuthMethodOption.Plain, "entered", "entered-password");
            first.SetUserProfile(new UserProfile { Username = "player", Nickname = "Player" });
            first.Machine.IsRegistered = true;

            var other = MajEnv.Online.GetContext(CreateEndpoint());
            Assert.That(other, Is.Not.SameAs(first));
            Assert.That(first.Client, Is.SameAs(MajEnv.Online.GetContext(endpoint).Client));
            Assert.That(first.Client.ApiRoot, Is.EqualTo(endpoint.Url));
            Assert.That(other.Client, Is.Not.SameAs(first.Client));
            Assert.That(other.IsLoggedIn, Is.False);
            Assert.That(other.Machine.IsRegistered, Is.Null);
            Assert.That(other.AuthMethod, Is.EqualTo(NetAuthMethodOption.None));
            Assert.That(other.AuthUsername, Is.EqualTo("configured"));
            Assert.That(other.AuthPassword, Is.EqualTo("configured-password"));
            Assert.That(other.UserProfile, Is.Null);
            Assert.That(other.Avatar, Is.Null);
            Assert.That(MajEnv.Online.IsLoggedIn(endpoint), Is.True);
            Assert.That(MajEnv.Online.FindContext(endpoint)?.Machine.IsRegistered == true, Is.True);
        }

        /// <summary>Checks that sign-in and profile updates cannot reach the serialized settings.</summary>
        [Test]
        public void EndpointRoundTrip_ExcludesSessionAndTemporaryCredentials()
        {
            var endpoint = CreateEndpoint();
            var original = JsonConvert.SerializeObject(endpoint);
            var context = MajEnv.Online.GetContext(endpoint);
            context.SetAuthentication(NetAuthMethodOption.Plain, "entered", "entered-password");
            context.SetUserProfile(new UserProfile { Username = "account", Nickname = "Player" });

            var json = JsonConvert.SerializeObject(endpoint);
            Assert.That(json, Is.EqualTo(original));
            var copy = JsonConvert.DeserializeObject<ApiEndpoint>(json)!;
            Assert.That(MajEnv.Online.FindContext(copy), Is.Null);
            Assert.That(MajEnv.Online.GetContext(copy).AuthUsername, Is.EqualTo("configured"));
            Assert.That(MajEnv.Online.GetContext(copy).AuthPassword, Is.EqualTo("configured-password"));
            Assert.That(MajEnv.Online.IsLoggedIn(copy), Is.False);
        }

        /// <summary>Checks that a server profile alone identifies a login, independently of form credentials.</summary>
        [Test]
        public void UserProfile_IsTheOnlyLoginState()
        {
            var context = MajEnv.Online.GetContext(CreateEndpoint());
            context.SetAuthentication(NetAuthMethodOption.Plain, "email", "password");
            Assert.That(context.UserProfile, Is.Null);
            Assert.That(context.IsLoggedIn, Is.False);

            var profile = new UserProfile
            {
                Username = "player",
                Nickname = "display",
                AvatarId = "avatar",
                Introduction = "bio"
            };
            context.SetUserProfile(profile);
            Assert.That(context.UserProfile, Is.SameAs(profile));
            Assert.That(context.UserProfile!.Username, Is.EqualTo("player"));
            Assert.That(context.AuthUsername, Is.EqualTo("email"));
            Assert.That(context.IsLoggedIn, Is.True);

            context.SetUserProfile(null);
            context.SetAvatar(profile, null);
            Assert.That(context.UserProfile, Is.Null);
            Assert.That(context.IsLoggedIn, Is.False);
            Assert.That(context.AuthMethod, Is.EqualTo(NetAuthMethodOption.Plain));

            context.SetUserProfile(profile);
            context.ResetAccount();
            Assert.That(context.UserProfile, Is.Null);
            Assert.That(context.IsLoggedIn, Is.False);
            Assert.That(context.AuthUsername, Is.EqualTo("configured"));
            Assert.That(context.AuthMethod, Is.EqualTo(NetAuthMethodOption.None));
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
                var prior = MajEnv.Online.GetContext(endpoint);
                prior.SetAuthentication(NetAuthMethodOption.Plain, "entered", "entered-password");
                prior.SetUserProfile(new UserProfile { Username = "player" });
                prior.Machine.IsRegistered = true;
                MajEnv.Online.Reset();

                Assert.That(prior.IsLoggedIn, Is.False);
                Assert.That(prior.UserProfile, Is.Null);
                Assert.That(prior.AuthMethod, Is.EqualTo(NetAuthMethodOption.None));
                Assert.That(prior.AuthPassword, Is.EqualTo(endpoint.Password));
                Assert.That(MajEnv.Online.FindContext(endpoint)?.Machine.IsRegistered == true, Is.False);
                Assert.That(MajEnv.Online.IsLoggedIn(endpoint), Is.False);
                Assert.That(MajEnv.Online.HasSignInMethod(endpoint), Is.False);
                Assert.That(await OnlineUserSettingApi.Shared.FetchAsync(endpoint), Is.Null);
                Assert.That(await OnlineUserSettingApi.Shared.StoreAsync(endpoint, "{}"), Is.False);
                Assert.That(MajEnv.Online.FindContext(endpoint), Is.Null);
                await MajEnv.Online.HeartbeatAsync();
                await MajEnv.Online.LogoutAllAsync();
                Assert.That(http.Requests, Is.Empty);
                Assert.That(MajEnv.Online.GetContext(endpoint), Is.Not.SameAs(prior));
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
                MajEnv.Online.GetContext(endpoint).SetUserProfile(new UserProfile { Username = "player" });
                MajEnv.Online.GetContext(other).SetUserProfile(new UserProfile { Username = "player" });
                http.RespondWith(HttpStatusCode.Unauthorized);

                Assert.That(await OnlineUserSettingApi.Shared.FetchAsync(endpoint), Is.Null);
                Assert.That(MajEnv.Online.GetContext(endpoint).UserProfile, Is.Null);
                Assert.That(MajEnv.Online.GetContext(other).UserProfile, Is.Not.Null);
                Assert.That(MajEnv.Online.IsLoggedIn(endpoint), Is.False);
                Assert.That(MajEnv.Online.IsLoggedIn(other), Is.True);
                Assert.That(await OnlineUserSettingApi.Shared.StoreAsync(endpoint, "{}"), Is.False);
                Assert.That(await MajEnv.Online.GetContext(endpoint).Catalog.GetFeedAsync(1, 10), Is.Null);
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
                var context = MajEnv.Online.GetContext(endpoint);
                context.SetUserProfile(new UserProfile { Username = "player" });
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
