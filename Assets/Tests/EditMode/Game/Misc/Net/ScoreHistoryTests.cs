using Cysharp.Threading.Tasks;
using MajdataNet.Client.Models;
using MajdataPlay.Net;
using MajdataPlay.Tests.Game.Misc.Support;
using NUnit.Framework;
using System;
using System.Collections;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Net
{
    /// <summary>Exercises score selection and replay reads through the SDK with synthetic HTTP responses.</summary>
    public class ScoreHistoryTests
    {
        /// <summary>The individual play chosen by the caller.</summary>
        private const string PlayId = "65f0c0ffee00000000000001";

        /// <summary>The best score to which this play contributed.</summary>
        private const string BestId = "65f0c0ffee00000000000002";

        /// <summary>Two simultaneous transitions following a press in the lead-in.</summary>
        private const string Recording = @"{
            ""play_record_id"":""65f0c0ffee00000000000001"",
            ""records"":[
                {""version"":1,""inputId"":16,""state"":1,""timestampMs"":-123},
                {""version"":1,""inputId"":139,""state"":1,""timestampMs"":0},
                {""version"":1,""inputId"":16,""state"":0,""timestampMs"":0}
            ]
        }";

        /// <summary>Intercepts requests without contacting a live account or score service.</summary>
        private StubHttpScope _http = null!;

        /// <summary>The session serving the selected plays.</summary>
        private ApiEndpointContext _context = null!;

        /// <summary>Starts an isolated session with a non-root API prefix.</summary>
        [SetUp]
        public void SetUp()
        {
            _http = new StubHttpScope();
            _context = MajEnv.Online.GetContext(new ApiEndpoint
            {
                Name = "History",
                Url = new Uri("https://history.invalid/api3/api/")
            });
        }

        /// <summary>Restores the game's HTTP clients and sessions.</summary>
        [TearDown]
        public void TearDown()
        {
            _http.Dispose();
        }

        /// <summary>Checks recent play IDs, missing availability flags and the original order of equal timestamps.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator RecentPlay_ReadsOnlyTheSelectedRecording()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.OK, @"[
                    {""id"":""65f0c0ffee00000000000001"",""hasRecord"":true,""chartId"":""11111111-2222-3333-4444-555555555555""},
                    {""id"":""65f0c0ffee00000000000003"",""chartId"":""11111111-2222-3333-4444-555555555555""}
                ]");
                var scores = _context.Scores;
                var recent = await scores.GetRecentAsync("player");
                Assert.That(recent, Has.Length.EqualTo(2));
                Assert.That(recent![0].Id, Is.EqualTo(PlayId));
                Assert.That(await scores.GetRecordAsync(recent[1]), Is.Null);
                Assert.That(_http.Requests, Has.Length.EqualTo(1));
                Assert.That(_http.Requests[0].Uri.PathAndQuery, Is.EqualTo("/api3/api/account/recent?username=player"));

                _http.RespondWith(HttpStatusCode.OK, Recording);
                var record = await scores.GetRecordAsync(recent[0]);

                Assert.That(_http.Requests, Has.Length.EqualTo(2));
                var request = _http.Requests[1];
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
                Assert.That(request.Uri.AbsoluteUri, Is.EqualTo($"https://history.invalid/api3/api/maiscore/{PlayId}/record"));
                Assert.That(record!.PlayRecordId, Is.EqualTo(PlayId));
                Assert.That(record.RecordSize, Is.EqualTo(6));
                Assert.That(record.Records, Has.Length.EqualTo(3));
                Assert.That(record.Records[0].TimestampMs, Is.EqualTo(-123));
                Assert.That(record.Records[0].TimestampTicks, Is.Null);
                Assert.That(record.Records[1].InputId, Is.EqualTo(139));
                Assert.That(record.Records[2].InputId, Is.EqualTo(16));
                Assert.That(record.Records[2].State, Is.Zero);
            });
        }

        /// <summary>Checks that a best never silently chooses a play and legacy replay fields remain lossless.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator BestScore_UsesTheSelectedModificationAndPreservesLegacyTicks()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.OK, @"{
                    ""id"":""65f0c0ffee00000000000002"",""hasRecord"":true,
                    ""modifications"":[
                        {""play_record_id"":""65f0c0ffee00000000000003"",""type"":1},
                        {""play_record_id"":""65f0c0ffee00000000000001"",""type"":2,""hasRecord"":true}
                    ]
                }");
                var scores = _context.Scores;
                var best = await scores.GetDetailsAsync(BestId);
                Assert.That(best!.Modifications, Has.Length.EqualTo(2));
                Assert.That(await scores.GetRecordAsync(best), Is.Null, "A best ID is never a play ID, even with a stray flag.");
                Assert.That(await scores.GetRecordAsync(best.Modifications![0]), Is.Null);
                Assert.That(_http.Requests, Has.Length.EqualTo(1));
                Assert.That(_http.Requests[0].Uri.AbsolutePath, Is.EqualTo($"/api3/api/maiscore/by-id/{BestId}"));

                _http.Responder = _ =>
                {
                    var response = StubHttpScope.Respond(HttpStatusCode.OK, @"{
                        ""play_record_id"":""65f0c0ffee00000000000001"",
                        ""records"":[{""version"":255,""inputId"":128,""state"":254,""timestampTicks"":-9007199254740993}]
                    }");
                    response.Headers.Add("X-Record-Size", "11");
                    return response;
                };
                var record = await scores.GetRecordAsync(best.Modifications[1]);

                Assert.That(_http.Requests, Has.Length.EqualTo(2));
                Assert.That(_http.Requests[1].Uri.AbsolutePath, Is.EqualTo($"/api3/api/maiscore/{PlayId}/record"));
                Assert.That(record!.RecordSize, Is.EqualTo(11));
                var input = record.Records[0];
                Assert.That(input.Version, Is.EqualTo(255));
                Assert.That(input.State, Is.EqualTo(254));
                Assert.That(input.TimestampTicks, Is.EqualTo(-9007199254740993L));
                Assert.That(input.TimestampMs, Is.Null);
            });
        }

        /// <summary>Checks optional judgment fields and a recording that disappears after the details read.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PlayDetails_KeepJudgmentsWhenTheRecordingExpires()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var scores = _context.Scores;
                _http.RespondWith(HttpStatusCode.OK, @"{""id"":""65f0c0ffee00000000000001""}");
                var older = await scores.GetDetailsAsync(PlayId);
                Assert.That(older!.JudgeStyle, Is.Null);
                Assert.That(older.Detail, Is.Null);
                Assert.That(await scores.GetRecordAsync(older), Is.Null);

                _http.RespondWith(HttpStatusCode.OK, @"{
                    ""id"":""65f0c0ffee00000000000001"",""hasRecord"":true,
                    ""judge_style"":3,""detail"":{""tap"":{""fastPerfect2nd"":7,""tooFast"":2}}
                }");
                var play = await scores.GetDetailsAsync(PlayId);
                Assert.That(play!.JudgeStyle, Is.EqualTo(JudgeStyle.Gori));
                Assert.That(play.Detail!.Tap.FastPerfect2nd, Is.EqualTo(7));
                Assert.That(play.Detail.Tap.TooFast, Is.EqualTo(2));

                _http.RespondWith(HttpStatusCode.OK, Recording);
                Assert.That(await scores.GetRecordAsync(play), Is.Not.Null);
                _http.RespondWith(HttpStatusCode.NotFound);
                Assert.That(await scores.GetRecordAsync(play), Is.Null);
                Assert.That(_http.Requests, Has.Length.EqualTo(4));
                Assert.That(_http.Requests[3].Uri, Is.EqualTo(_http.Requests[2].Uri));
            });
        }

        /// <summary>Checks that a reply for a different play is never returned, and a failed read is not cached.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetRecordAsync_RejectsMismatchedPlayIds()
        {
            return UniTask.ToCoroutine(async () =>
            {
                _http.RespondWith(HttpStatusCode.OK, Recording.Replace(PlayId, BestId));
                Assert.That(await _context.Scores.GetRecordAsync(PlayId), Is.Null);
                foreach (var request in _http.Requests)
                {
                    Assert.That(request.Uri.AbsolutePath, Is.EqualTo($"/api3/api/maiscore/{PlayId}/record"));
                }

                _http.RespondWith(HttpStatusCode.OK, Recording);
                var record = await _context.Scores.GetRecordAsync(PlayId);
                Assert.That(record!.PlayRecordId, Is.EqualTo(PlayId));
            });
        }

        /// <summary>Checks that invalid IDs and cancellation cannot cause a request or retry on another channel.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetRecordAsync_RespectsValidationAndForegroundCancellation()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var scores = _context.Scores;
                await AssertThrowsAsync<ArgumentException>(scores.GetRecordAsync("invalid"));
                await AssertThrowsAsync<OperationCanceledException>(scores.GetRecordAsync(PlayId, new CancellationToken(true)));
                Assert.That(_http.Requests, Is.Empty);

                _http.Responder = _ =>
                {
                    _context.CancelForegroundRequests();
                    return StubHttpScope.Respond(HttpStatusCode.OK, Recording);
                };
                await AssertThrowsAsync<OperationCanceledException>(scores.GetRecordAsync(PlayId));
                Assert.That(_http.Requests, Has.Length.EqualTo(1));
            });
        }

        /// <summary>Checks a failed lookup without blocking Unity's synchronization context.</summary>
        /// <typeparam name="TException">The expected failure type.</typeparam>
        /// <param name="lookup">The pending recording request.</param>
        /// <returns>A task that completes when the expected exception is observed.</returns>
        private static async UniTask AssertThrowsAsync<TException>(ValueTask<PlayRecord?> lookup) where TException : Exception
        {
            try
            {
                await lookup;
            }
            catch (TException)
            {
                return;
            }
            Assert.Fail($"Expected {typeof(TException).Name}.");
        }
    }
}
