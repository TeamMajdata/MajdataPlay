using System;
using System.IO;
using System.Linq;
using MajdataNet.Client.Models;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.GamePlay.PlayMode.Support;
using MajdataPlay.Tests.Game.Notes.PlayMode.Support;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

#nullable enable
namespace MajdataPlay.Tests.Game.GamePlay.Manager
{
    /// <summary>
    /// Checks how <see cref="IORecorder"/> turns input frames into ordered state changes, using the production clock
    /// mapping but neither the gameplay scene nor the static input state.
    /// </summary>
    public class IORecorderTests
    {
        /// <summary>The input number of the first button.</summary>
        private const byte FirstButton = 128;

        /// <summary>The input-clock time of gameplay clock zero in seconds, which keeps lead-in timestamps positive.</summary>
        private const double ClockZeroSeconds = 1000;

        /// <summary>The time in seconds during which input can arrive after the gameplay clock sample of its frame.</summary>
        private const double InputCutoffSeconds = 0.005;

        /// <summary>A frame delta independent of how much the music clock advances.</summary>
        private const float FrameDelta = 0.0170123f;

        /// <summary>The recorder under test.</summary>
        private IORecorder _recorder = null!;

        /// <summary>The gameplay clock of the simulated frames.</summary>
        private FakeNoteController _clock = null!;

        /// <summary>The presses delivered with the next frame.</summary>
        private InputClickFrame _clicks = null!;

        /// <summary>The button states of the next frame.</summary>
        private SwitchStatus[] _buttons = null!;

        /// <summary>The sensor states of the next frame.</summary>
        private SwitchStatus[] _sensors = null!;

        /// <summary>Creates a recorder with every input released.</summary>
        [SetUp]
        public void SetUp()
        {
            _recorder = new IORecorder(new PlaybackSettings());
            _clock = new FakeNoteController();
            _clicks = new InputClickFrame();
            _buttons = new SwitchStatus[12];
            _sensors = new SwitchStatus[33];
        }

        /// <summary>Checks that only an online song played outside practice without score-blocking mods is recorded.</summary>
        [Test]
        public void CanRecord_AcceptsOnlyRegularOnlinePlays()
        {
            using var temporary = new TemporaryDirectory();
            using var online = CreateOnlineSong(temporary);
            var local = new GamePlayFakeSongDetail();

            var mods = new GameModInfo(new ModOptions(), new GameOptions());
            Assert.That(IORecorder.CanRecord(online, false, mods), Is.True, "Online");
            Assert.That(IORecorder.CanRecord(online, false, mods with { SlideNoHead = true }), Is.True, "Harmless mod");
            Assert.That(IORecorder.CanRecord(local, false, mods), Is.False, "Local");
            Assert.That(IORecorder.CanRecord(online, true, mods), Is.False, "Practice");
            Assert.That(IORecorder.CanRecord(online, false, mods with { PlaybackSpeed = 1.5f }), Is.False, "Speed");
            Assert.That(IORecorder.CanRecord(online, false, mods with { AutoPlay = AutoplayModeOption.Enable }), Is.False, "Autoplay");
            Assert.That(IORecorder.CanRecord(online, false, mods with { JudgeStyle = JudgeStyleOption.GACHI }), Is.False, "Judge style");
            Assert.That(IORecorder.CanRecord(online, false, mods with { AllBreak = true }), Is.False, "All break");
            Assert.That(IORecorder.CanRecord(online, false, mods with { AllEx = true }), Is.False, "All EX");
            Assert.That(IORecorder.CanRecord(online, false, mods with { AllTouch = true }), Is.False, "All touch");
        }

        /// <summary>Captures physical sensors and gameplay buttons, excluding all four function buttons.</summary>
        [Test]
        public void Record_GameplayZonesExcludeFunctionKeys()
        {
            Array.Fill(_buttons, SwitchStatus.On);
            Array.Fill(_sensors, SwitchStatus.On);
            Step(1f);

            var records = Finish().Records;
            Assert.That(records.Select(x => (int)x.InputId), Is.EqualTo(Enumerable.Range(128, 8).Concat(Enumerable.Range(0, 33))));
            Assert.That(records.All(x => x.State == 2 && x.FrameIndex == 0 && x.PressTime == null), Is.True);
        }

