using Cysharp.Threading.Tasks;
using MajdataNet.Client;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
using MajdataPlay.Tests.Game.GamePlay.PlayMode.Support;
using MajdataPlay.Tests.Game.Notes.PlayMode.Support;
using MajdataPlay.Tests.Game.Scenes.PlayMode.Support;
using MajSimai;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using System;
using System.Collections;
using System.Net.Http;
using TMPro;
using UnityEngine.TestTools;
using PlaybackSettings = MajdataNet.Client.Models.PlaybackSettings;

#nullable enable
namespace MajdataPlay.Tests.Game.Notes.PlayMode
{
    /// <summary>Drives a full three-note chart through gameplay, recording and the SDK's score transport.</summary>
    public sealed class PlaybackRecordingTests
    {
        /// <summary>A tap at 1 s, a one-second hold at 1.5 s and a break at 3 s.</summary>
        private const string Fumen = "(120){4},,1,2h[4:2],,,3b,,E";

        /// <summary>Checks that the same raw input retains both clocks while judgment follows the recorded mode.</summary>
        /// <param name="useTimestamp">Whether to judge from the physical click clock.</param>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Record_UsesBothClocksAndSubmitsTheWholePlay([Values] bool useTimestamp)
        {
            return UniTask.ToCoroutine(async () =>
            {
                var chart = await SimaiParser.ParseChartAsync("1", "Test", Fumen);
                await UniTask.SwitchToMainThread();
                using var rig = new GameplayRig(initializePools: false);
                rig.SystemSettings.Debug.InputTimestampJudge = useTimestamp;
                rig.SystemSettings.Debug.TapPoolCapacity = 4;
                rig.SystemSettings.Debug.HoldPoolCapacity = 2;
                rig.UserSettings.Display.TopInfo = TopInfoDisplayOption.None;
                await UniTask.NextFrame();
                rig.Counter.Clear();
                var label = rig.Objects.Create("Count");
                label.SetActive(false);
                var display = label.AddComponent<TextMeshProUGUI>();
                foreach (var kind in new[] { "critical", "perfect", "great", "good", "miss", "fast", "late" })
                {
                    PrivateMember.SetField(rig.Counter, "_" + kind + "CountDisplayer", display);
                }
                PrivateMember.Invoke(rig.Loader, "Start");
                rig.Loader.Clear();
                var settings = new PlaybackSettings { InputTimestampJudge = rig.SystemSettings.Debug.InputTimestampJudge };
                var recorder = new IORecorder(settings);
                await rig.Loader.LoadNotesIntoPoolAsync(chart, default, recorder);
                await rig.NoteManager.InitAsync();
                await UniTask.NextFrame();

                Drive(rig, recorder);
                Assert.That(rig.Counter.AllFinished, Is.True);
                Assert.That(rig.Counter.JudgeStats.TapCriticalCount, Is.EqualTo(useTimestamp ? 1 : 0));
                Assert.That(rig.Counter.JudgeStats.TapGreatCount, Is.EqualTo(useTimestamp ? 0 : 1));
                Assert.That(rig.Counter.JudgeStats.HoldCriticalCount, Is.EqualTo(1));
                Assert.That(rig.Counter.JudgeStats.BreakCriticalCount, Is.EqualTo(1));
                var playback = recorder.Finish()!;
                Assert.That(playback.Settings.PoolCapacities, Is.EqualTo(new[] { 4, 2, 0, 0 }));
                Assert.That(playback.Settings.SpawnLeads, Has.Length.EqualTo(1));
                var lead = playback.Settings.SpawnLeads![0];
                Assert.That(lead.Hs, Is.EqualTo(1f));
                Assert.That(lead.RingSec, Is.GreaterThan(0f));
                Assert.That(lead.TouchSec, Is.Null);
                Assert.That(lead.SlideSec, Is.Null);
                Assert.That(playback.Frames.Length, Is.EqualTo(65));
                Assert.That(playback.Frames[17].Time, Is.EqualTo(1.0625f));
                Assert.That(playback.Frames[17].Delta, Is.EqualTo(0.06f));
                Assert.That(playback.Records.Length, Is.EqualTo(6));
                Assert.That(playback.Records[0].FrameIndex, Is.EqualTo(17));
                Assert.That(playback.Records[0].PressTime, Is.EqualTo(1.0078125f).Within(0.000001f));
                Assert.That(playback.Records[2].PressTime, Is.Null);

                PrivateMember.Invoke(rig.Counter, "UpdateAccRate");
                var result = rig.Counter.GetPlayRecord(new GamePlayFakeSongDetail(), ChartLevel.Master);
                Assert.That(result.DXScore, Is.EqualTo(useTimestamp ? 9 : 7));
                var score = MaiScore.CreateFromResult(result, ChartLevel.Master);
                using var handler = new ScoreUploadStubHandler();
                using var http = new HttpClient(handler, false);
                using var client = new MajdataNetClient(new Uri("https://capture.invalid/api/"), http, http, http);
                var response = await client.Scores.SubmitAsync(chart.Sha256, score.ToOnlineScore(Guid.NewGuid(), playback));
                Assert.That(response.IsSuccess, Is.True);
                Assert.That(handler.Bodies.TryDequeue(out var body), Is.True);
                var record = JObject.Parse(body!)["playback_record"]!;
                Assert.That((bool)record["settings"]!["input_timestamp_judge"]!, Is.EqualTo(useTimestamp));
                Assert.That((float)record["records"]![0]!["press_time"]!, Is.EqualTo(playback.Records[0].PressTime));
                if (Environment.GetEnvironmentVariable("MAJ_EXPORT_PLAYBACK_FIXTURE") == "1")
                {
                    var input = new JObject { ["playback_record"] = record };
                    TestContext.WriteLine($"PLAYBACK_FUMEN {Fumen}");
                    TestContext.WriteLine($"PLAYBACK_INPUT {input.ToString(Formatting.None)}");
                }
            });
        }

        /// <summary>Applies a delayed press and two frame-timed contacts to the same input snapshot as the recorder.</summary>
        /// <param name="rig">The gameplay test scene.</param>
        /// <param name="recorder">The recorder that receives every frame, including empty ones.</param>
        private static void Drive(GameplayRig rig, IORecorder recorder)
        {
            var clicks = PrivateMember.GetField<InputClickFrame>(rig, "_clickFrame");
            for (var frame = 0; frame <= 64; frame++)
            {
                if (frame == 17 || frame == 18)
                {
                    var down = frame == 17;
                    var stamp = (long)Math.Round(11.0078125 * InputClock.Frequency);
                    rig.SetButton(ButtonZone.A1, down ? SwitchStatus.Off : SwitchStatus.On, down ? SwitchStatus.On : SwitchStatus.Off, stamp);
                }
                if (frame == 24 || frame == 40 || frame == 48 || frame == 49)
                {
                    var down = frame == 24 || frame == 48;
                    var area = frame < 48 ? SensorArea.A2 : SensorArea.A3;
                    rig.SetSensor(area, down ? SwitchStatus.Off : SwitchStatus.On, down ? SwitchStatus.On : SwitchStatus.Off);
                }
                var seconds = frame / 16f;
                NoteTestEnvironment.SetDeltaTime(frame % 2 == 0 ? 0.065f : 0.06f);
                rig.Step(seconds, (long)Math.Round((10d + seconds) * InputClock.Frequency));
                recorder.Record(InputManager.ButtonStatusInThisFrame, InputManager.SensorStatusInThisFrame,
                    clicks.AsReadOnly(), rig.Controller, MajTimeline.DeltaTime);
            }
        }
    }
}
