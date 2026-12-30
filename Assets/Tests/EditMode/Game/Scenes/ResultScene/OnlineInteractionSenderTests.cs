using Sdk = MajdataNet.Client.Models;
using UserProfile = MajdataNet.Client.Models.UserProfile;
using System;
using System.Collections;
using System.Net;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using MajdataPlay.Scenes.Result.Components;
using MajdataPlay.Scenes.Result.Components.Indicators;
using MajdataPlay.Tests.Game.Misc.Support;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes.ResultScene
{
    /// <summary>
    /// Covers how <see cref="OnlineInteractionSender"/> sends a play again after a failure. Every request is answered by a
    /// stub HTTP handler, so no network access happens.
    /// </summary>
    public class OnlineInteractionSenderTests
    {
        /// <summary>The stub HTTP clients.</summary>
        private StubHttpScope _http = null!;

        /// <summary>The temporary storage for online song caches.</summary>
        private TemporaryDirectory _temporary = null!;

        /// <summary>The game objects of the sender and its indicator.</summary>
        private TestObjects _objects = null!;

        /// <summary>Installs the stub clients.</summary>
        [SetUp]
        public void SetUp()
        {
            _http = new StubHttpScope();
            _temporary = new TemporaryDirectory();
            _objects = new TestObjects();
        }

        /// <summary>Destroys the game objects and restores the HTTP clients.</summary>
        [TearDown]
        public void TearDown()
        {
            _objects.Dispose();
            _http.Dispose();
            _temporary.Dispose();
        }

        /// <summary>Checks that a retry repeats the score with its IO events and that an accepted score is not sent again.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SendScoreAsync_RetryRepeatsPlayback()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var song = CreateSong();
                var sender = CreateSender();
                var playback = new Sdk.PlaybackRecord
                {
                    Frames = new[]
                    {
                        new Sdk.PlaybackFrame { Time = -0.1f, Delta = 0.016f },
                        new Sdk.PlaybackFrame { Time = 0.2f, Delta = 0.3f }
                    },
                    Records = new[]
                    {
                        new Sdk.PlaybackInput { InputId = 16, State = 1, FrameIndex = 0, PressTime = -0.1125f },
                        new Sdk.PlaybackInput { InputId = 16, State = 0, FrameIndex = 1 }
                    }
                };
                sender.Init(song, new MaiScore { LevelHash = new string('a', 64) }, ChartLevel.Master, playback);

                _http.RespondWith(HttpStatusCode.ServiceUnavailable);
                await sender.SendScoreAsync();
                Assert.That(_http.Requests, Has.Length.EqualTo(1), "A failure is not retried automatically.");

                _http.RespondWith(HttpStatusCode.OK);
                await sender.SendScoreAsync();
                await sender.SendScoreAsync();

                var requests = _http.Requests;
                Assert.That(requests, Has.Length.EqualTo(2));
                Assert.That(requests[1].Body, Is.EqualTo(requests[0].Body));
                var sent = JObject.Parse(requests[1].Body)["playback_record"]!;
                Assert.That((float?)sent["frames"]![1]!["time"], Is.EqualTo(0.2f));
                Assert.That((float?)sent["records"]![0]!["press_time"], Is.EqualTo(-0.1125f));
                Assert.That((int?)sent["records"]![1]!["frame_index"], Is.EqualTo(1));
            });
        }

        /// <summary>Creates the sender with every serialized view it touches.</summary>
        /// <returns>The sender.</returns>
        private OnlineInteractionSender CreateSender()
        {
            var indicator = _objects.Add<ScoreUploadIndicator>();
            AddIcon(indicator, "_uploadingIconDisplayer");
            AddIcon(indicator, "_successIconDisplayer");
            AddIcon(indicator, "_errorIconDisplayer");
            PrivateMember.SetField(indicator, "_textDisplayer", _objects.Add<TextMeshProUGUI>("Text", indicator.transform));
            var sender = _objects.Add<OnlineInteractionSender>();
            PrivateMember.SetField(sender, "_scoreUploadIndicator", indicator);
            return sender;
        }

        /// <summary>Adds an icon by its field type, because this assembly does not reference the vector graphics package.</summary>
        /// <param name="indicator">The indicator receiving the icon.</param>
        /// <param name="field">The serialized icon field.</param>
        private void AddIcon(ScoreUploadIndicator indicator, string field)
        {
            var iconType = typeof(ScoreUploadIndicator).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType;
            var icon = _objects.Create(field, indicator.transform).AddComponent(iconType);
            PrivateMember.SetField(indicator, field, icon);
        }

        /// <summary>Creates an online song whose endpoint has a signed-in player.</summary>
        /// <returns>The online song.</returns>
        private OnlineSongDetail CreateSong()
        {
            var endpoint = new ApiEndpoint
            {
                Name = "Server",
                Url = new Uri("https://api.invalid/api/")
            };
            var context = MajEnv.Online.GetContext(endpoint);
            context.SetUserProfile(new UserProfile { Username = "player" });
            context.SetAuthentication(NetAuthMethodOption.QRCode);
            var detail = new MajnetSongDetail
            {
                Id = Guid.NewGuid().ToString(),
                Title = "Song",
                Hash = "aGFzaA==",
                Levels = new[] { "1" }
            };
            var cache = new OnlineChartCache(
                new ObjectStore(_temporary.Directory.CreateDirectory("Objects"), _temporary.Directory.CreateDirectory("Partials")),
                false);
            return new OnlineSongDetail(endpoint, detail, cache.CreateTransientRecord(endpoint, detail));
        }
    }
}