        /// <summary>Checks that the music and hold clocks survive sub-millisecond, negative and repeated idle frames.</summary>
        [Test]
        public void Record_IncludesEveryFrameAndIndependentHoldDelta()
        {
            Step(-0.0000991f);
            Step(-0.0000991f);
            Step(0);
            _clock.ThisFrameSec = 0.000245f;
            _recorder.Record(_buttons, _sensors, _clicks.AsReadOnly(), _clock, 0);

            var play = Finish();
            Assert.That(play.Version, Is.EqualTo(1));
            Assert.That(play.Frames.Select(x => x.Time), Is.EqualTo(new[] { -0.0000991f, -0.0000991f, 0f, 0.000245f }));
            Assert.That(play.Frames.Select(x => x.Delta), Is.EqualTo(new[] { FrameDelta, FrameDelta, FrameDelta, 0f }));
            Assert.That(play.Records, Is.Empty);
            Assert.That(play.Settings.RandomMaps, Is.Null);
        }

        /// <summary>Clicks keep physical mappings and processing frames even when judgment uses only the latter.</summary>
        /// <param name="useTimestamp">Whether the game judges from the mapped timestamp.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void Record_MappedClicksKeepFrameAndUnroundedTime(bool useTimestamp)
        {
            _recorder = new IORecorder(new PlaybackSettings { InputTimestampJudge = useTimestamp });
            Step(1f);
            Step(1.02f);
            _buttons[(int)ButtonZone.A8] = SwitchStatus.On;
            _sensors[(int)SensorArea.E8] = SwitchStatus.On;
            var buttonTick = ClockTicks(1.0254321);
            var sensorTick = ClockTicks(1.0158762);
            _clicks.GetButtonBuffer((int)ButtonZone.A8).Add(buttonTick);
            _clicks.GetSensorBuffer((int)SensorArea.E8).Add(sensorTick);
            Step(1.04f);

            Assert.That(_clock.TryGetMusicTimeAt(buttonTick, out var buttonTime), Is.True);
            Assert.That(_clock.TryGetMusicTimeAt(sensorTick, out var sensorTime), Is.True);
            var play = Finish();
            Assert.That(play.Settings.InputTimestampJudge, Is.EqualTo(useTimestamp));
            Assert.That(play.Frames[2].Time, Is.EqualTo(1.04f));
            AssertRecords((2, 135, 1, buttonTime), (2, 32, 1, sensorTime));
        }

        /// <summary>State-only holds are not clicks and are written once even across silent updates.</summary>
        [Test]
        public void Record_HeldAtTheStartDoesNotInventAPress()
        {
            _buttons[2] = SwitchStatus.On;
            Step(1f);
            Step(1.01f);
            _buttons[2] = SwitchStatus.Off;
            Step(1.02f);
            Step(1.03f);
            AssertRecords((0, FirstButton + 2, 2, null), (2, FirstButton + 2, 0, null));
        }

        /// <summary>Clicks are neither moved to earlier frames nor clamped to the last state change of their zone.</summary>
        [Test]
        public void Record_LatePressRetainsAnEarlierMappedTime()
        {
            _sensors[4] = SwitchStatus.On;
            Step(1f);
            _sensors[4] = SwitchStatus.Off;
            Step(1.02f);
            _sensors[4] = SwitchStatus.On;
            var tick = ClockTicks(1.01);
            _clicks.GetSensorBuffer(4).Add(tick);
            Step(1.04f);
            Assert.That(_clock.TryGetMusicTimeAt(tick, out var mapped), Is.True);

            AssertRecords((0, 4, 2, null), (1, 4, 0, null), (2, 4, 1, mapped));
        }

        /// <summary>Several contacts on one held input retain queue order without adding releases.</summary>
        [Test]
        public void Record_SeveralClicksWhileHeldRemainInQueueOrder()
        {
            _buttons[0] = SwitchStatus.On;
            Step(1f);
            Step(1.02f);
            var newer = ClockTicks(1.035);
            var older = ClockTicks(1.025);
            _clicks.GetButtonBuffer(0).AddRange(new[] { newer, older, 0 });
            Step(1.04f);
            Assert.That(_clock.TryGetMusicTimeAt(newer, out var first), Is.True);
            Assert.That(_clock.TryGetMusicTimeAt(older, out var second), Is.True);

            AssertRecords((0, FirstButton, 2, null), (2, FirstButton, 1, first), (2, FirstButton, 1, second),
                (2, FirstButton, 1, null));
        }

