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

        /// <summary>A mapped lead-in click followed by two simultaneous state changes.</summary>
        private const string Recording = @"{
            ""play_record_id"":""65f0c0ffee00000000000001"",
            ""playback_record"":{
                ""version"":1,
                ""settings"":{
                    ""audio_offset_sec"":0.017828422,""display_offset_sec"":0,""judge_offset_sec"":0,
                    ""touch_panel_offset_sec"":0,""input_timestamp_judge"":true,""judge_mode"":""modern"",
                    ""mirror"":""off"",""rotation"":0,""slide_skipping"":true,
                    ""subdivide_slide_judge_grade"":false,""button_ring_for_touch"":false
                },
                ""frames"":[{""time"":-0.123,""delta"":0.016},{""time"":0,""delta"":0.123}],
                ""records"":[
                    {""frame_index"":0,""input_id"":16,""state"":1,""press_time"":-0.1234567},
                    {""frame_index"":1,""input_id"":135,""state"":2},
                    {""frame_index"":1,""input_id"":16,""state"":0}
                ]
            }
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
                var play = record.PlaybackRecord;
                Assert.That(play.Version, Is.EqualTo(1));
                Assert.That(play.Settings.AudioOffsetSec, Is.EqualTo(0.017828422f));
                Assert.That(play.Frames, Has.Length.EqualTo(2));
                Assert.That(play.Frames[0].Time, Is.EqualTo(-0.123f));
                Assert.That(play.Records, Has.Length.EqualTo(3));
                Assert.That(play.Records[0].PressTime, Is.EqualTo(-0.1234567f));
                Assert.That(play.Records[1].InputId, Is.EqualTo(135));
                Assert.That(play.Records[1].State, Is.EqualTo(2));
                Assert.That(play.Records[1].PressTime, Is.Null);
                Assert.That(play.Records[2].InputId, Is.EqualTo(16));
                Assert.That(play.Records[2].State, Is.Zero);
            });
        }

        /// <summary>Checks that a best never silently chooses a play and the selected recording keeps its clocks.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator BestScore_UsesTheSelectedModificationAndPreservesClocks()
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

                _http.RespondWith(HttpStatusCode.OK, Recording);
                var record = await scores.GetRecordAsync(best.Modifications[1]);

                Assert.That(_http.Requests, Has.Length.EqualTo(2));
                Assert.That(_http.Requests[1].Uri.AbsolutePath, Is.EqualTo($"/api3/api/maiscore/{PlayId}/record"));
                var play = record!.PlaybackRecord;
                var input = play.Records[0];
                Assert.That(input.PressTime, Is.EqualTo(-0.1234567f));
                Assert.That(play.Frames[input.FrameIndex].Time, Is.EqualTo(-0.123f));
                Assert.That(play.Frames[input.FrameIndex].Delta, Is.EqualTo(0.016f));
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
