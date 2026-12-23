using UserProfile = MajdataNet.Client.Models.UserProfile;
using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using Cysharp.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using MajdataPlay.Scenes.Result.Components;
using MajdataPlay.Tests.Game.Misc.Support;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes.ResultScene
{
    /// <summary>
    /// Covers how <see cref="SongFeedbackPanel"/> decides from the counts API whether the panel is offered, loads the
    /// vote of the user and sends votes and comments through the vote and comment APIs. Every request is answered by a
    /// stub HTTP handler, so no network access happens.
    /// </summary>
    public class SongFeedbackPanelTests
    {
        /// <summary>The font the panel draws its labels with, which is the font of the comment input.</summary>
        private const string PanelFacePath = "Assets/Fonts/TMP Font Assets/UI/[UI]AlimamaFang.asset";

        /// <summary>Every language key whose value the panel can show.</summary>
        private static readonly string[] s_panelKeys =
        {
            "MAJTEXT_FEEDBACK_BACK",
            "MAJTEXT_FEEDBACK_COMMENT",
            "MAJTEXT_FEEDBACK_DISLIKE",
            "MAJTEXT_FEEDBACK_FAILED",
            "MAJTEXT_FEEDBACK_LIKE",
            "MAJTEXT_FEEDBACK_LOADING",
            "MAJTEXT_FEEDBACK_LOAD_FAILED",
            "MAJTEXT_FEEDBACK_NEXT",
            "MAJTEXT_FEEDBACK_OPEN",
            "MAJTEXT_FEEDBACK_PLACEHOLDER",
            "MAJTEXT_FEEDBACK_QUESTION",
            "MAJTEXT_FEEDBACK_SENDING",
            "MAJTEXT_FEEDBACK_SUBMIT",
            "MAJTEXT_LOGIN_SESSION_EXPIRED",
        };

        /// <summary>The stub HTTP clients.</summary>
        private StubHttpScope _http = null!;

        /// <summary>The temporary storage for online song caches.</summary>
        private TemporaryDirectory _temporary = null!;

        /// <summary>The game objects of the panel.</summary>
        private TestObjects _objects = null!;

        /// <summary>The online song the feedback is about.</summary>
        private OnlineSongDetail _song = null!;

        /// <summary>The panel under test, ready to send feedback for <see cref="_song"/>.</summary>
        private SongFeedbackPanel _panel = null!;

        /// <summary>Installs the stub clients and creates the song and the panel.</summary>
        [SetUp]
        public void SetUp()
        {
            _http = new StubHttpScope();
            _temporary = new TemporaryDirectory();
            _objects = new TestObjects();
            _song = CreateSong();
            _panel = CreatePanel();
        }

        /// <summary>Destroys the panel and the song and restores the HTTP clients.</summary>
        [TearDown]
        public void TearDown()
        {
            _objects.Dispose();
            _song.Dispose();
            _http.Dispose();
            _temporary.Dispose();
        }

        /// <summary>
        /// Checks that the panel is offered when a server other than majdata.net answers the counts API, and that those
        /// counts become the loaded vote instead of being read again.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator InitAsync_OffersFeedbackWhenServerProvidesInteractions()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.Responder = request => StubHttpScope.Respond(HttpStatusCode.OK, "{\"plays\":2,\"score\":3,\"myVote\":-1}");

                await _panel.InitAsync(_song, true);

                Assert.That(_panel.IsAvailable, Is.True);
                Assert.That(_panel.IsFirstPlay, Is.True);
                Assert.That(PrivateMember.GetField<bool>(_panel, "_loaded"), Is.True);
                Assert.That(PrivateMember.GetField<int>(_panel, "_vote"), Is.EqualTo(-1));
                Assert.That(PrivateMember.GetField<GameObject>(_panel, "_dislikeOutline").activeSelf, Is.True);
                var requests = _http.Requests;
                Assert.That(requests.Length, Is.EqualTo(1));
                Assert.That(requests[0].Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{_song.Id}/interactsum"));
            });
        }

        /// <summary>Checks that a server without the counts API keeps the panel closed, without retrying the missing route.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator InitAsync_KeepsFeedbackClosedWhenServerHasNoInteractions()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.Responder = request => StubHttpScope.Respond(HttpStatusCode.NotFound, "{\"code\":40499,\"message\":\"API not supported\"}");

                await _panel.InitAsync(_song, true);

                Assert.That(_panel.IsAvailable, Is.False);
                Assert.That(_panel.IsOpen, Is.False);
                Assert.That(PrivateMember.GetField<bool>(_panel, "_loaded"), Is.False);
                Assert.That(_http.Requests.Length, Is.EqualTo(1));
            });
        }

        /// <summary>Checks that the panel sends no request when the result screen does not allow rating, such as in dan mode.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator InitAsync_SendsNothingWhenRatingIsNotAllowed()
        {
            return UniTask.ToCoroutine(async () =>
            {
                await _panel.InitAsync(_song, false);

                Assert.That(_panel.IsAvailable, Is.False);
                Assert.That(_http.Requests, Is.Empty);
            });
        }

        /// <summary>
        /// Checks that the panel loads the stored vote from the counts API, then sends a changed vote with PUT and a trimmed
        /// comment with POST, and has nothing left to send afterwards.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SubmitAsync_SendsChangedVoteAndComment()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.Responder = request =>
                {
                    if (request.Method == HttpMethod.Get)
                    {
                        return StubHttpScope.Respond(HttpStatusCode.OK, "{\"score\":-1,\"downvotes\":1,\"myVote\":-1}");
                    }
                    return request.Method == HttpMethod.Put
                        ? StubHttpScope.Respond(HttpStatusCode.OK, "{\"score\":1,\"upvotes\":1,\"downvotes\":0,\"myVote\":1}")
                        : StubHttpScope.Respond(HttpStatusCode.Created, "{\"id\":\"c\",\"author\":\"me\",\"body\":\"Nice chart\",\"replies\":[]}");
                };

                Assert.That(await _panel.SubmitAsync(), Is.False, "The first submit loads the stored vote.");
                Assert.That(PrivateMember.GetField<GameObject>(_panel, "_dislikeOutline").activeSelf, Is.True);
                Assert.That(_http.Requests.Single().Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{_song.Id}/interactsum"));

                _panel.SelectVote(1);
                Input().text = "  Nice chart  ";
                Assert.That(await _panel.SubmitAsync(), Is.True);

                var requests = _http.Requests;
                Assert.That(requests.Length, Is.EqualTo(3));
                Assert.That(requests[1].Method, Is.EqualTo(HttpMethod.Put));
                Assert.That(requests[1].Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{_song.Id}/vote"));
                Assert.That(JObject.Parse(requests[1].Body)["value"]!.Value<int>(), Is.EqualTo(1));
                Assert.That(requests[2].Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(requests[2].Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{_song.Id}/comments"));
                Assert.That(JObject.Parse(requests[2].Body)["body"]!.Value<string>(), Is.EqualTo("Nice chart"));
                Assert.That(Input().text, Is.Empty);

                Assert.That(await _panel.SubmitAsync(), Is.True);
                Assert.That(_http.Requests.Length, Is.EqualTo(3), "An unchanged vote without a comment sends nothing.");
            });
        }

        /// <summary>Checks that switching from a like to a dislike and withdrawing it both use the JSON vote endpoint.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SubmitAsync_SendsDislikeAndWithdrawal()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.Responder = request => request.Method == HttpMethod.Get
                    ? StubHttpScope.Respond(HttpStatusCode.OK, "{\"score\":1,\"upvotes\":1,\"downvotes\":0,\"myVote\":1}")
                    : StubHttpScope.Respond(HttpStatusCode.OK, "{}");

                Assert.That(await _panel.SubmitAsync(), Is.False, "The first submit loads the existing like.");
                Assert.That(PrivateMember.GetField<GameObject>(_panel, "_likeOutline").activeSelf, Is.True);

                _panel.SelectVote(-1);
                Assert.That(PrivateMember.GetField<GameObject>(_panel, "_likeOutline").activeSelf, Is.False);
                Assert.That(PrivateMember.GetField<GameObject>(_panel, "_dislikeOutline").activeSelf, Is.True);
                Assert.That(await _panel.SubmitAsync(), Is.True);

                _panel.SelectVote(-1);
                Assert.That(PrivateMember.GetField<GameObject>(_panel, "_dislikeOutline").activeSelf, Is.False);
                Assert.That(await _panel.SubmitAsync(), Is.True);

                var requests = _http.Requests;
                Assert.That(requests.Length, Is.EqualTo(3));
                for (var i = 1; i < requests.Length; i++)
                {
                    Assert.That(requests[i].Method, Is.EqualTo(HttpMethod.Put));
                    Assert.That(requests[i].Uri.AbsolutePath, Is.EqualTo($"/api/maichart/{_song.Id}/vote"));
                }
                Assert.That(JObject.Parse(requests[1].Body)["value"]!.Value<int>(), Is.EqualTo(-1));
                Assert.That(JObject.Parse(requests[2].Body)["value"]!.Value<int>(), Is.EqualTo(0));

                Assert.That(await _panel.SubmitAsync(), Is.True);
                Assert.That(_http.Requests.Length, Is.EqualTo(3), "A confirmed withdrawal sends nothing again.");
            });
        }

        /// <summary>
        /// Checks that a vote whose response was lost stays unconfirmed, so going back to the stored vote still sends it,
        /// because the server may already hold the lost vote.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SubmitAsync_ResendsVoteAfterLostResponse()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var loseVotes = true;
                _http.Responder = request =>
                {
                    if (request.Method == HttpMethod.Get)
                    {
                        return StubHttpScope.Respond(HttpStatusCode.OK, "{\"myVote\":0}");
                    }
                    if (loseVotes)
                    {
                        throw new HttpRequestException("lost vote response");
                    }
                    return StubHttpScope.Respond(HttpStatusCode.OK, "{\"score\":0,\"upvotes\":0,\"downvotes\":0,\"myVote\":0}");
                };
                Assert.That(await _panel.SubmitAsync(), Is.False);

                _panel.SelectVote(1);
                Assert.That(await _panel.SubmitAsync(), Is.False, "A lost vote response fails the submit.");
                loseVotes = false;
                _panel.SelectVote(1);
                Assert.That(await _panel.SubmitAsync(), Is.True);

                var votes = _http.Requests.Where(request => request.Method == HttpMethod.Put).ToArray();
                Assert.That(votes.Length, Is.EqualTo(2));
                Assert.That(JObject.Parse(votes[0].Body)["value"]!.Value<int>(), Is.EqualTo(1));
                Assert.That(JObject.Parse(votes[1].Body)["value"]!.Value<int>(), Is.EqualTo(0));

                Assert.That(await _panel.SubmitAsync(), Is.True);
                Assert.That(_http.Requests.Count(request => request.Method == HttpMethod.Put), Is.EqualTo(2), "A confirmed vote is not sent again.");
            });
        }

        /// <summary>Checks that a refused comment keeps its text so the player can send it again.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SubmitAsync_KeepsCommentWhenRefused()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.Responder = request => request.Method == HttpMethod.Get
                    ? StubHttpScope.Respond(HttpStatusCode.OK, "{\"myVote\":0}")
                    : StubHttpScope.Respond(HttpStatusCode.TooManyRequests, "{\"code\":16,\"message\":\"Too many comments, try again later\"}");
                Assert.That(await _panel.SubmitAsync(), Is.False);

                Input().text = "Another comment";
                Assert.That(await _panel.SubmitAsync(), Is.False);

                Assert.That(Input().text, Is.EqualTo("Another comment"));
                Assert.That(_http.Requests.Count(request => request.Method == HttpMethod.Post), Is.EqualTo(1));
                Assert.That(_http.Requests.Any(request => request.Method == HttpMethod.Put), Is.False);
            });
        }

        /// <summary>
        /// Checks that every label of the panel follows the font of the comment input, which is the face that contains
        /// the panel's text. Labels on another face take characters from TMP's fallback atlases and can show a glyph of
        /// another string once the shared atlas changes.
        /// </summary>
        [Test]
        public void ApplyInputFontToLabels_UsesTheInputFontForEveryLabel()
        {
            var face = LoadPanelFace();
            var input = Input();
            input.textComponent.font = face;
            input.textComponent.fontSharedMaterial = face.material;

            _panel.ApplyInputFontToLabels();

            var panel = PrivateMember.GetField<GameObject>(_panel, "_panel");
            var labels = panel.GetComponentsInChildren<TMP_Text>(true)
                .Concat(new[]
                {
                    PrivateMember.GetField<TMP_Text>(_panel, "_feedbackEntryLabel"),
                    PrivateMember.GetField<TMP_Text>(_panel, "_backLabel"),
                    PrivateMember.GetField<TMP_Text>(_panel, "_nextLabel"),
                    PrivateMember.GetField<TMP_Text>(_panel, "_status"),
                })
                .ToArray();
            Assert.That(labels, Is.Not.Empty);
            foreach (var label in labels)
            {
                Assert.That(label.font, Is.SameAs(face), $"{label.name} kept another font");
            }
        }

        /// <summary>
        /// Checks that the panel face contains every character the panel can show in the languages that face serves, so
        /// those labels are drawn from one atlas instead of mixing the static atlas with the shared fallbacks.
        /// </summary>
        /// <param name="language">The code of the language file to check.</param>
        [TestCase("zh-CN")]
        [TestCase("en-US")]
        public void PanelFace_CoversTheLabelsOfTheLanguage(string language)
        {
            var face = LoadPanelFace();
            var document = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/Resources/Langs/{language}.json");
            Assert.That(document, Is.Not.Null);
            var translations = JObject.Parse(document!.text)["Translations"] as JObject;
            Assert.That(translations, Is.Not.Null);

            var missing = new StringBuilder();
            foreach (var key in s_panelKeys)
            {
                var label = translations![key]?.Value<string>();
                Assert.That(label, Is.Not.Null, key);
                foreach (var character in label!)
                {
                    if (!char.IsWhiteSpace(character) && !face.HasCharacter(character) && missing.ToString().IndexOf(character) < 0)
                    {
                        missing.Append(character);
                    }
                }
            }

            Assert.That(missing.ToString(), Is.Empty, $"The panel face has no glyph for: {missing}");
        }

        /// <summary>Checks that showing the recording timer needs no new glyphs on its first frame.</summary>
        /// <param name="language">The language of the save message.</param>
        [TestCase("zh-CN")]
        [TestCase("zh-TW")]
        [TestCase("en-US")]
        [TestCase("ja-JP")]
        public void ConfirmationFont_ContainsTheRecordingTimer(string language)
        {
            var face = LoadPanelFace();
            var document = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/Resources/Langs/{language}.json");
            var text = JObject.Parse(document.text)["Translations"]?["MAJTEXT_SAVING_RECORDING"]?.Value<string>();
            Assert.That(text, Is.Not.Null.And.Not.Empty);
            foreach (var character in text + " 0123456789s")
            {
                Assert.That(face.HasCharacter(character), Is.True, $"Missing recording timer glyph '{character}' in {language}");
            }
        }

        /// <summary>
        /// Checks that re-enabling the panel while the like contact stays held does not vote until the contact releases
        /// and a new press arrives.
        /// </summary>
        [Test]
        public void OnPreUpdate_ContinuousLikeHoldAcrossCancel_DoesNotVote()
        {
            PrivateMember.SetField(_panel, "_loaded", true);
            var buffer = new UiInputFrame.Buffer();
            var buttons = new InputControlState[UiInputSource.ButtonCount];
            var sensors = new InputControlState[UiInputSource.SensorCount];
            var like = (int)SensorArea.C;
            sensors[like].Update(true, true, false, 0.01f);
            DispatchPanel(buffer.Publish(9, 1, buttons, sensors, 0, 0));
            PrivateMember.SetField(_panel, "_vote", 0);
            ((IUiInputHandler)_panel).CancelInput();

            sensors[like].Update(true, false, false, 0.01f);
            DispatchPanel(buffer.Publish(10, 1, buttons, sensors, 0, 0));
            Assert.That(PrivateMember.GetField<int>(_panel, "_vote"), Is.EqualTo(0), "a held contact after reopening is not a new press");
            sensors[like].Update(false, false, true, 0.01f);
            DispatchPanel(buffer.Publish(11, 1, buttons, sensors, 0, 0));
            sensors[like].Update(true, true, false, 0.01f);
            DispatchPanel(buffer.Publish(12, 1, buttons, sensors, 0, 0));
            Assert.That(PrivateMember.GetField<int>(_panel, "_vote"), Is.EqualTo(1), "a real release and new press votes again");
        }

        /// <summary>Routes one synthetic frame through the panel's input contract.</summary>
        /// <param name="frame">The independent test publication.</param>
        private void DispatchPanel(in UiInputFrame frame)
        {
            var context = new UiInputContext(frame);
            ((IUiInputHandler)_panel).HandleInput(ref context);
        }

        /// <summary>Loads the font the labels of the panel are drawn with.</summary>
        /// <returns>The font asset.</returns>
        private static TMP_FontAsset LoadPanelFace()
        {
            var face = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(PanelFacePath);
            Assert.That(face, Is.Not.Null, PanelFacePath);
            return face!;
        }

        /// <summary>Gets the comment input of the panel.</summary>
        /// <returns>The input field.</returns>
        private TMP_InputField Input()
        {
            return PrivateMember.GetField<TMP_InputField>(_panel, "_commentInput");
        }

        /// <summary>Creates an online song served by a test endpoint.</summary>
        /// <returns>The online song.</returns>
        private OnlineSongDetail CreateSong()
        {
            var endpoint = new ApiEndpoint
            {
                Name = "Server",
                Url = new Uri("https://api.invalid/api/"),
                Username = "user",
                Password = "pass"
            };
            var context = MajEnv.Online.GetContext(endpoint);
            context.SetUserProfile(new UserProfile { Username = "player" });
            context.SetAuthentication(NetAuthMethodOption.QRCode);
            var detail = new MajnetSongDetail
            {
                Id = Guid.NewGuid().ToString(),
                Title = "Song",
                Hash = "aGFzaA==",
                Levels = new[] { "1" },
            };
            var cache = new OnlineChartCache(
                new ObjectStore(_temporary.Directory.CreateDirectory("Objects"), _temporary.Directory.CreateDirectory("Partials")),
                false);
            return new OnlineSongDetail(endpoint, detail, cache.CreateTransientRecord(endpoint, detail));
        }

        /// <summary>Creates the panel with every serialized view it touches, allowed to send feedback for <see cref="_song"/>.</summary>
        /// <returns>The panel.</returns>
        private SongFeedbackPanel CreatePanel()
        {
            var feedback = _objects.Add<SongFeedbackPanel>("Feedback");
            var panel = CreateRect("Panel", feedback.transform);
            var songResult = CreateRect("SongResult", feedback.transform);
            var scoreIndicators = CreateRect("ScoreIndicators", feedback.transform);
            var entry = CreateRect("Entry", feedback.transform);
            PrivateMember.SetField(feedback, "_panel", panel);
            PrivateMember.SetField(feedback, "_songResult", songResult);
            PrivateMember.SetField(feedback, "_scoreIndicators", scoreIndicators);
            PrivateMember.SetField(feedback, "_feedbackEntry", entry);
            PrivateMember.SetField(feedback, "_feedbackEntryLabel", _objects.Add<TextMeshProUGUI>("EntryLabel", entry.transform));
            PrivateMember.SetField(feedback, "_scoreCanvasGroup", songResult.AddComponent<CanvasGroup>());
            PrivateMember.SetField(feedback, "_scoreIndicatorsCanvasGroup", scoreIndicators.AddComponent<CanvasGroup>());
            PrivateMember.SetField(feedback, "_feedbackCanvasGroup", panel.AddComponent<CanvasGroup>());
            PrivateMember.SetField(feedback, "_likeButton", _objects.Add<Button>("Like", panel.transform));
            PrivateMember.SetField(feedback, "_dislikeButton", _objects.Add<Button>("Dislike", panel.transform));
            PrivateMember.SetField(feedback, "_likeOutline", CreateRect("LikeOutline", panel.transform));
            PrivateMember.SetField(feedback, "_dislikeOutline", CreateRect("DislikeOutline", panel.transform));
            PrivateMember.SetField(feedback, "_commentInput", CreateInputField(panel.transform));
            PrivateMember.SetField(feedback, "_clearButton", _objects.Add<Button>("Clear", panel.transform));
            PrivateMember.SetField(feedback, "_status", _objects.Add<TextMeshProUGUI>("Status", panel.transform));
            PrivateMember.SetField(feedback, "_backIcon", CreateRect("BackIcon", feedback.transform));
            PrivateMember.SetField(feedback, "_nextIcon", CreateRect("NextIcon", feedback.transform));
            PrivateMember.SetField(feedback, "_backLabel", _objects.Add<TextMeshProUGUI>("BackLabel", feedback.transform));
            PrivateMember.SetField(feedback, "_nextLabel", _objects.Add<TextMeshProUGUI>("NextLabel", feedback.transform));
            PrivateMember.SetField(feedback, "_song", _song);
            PrivateMember.SetField(feedback, "_canSend", true);
            return feedback;
        }

        /// <summary>Creates a game object with a rect transform.</summary>
        /// <param name="name">The game object name.</param>
        /// <param name="parent">The parent.</param>
        /// <returns>The game object.</returns>
        private GameObject CreateRect(string name, Transform parent)
        {
            var gameObject = _objects.Create(name, parent);
            gameObject.AddComponent<RectTransform>();
            return gameObject;
        }

        /// <summary>Creates a TextMeshPro input field with a viewport and a text component.</summary>
        /// <param name="parent">The parent.</param>
        /// <returns>The input field.</returns>
        private TMP_InputField CreateInputField(Transform parent)
        {
            var root = CreateRect("Comment", parent);
            root.SetActive(false);
            var viewport = CreateRect("Text Area", root.transform);
            viewport.AddComponent<RectMask2D>();
            var text = _objects.Add<TextMeshProUGUI>("Text", viewport.transform);
            var field = root.AddComponent<TMP_InputField>();
            field.textViewport = (RectTransform)viewport.transform;
            field.textComponent = text;
            root.SetActive(true);
            return field;
        }
    }
}