        /// <summary>Captures a press and release on the same frame, even after the clock sample but before cutoff.</summary>
        [Test]
        public void Record_ClickAfterFrameSampleAndReleasedInThisFrame()
        {
            Step(-0.04f);
            Step(-0.02f);
            var tick = ClockTicks(0.003);
            _clicks.GetSensorBuffer(9).Add(tick);
            Step(0f);
            Assert.That(_clock.TryGetMusicTimeAt(tick, out var mapped), Is.True);
            Assert.That(mapped, Is.GreaterThan(0f));

            AssertRecords((2, 9, 1, mapped), (2, 9, 0, null));
        }

        /// <summary>Missing, old and post-cutoff timestamps are explicitly unmapped.</summary>
        /// <param name="clickSeconds">The gameplay time of the press, or zero for an undated press.</param>
        [TestCase(0)]
        [TestCase(0.9)]
        [TestCase(1.1)]
        public void Record_UnmappedClickHasNoPressTime(double clickSeconds)
        {
            Step(1f);
            Step(1.02f);
            _buttons[0] = SwitchStatus.On;
            _clicks.GetButtonBuffer(0).Add(clickSeconds == 0 ? 0 : ClockTicks(clickSeconds));
            Step(1.04f);
            AssertRecords((2, FirstButton, 1, null));
        }

        /// <summary>Checks that negative press times retain the full mapped single-precision value.</summary>
        [Test]
        public void Record_LeadInHasNegativePressTimes()
        {
            Step(-2.5f);
            Step(-2.48f);
            _buttons[0] = SwitchStatus.On;
            var tick = ClockTicks(-2.470264);
            _clicks.GetButtonBuffer(0).Add(tick);
            Step(-2.46f);
            Assert.That(_clock.TryGetMusicTimeAt(tick, out var mapped), Is.True);
            Assert.That(mapped, Is.LessThan(-2.47f));
            _buttons[0] = SwitchStatus.Off;
            Step(0.25f);
            AssertRecords((2, FirstButton, 1, mapped), (3, FirstButton, 0, null));
        }

        /// <summary>Checks the inclusive clock limits.</summary>
        [Test]
        public void Record_ClockLimitsAreInclusive()
        {
            StepWithoutMapping(-PlaybackRecord.MaxSeconds);
            StepWithoutMapping(PlaybackRecord.MaxSeconds);
            Assert.That(Finish().Frames, Has.Length.EqualTo(2));
        }

        /// <summary>An invalid clock discards the recording regardless of whether the frame carries events.</summary>
        /// <param name="seconds">The second frame's music time.</param>
        [TestCase(-1f)]
        [TestCase(86401f)]
        [TestCase(-86401f)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(float.NaN)]
        public void Record_InvalidClockDiscardsTheRecording(float seconds)
        {
            var warnings = CountWarnings(() =>
            {
                Step(1f);
                StepWithoutMapping(seconds);
                _sensors[0] = SwitchStatus.On;
                Step(2f);
                Assert.That(_recorder.Finish(), Is.Null);
                Assert.That(_recorder.Finish(), Is.Null);
            });
            Assert.That(warnings, Is.EqualTo(1));
        }

        /// <summary>Checks that an invalid hold delta is not silently replaced by an estimated value.</summary>
        /// <param name="delta">The elapsed time of the invalid update.</param>
        [TestCase(-0.01f)]
        [TestCase(86401f)]
        [TestCase(float.NaN)]
        public void Record_InvalidDeltaDiscardsTheRecording(float delta)
        {
            Step(0f);
            _recorder.Record(_buttons, _sensors, _clicks.AsReadOnly(), _clock, delta);
            Assert.That(_recorder.Finish(), Is.Null);
        }

        /// <summary>A malformed snapshot does not attach an incomplete recording to a valid score.</summary>
        [Test]
        public void Record_InvalidSettingsAndMissingZonesDiscardTheRecording()
        {
            var recorder = new IORecorder(new PlaybackSettings { JudgeOffsetSec = float.NaN });
            recorder.Record(_buttons, _sensors, _clicks.AsReadOnly(), _clock, 0);
            Assert.That(recorder.Finish(), Is.Null);
            Step(0f);
            _recorder.Record(_buttons, Array.Empty<SwitchStatus>(), _clicks.AsReadOnly(), _clock, 0);
            Assert.That(_recorder.Finish(), Is.Null);
        }

        /// <summary>Checks sparse timing entries, shared HS values and nonstandard pool limits.</summary>
        [Test]
        public void RecordSpawnLead_CombinesOnlyTheCategoriesInUse()
        {
            _recorder.RecordPools(false, new DebugOptions { TapPoolCapacity = 4, HoldPoolCapacity = 1 });
            _recorder.RecordSpawnLead(1, ring: 0.5f);
            _recorder.RecordSpawnLead(0, ring: float.PositiveInfinity);
            _recorder.RecordSpawnLead(-1, touch: float.PositiveInfinity);
            _recorder.RecordSpawnLead(1, touch: 0.75f);
            _recorder.RecordSpawnLead(1, ring: 0.5f, slide: -0.25f);
            Step(0f);
            var settings = Finish().Settings;
            Assert.That(settings.UnfoldSlides, Is.True);
            Assert.That(settings.PoolCapacities, Is.EqualTo(new[] { 4, 1, 64, 64 }));
            Assert.That(settings.SpawnLeads, Has.Length.EqualTo(2));
            var shared = settings.SpawnLeads!.Single(x => x.Hs == 1);
            Assert.That(shared.RingSec, Is.EqualTo(0.5f));
            Assert.That(shared.TouchSec, Is.EqualTo(0.75f));
            Assert.That(shared.SlideSec, Is.EqualTo(-0.25f));
            var reverse = settings.SpawnLeads!.Single(x => x.Hs == -1);
            Assert.That(reverse.RingSec, Is.Null);
            Assert.That(reverse.TouchSec, Is.Zero);
            Assert.That(reverse.SlideSec, Is.Null);
        }

        /// <summary>Invalid load-time settings must never prevent sending the score itself.</summary>
        [Test]
        public void RecordSpawnLead_InvalidValuesDiscardThePlayback()
        {
            _recorder.RecordSpawnLead(1, ring: float.NaN);
            Step(0f);
            Assert.That(_recorder.Finish(), Is.Null);
            var recorder = new IORecorder(new PlaybackSettings());
            recorder.RecordPools(true, new DebugOptions { TouchPoolCapacity = PlaybackRecord.MaxPoolCapacity + 1 });
            recorder.Record(_buttons, _sensors, _clicks.AsReadOnly(), _clock, 0);
            Assert.That(recorder.Finish(), Is.Null);
        }

        /// <summary>Snapshots the actual sensor permutations at the point where each one takes effect.</summary>
        [Test]
        public void RecordRandomMap_CopiesMappingsFromTheLoader()
        {
            var areas = Enumerable.Range(0, 33).ToDictionary(i => (SensorArea)i, i => (SensorArea)i);
            _recorder.RecordRandomMap(0, areas);
            areas[SensorArea.A2] = SensorArea.A1;
            areas[SensorArea.A1] = SensorArea.A2;
            _recorder.RecordRandomMap(7, areas);
            Step(1f);
            var maps = Finish().Settings.RandomMaps!;
            Assert.That(maps.Select(x => x.PointIndex), Is.EqualTo(new[] { 0, 7 }));
            Assert.That(maps[0].Areas, Is.EqualTo(Enumerable.Range(0, 33)));
            Assert.That(maps[1].Areas, Is.EqualTo(new[] { 1, 0 }.Concat(Enumerable.Range(2, 31))));
        }

        /// <summary>Input and frame limits permit the last entry and reject the entire play on overflow.</summary>
        /// <param name="frames">Whether to exercise the frame limit instead of the input limit.</param>
        /// <param name="overflow">Whether to attempt one event or frame beyond the limit.</param>
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void Record_LimitsApplyToWholeRecording(bool frames, bool overflow)
        {
            if (frames)
            {
                for (var i = 0; i < PlaybackRecord.MaxFrames; i++)
                {
                    StepWithoutMapping(0);
                }
            }
            else
            {
                _sensors[0] = SwitchStatus.On;
                for (var i = 0; i < PlaybackRecord.MaxRecords; i++)
                {
                    _clicks.GetSensorBuffer(0).Add(0);
                }
                Step(0);
            }

            if (overflow)
            {
                _sensors[0] = SwitchStatus.Off;
                Step(1);
                Assert.That(_recorder.Finish(), Is.Null);
            }
            else
            {
                var result = Finish();
                Assert.That(result.Frames.Length, Is.EqualTo(frames ? PlaybackRecord.MaxFrames : 1));
                Assert.That(result.Records.Length, Is.EqualTo(frames ? 0 : PlaybackRecord.MaxRecords));
            }
        }

        /// <summary>No judgment frames means no playback, even if a late update arrives after the first finish.</summary>
        [Test]
        public void Finish_WithoutAFrameReturnsNoPlayback()
        {
            Assert.That(_recorder.Finish(), Is.Null);
            Step(1f);
            Assert.That(_recorder.Finish(), Is.Null);
        }

        /// <summary>Finishing twice returns the same snapshot. Later input cannot modify the snapshot.</summary>
        [Test]
        public void Finish_IsIdempotentAndIgnoresLaterInput()
        {
            _sensors[0] = SwitchStatus.On;
            Step(1f);
            var first = Finish();
            _sensors[0] = SwitchStatus.Off;
            _buttons[0] = SwitchStatus.On;
            Step(1.02f);
            var second = Finish();
            Assert.That(second, Is.SameAs(first));
            Assert.That(second.Frames.Length, Is.EqualTo(1));
            AssertRecords((0, 0, 2, null));
        }

        /// <summary>Every randomly generated frame can be replayed with the same held bits and click counts.</summary>
        [Test]
        public void Record_RandomInputPreservesThePublishedStateOfEachFrame()
        {
            const int frames = 2000;
            var random = new System.Random(20261225);
            var expected = new (bool Held, int Clicks)[frames, InputClickFrame.SensorCount];
            for (var frame = 0; frame < frames; frame++)
            {
                var seconds = -1 + frame * 0.01;
                for (var i = 0; i < _sensors.Length; i++)
                {
                    _sensors[i] = random.Next(4) == 0 ? SwitchStatus.On : SwitchStatus.Off;
                    var clicks = _clicks.GetSensorBuffer(i);
                    for (var count = random.Next(8) - 5; count > 0; count--)
                    {
                        clicks.Add(ClockTicks(seconds - random.NextDouble() * 0.025));
                    }
                    expected[frame, i] = (_sensors[i] == SwitchStatus.On, clicks.Count);
                }
                Step((float)seconds);
            }

            var records = Finish().Records;
            var index = 0;
            var held = new bool[_sensors.Length];
            var counts = new int[_sensors.Length];
            for (var frame = 0; frame < frames; frame++)
            {
                Array.Clear(counts, 0, counts.Length);
                while (index < records.Length && records[index].FrameIndex == frame)
                {
                    var input = records[index++];
                    held[input.InputId] = input.State != 0;
                    if (input.State == 1)
                    {
                        counts[input.InputId]++;
                    }
                }
                for (var i = 0; i < _sensors.Length; i++)
                {
                    if (expected[frame, i] != (held[i], counts[i]))
                    {
                        Assert.Fail($"Held state or click count changed for sensor {i} at frame {frame}.");
                    }
                }
            }
            Assert.That(index, Is.EqualTo(records.Length));
        }

        /// <summary>Checks that recording does not allocate while the initial capacity suffices.</summary>
        [Test]
        public void Record_DoesNotAllocate()
        {
            var frame = 0;
            TestDelegate play = () =>
            {
                for (var i = 0; i < 128; i++)
                {
                    frame++;
                    var status = frame % 2 == 0 ? SwitchStatus.On : SwitchStatus.Off;
                    _buttons[0] = status;
                    _sensors[0] = status;
                    _clicks.GetSensorBuffer(0).Add(ClockTicks(frame * 0.01 - 0.005));
                    Step(frame * 0.01f);
                }
            };
            play();

            Assert.That(play, Is.Not.AllocatingGCMemory());
        }

        /// <summary>Creates an online song that is never downloaded.</summary>
        /// <param name="temporary">The storage of the song's cache.</param>
        /// <returns>The online song.</returns>
        private static OnlineSongDetail CreateOnlineSong(TemporaryDirectory temporary)
        {
            var endpoint = new ApiEndpoint { Name = "Server", Url = new Uri("https://api.invalid/api/") };
            var detail = new MajnetSongDetail { Id = Guid.NewGuid().ToString(), Hash = "hash" };
            var store = new ObjectStore(temporary.Directory.CreateDirectory("Objects"), temporary.Directory.CreateDirectory("Partials"));
            var cache = new OnlineChartCache(store, false);
            return new OnlineSongDetail(endpoint, detail, cache.CreateTransientRecord(endpoint, detail));
        }

        /// <summary>Converts a gameplay time into the input-clock timestamp used by the simulated frames.</summary>
        /// <param name="seconds">The gameplay time in seconds.</param>
        /// <returns>The input-clock timestamp.</returns>
        private static long ClockTicks(double seconds)
        {
            return (long)((ClockZeroSeconds + seconds) * InputClock.Frequency);
        }

        /// <summary>Records the prepared input in a frame whose clock sample can map presses.</summary>
        /// <param name="seconds">The gameplay time of the frame.</param>
        private void Step(float seconds)
        {
            _clock.SetFrameTime(seconds, ClockTicks(seconds), ClockTicks(seconds + InputCutoffSeconds));
            RecordFrame();
        }

        /// <summary>Records the prepared input in a frame whose time has no matching input-clock sample.</summary>
        /// <param name="seconds">The gameplay time of the frame.</param>
        private void StepWithoutMapping(float seconds)
        {
            _clock.ThisFrameSec = seconds;
            RecordFrame();
        }

        /// <summary>Passes the prepared input to the recorder and clears the clicks for the next frame.</summary>
        private void RecordFrame()
        {
            _recorder.Record(_buttons, _sensors, _clicks.AsReadOnly(), _clock, FrameDelta);
            _clicks.Clear();
        }

        /// <summary>Finishes a recording that should be complete.</summary>
        /// <returns>The recording.</returns>
        private PlaybackRecord Finish()
        {
            var result = _recorder.Finish();
            Assert.That(result, Is.Not.Null, "The recording is incomplete");
            return result!;
        }

        /// <summary>Checks both clocks, the physical zones and all state codes in processing order.</summary>
        /// <param name="expected">The frame, input ID, state and optional mapped time of each event.</param>
        private void AssertRecords(params (int Frame, int InputId, int State, float? PressTime)[] expected)
        {
            var records = Finish().Records;
            var actual = records.Select(x => (x.FrameIndex, (int)x.InputId, (int)x.State, x.PressTime));
            Assert.That(actual, Is.EqualTo(expected));
        }

        /// <summary>Counts the warnings the recorder logs while an action runs.</summary>
        /// <param name="action">The action to observe.</param>
        /// <returns>The number of warnings with the recorder's tag.</returns>
        private static int CountWarnings(Action action)
        {
            var savedLogger = PrivateMember.GetStaticField<ILogger?>(typeof(MajDebug), "s_unityLogger");
            var savedWriter = PrivateMember.GetStaticField<TextWriter?>(typeof(MajDebug), "s_logWriter");
            var savedMinLevel = MajDebug.MinLogLevel;
            var writer = new StringWriter();
            try
            {
                PrivateMember.SetStaticField(typeof(MajDebug), "s_unityLogger", Debug.unityLogger);
                // Discard what earlier tests queued so that it is neither counted nor reported here.
                MajDebug.MinLogLevel = LogLevel.Fatal;
                MajDebug.SetLogWriter(writer, false);
                MajDebug.FlushLog();
                MajDebug.MinLogLevel = LogLevel.Warning;

                action();
                MajDebug.FlushLog();
            }
            finally
            {
                MajDebug.SetLogWriter(savedWriter, false);
                MajDebug.MinLogLevel = savedMinLevel;
                PrivateMember.SetStaticField(typeof(MajDebug), "s_unityLogger", savedLogger);
            }

            return writer.ToString().Split(new[] { $"[W][{nameof(IORecorder)}]" }, StringSplitOptions.None).Length - 1;
        }
    }
}
