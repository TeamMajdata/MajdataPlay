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

        /// <summary>The accepted rounding error of a mapped press in milliseconds.</summary>
        private const int MappingTolerance = 1;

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
            _recorder = new IORecorder();
            _clock = new FakeNoteController();
            _clicks = new InputClickFrame();
            _buttons = new SwitchStatus[12];
            _sensors = new SwitchStatus[33];
        }

        /// <summary>Checks that only an online song played outside practice without score-blocking mods is recorded.</summary>
        [Test]
        public void CreateFor_AcceptsOnlyRegularOnlinePlays()
        {
            using var temporary = new TemporaryDirectory();
            using var online = CreateOnlineSong(temporary);
            var local = new GamePlayFakeSongDetail();

            Assert.That(IORecorder.CreateFor(online, false, new ModOptions()), Is.Not.Null, "Online");
            Assert.That(IORecorder.CreateFor(online, false, new ModOptions { SlideNoHead = true }), Is.Not.Null, "Harmless mod");
            Assert.That(IORecorder.CreateFor(local, false, new ModOptions()), Is.Null, "Local");
            Assert.That(IORecorder.CreateFor(online, true, new ModOptions()), Is.Null, "Practice");
            Assert.That(IORecorder.CreateFor(online, false, new ModOptions { PlaybackSpeed = 1.5f }), Is.Null, "Speed");
            Assert.That(IORecorder.CreateFor(online, false, new ModOptions { AutoPlay = AutoplayModeOption.Enable }), Is.Null, "Autoplay");
        }

        /// <summary>Checks that buttons follow 128 in cabinet order, including the function keys without click records.</summary>
        [Test]
        public void Record_NumbersButtonsFrom128()
        {
            Array.Fill(_buttons, SwitchStatus.On);

            Step(1f);

            var records = Finish();
            Assert.That(records.Select(x => (int)x.InputId), Is.EqualTo(Enumerable.Range(128, 12)));
            Assert.That(records.All(x => x.IsOn), Is.True);
            Assert.That(records[(int)ButtonZone.P2].InputId, Is.EqualTo(139));
        }

        /// <summary>Checks that sensors use their logical area number with a single center.</summary>
        [Test]
        public void Record_NumbersSensorsByArea()
        {
            Array.Fill(_sensors, SwitchStatus.On);

            Step(1f);

            var records = Finish();
            Assert.That(records.Select(x => (int)x.InputId), Is.EqualTo(Enumerable.Range(0, 33)));
            Assert.That(records[(int)SensorArea.C].InputId, Is.EqualTo(16));
            Assert.That(records[(int)SensorArea.E8].InputId, Is.EqualTo(32));
        }

        /// <summary>Checks that clicks are read from the buffer of the same button or sensor.</summary>
        [Test]
        public void Record_ReadsTheClicksOfTheMatchingInput()
        {
            Step(1f);
            Step(1.02f);
            _buttons[(int)ButtonZone.A8] = SwitchStatus.On;
            _sensors[(int)SensorArea.E8] = SwitchStatus.On;
            _clicks.GetButtonBuffer((int)ButtonZone.A8).Add(ClockTicks(1.025));
            _clicks.GetSensorBuffer((int)SensorArea.E8).Add(ClockTicks(1.030));

            Step(1.04f);

            AssertRecords((FirstButton + 7, true, 1.025), (32, true, 1.030));
        }

        /// <summary>Checks that states without clicks produce one event per change at the frame time.</summary>
        [Test]
        public void Record_WritesOnlyStateChangesAtTheFrameTime()
        {
            Step(1f);
            _sensors[3] = SwitchStatus.On;
            Step(1.02f);
            Step(1.04f);
            _sensors[3] = SwitchStatus.Off;
            Step(1.06f);
            Step(1.08f);

            AssertRecords((3, true, 1.02), (3, false, 1.06));
        }

        /// <summary>Checks that an input already held when recording starts is recorded as pressed once.</summary>
        [Test]
        public void Record_HeldAtTheStart_WritesAPress()
        {
            _buttons[2] = SwitchStatus.On;

            Step(1f);
            Step(1.02f);

            AssertRecords((FirstButton + 2, true, 1));
        }

        /// <summary>Checks that a late press moves before newer events of other inputs.</summary>
        [Test]
        public void Record_LatePress_IsInsertedBeforeNewerEventsOfOtherInputs()
        {
            Step(1f);
            _buttons[(int)ButtonZone.Test] = SwitchStatus.On;
            _sensors[20] = SwitchStatus.On;
            Step(1.02f);
            _buttons[0] = SwitchStatus.On;
            _clicks.GetButtonBuffer(0).Add(ClockTicks(1.015));

            Step(1.04f);

            AssertRecords((FirstButton, true, 1.015), (FirstButton + 8, true, 1.02), (20, true, 1.02));
        }

        /// <summary>Checks that simultaneous events stay in the order in which they were recorded.</summary>
        [Test]
        public void Record_EqualTimestamps_KeepTheRecordingOrder()
        {
            _sensors[5] = SwitchStatus.On;
            Step(1f);
            _buttons[1] = SwitchStatus.On;
            _sensors[2] = SwitchStatus.On;

            Step(1f);

            AssertRecords((5, true, 1), (FirstButton + 1, true, 1), (2, true, 1));
        }

        /// <summary>Checks that a press dated before the last release of the same input is moved to that release.</summary>
        [Test]
        public void Record_LatePress_NeverPrecedesTheSameInput()
        {
            _sensors[4] = SwitchStatus.On;
            Step(1f);
            _sensors[4] = SwitchStatus.Off;
            Step(1.02f);
            _sensors[4] = SwitchStatus.On;
            _clicks.GetSensorBuffer(4).Add(ClockTicks(1.01));

            Step(1.04f);

            AssertRecords((4, true, 1), (4, false, 1.02), (4, true, 1.02));
        }

        /// <summary>Checks that a clock stepping back keeps the events ordered.</summary>
        [Test]
        public void Record_ClockSteppingBack_KeepsTheOrder()
        {
            _sensors[4] = SwitchStatus.On;
            Step(1f);
            _sensors[4] = SwitchStatus.Off;
            _sensors[7] = SwitchStatus.On;

            Step(0.5f);

            AssertRecords((7, true, 0.5), (4, true, 1), (4, false, 1));
        }

        /// <summary>Checks that every press within one frame is recorded with a release in between.</summary>
        [Test]
        public void Record_SeveralClicks_WritesAReleaseBetweenPresses()
        {
            Step(1f);
            Step(1.02f);
            _buttons[0] = SwitchStatus.On;
            _clicks.GetButtonBuffer(0).AddRange(new[] { ClockTicks(1.025), ClockTicks(1.030), ClockTicks(1.035) });

            Step(1.04f);

            AssertRecords(
                (FirstButton, true, 1.025),
                (FirstButton, false, 1.030), (FirstButton, true, 1.030),
                (FirstButton, false, 1.035), (FirstButton, true, 1.035));
        }

        /// <summary>Checks that a touchscreen press released within the frame is recorded although the state stays off.</summary>
        [Test]
        public void Record_ClickWhileTheStateStaysOff_WritesPressAndRelease()
        {
            Step(1f);
            Step(1.02f);
            _sensors[9] = SwitchStatus.Off;
            _clicks.GetSensorBuffer(9).Add(ClockTicks(1.03));

            Step(1.04f);
            Step(1.06f);

            AssertRecords((9, true, 1.03), (9, false, 1.04));
        }

        /// <summary>Checks that a press dated after the clock sample of its frame is not released before it.</summary>
        [Test]
        public void Record_ClickAfterTheFrameTime_IsReleasedAtItsOwnTime()
        {
            Step(1f);
            Step(1.02f);
            _clicks.GetSensorBuffer(9).Add(ClockTicks(1.043));

            Step(1.04f);

            AssertRecords((9, true, 1.043), (9, false, 1.043));
        }

        /// <summary>Checks that a second contact on a held input is recorded as a release and a press.</summary>
        [Test]
        public void Record_SecondContactWhileHeld_WritesReleaseAndPress()
        {
            _sensors[9] = SwitchStatus.On;
            Step(1f);
            Step(1.02f);
            _clicks.GetSensorBuffer(9).Add(ClockTicks(1.03));

            Step(1.04f);

            AssertRecords((9, true, 1), (9, false, 1.03), (9, true, 1.03));
        }

        /// <summary>Checks that a press without a usable timestamp is recorded at the frame time.</summary>
        /// <param name="clickSeconds">The gameplay time of the press, or zero for an undated press.</param>
        [TestCase(0)]
        [TestCase(0.9)]
        [TestCase(1.1)]
        public void Record_ClickThatCannotBeMapped_UsesTheFrameTime(double clickSeconds)
        {
            Step(1f);
            Step(1.02f);
            _buttons[0] = SwitchStatus.On;
            _clicks.GetButtonBuffer(0).Add(clickSeconds == 0 ? 0 : ClockTicks(clickSeconds));

            Step(1.04f);

            AssertRecords((FirstButton, true, 1.04));
        }

        /// <summary>Checks that input during the lead-in has negative timestamps.</summary>
        [Test]
        public void Record_LeadIn_WritesNegativeTimestamps()
        {
            Step(-2.5f);
            Step(-2.48f);
            _buttons[0] = SwitchStatus.On;
            _clicks.GetButtonBuffer(0).Add(ClockTicks(-2.47));
            Step(-2.46f);
            _buttons[0] = SwitchStatus.Off;
            Step(0.25f);

            AssertRecords((FirstButton, true, -2.47), (FirstButton, false, 0.25));
        }

        /// <summary>Checks that the gameplay times closest to the limits of the timestamp are still recorded.</summary>
        /// <param name="seconds">A time beyond the former limit, or the last single-precision time inside the range.</param>
        /// <param name="milliseconds">The expected timestamp.</param>
        [TestCase(300f, 300000)]
        [TestCase(2147483.5f, 2147483500)]
        [TestCase(-2147483.5f, -2147483500)]
        public void Record_JustInsideTheTimestampRange_IsRecorded(float seconds, int milliseconds)
        {
            _sensors[0] = SwitchStatus.On;

            Step(seconds);

            Assert.That(Finish().Single().TimestampMs, Is.EqualTo(milliseconds));
        }

        /// <summary>Checks that a time which cannot be represented discards the whole recording with one warning.</summary>
        /// <param name="seconds">The gameplay time of the second event.</param>
        [TestCase(2147483.75f)]
        [TestCase(-2147483.75f)]
        [TestCase(float.MaxValue)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(float.NaN)]
        public void Record_OutsideTheTimestampRange_DiscardsTheRecording(float seconds)
        {
            var warnings = CountWarnings(() =>
            {
                _sensors[0] = SwitchStatus.On;
                Step(1f);
                Array.Fill(_buttons, SwitchStatus.On);
                Array.Fill(_sensors, SwitchStatus.Off);
                StepWithoutMapping(seconds);
                Array.Fill(_buttons, SwitchStatus.Off);
                Step(2f);
                Assert.That(_recorder.Finish(), Is.Null);
                Assert.That(_recorder.Finish(), Is.Null);
            });

            Assert.That(warnings, Is.EqualTo(1));
        }

        /// <summary>Checks that frames without input changes may leave the timestamp range.</summary>
        [Test]
        public void Record_IdleOutsideTheTimestampRange_KeepsTheRecording()
        {
            _sensors[0] = SwitchStatus.On;
            Step(1f);

            Step(3000000f);

            AssertRecords((0, true, 1));
        }

        /// <summary>Checks that a recording with exactly the largest number of events is complete.</summary>
        [Test]
        public void Record_AtTheEventLimit_KeepsTheRecording()
        {
            FillToTheLimit();

            Assert.That(Finish().Length, Is.EqualTo(GameIORecord.MaxRecordsPerPlay));
        }

        /// <summary>Checks that one event beyond the limit discards the whole recording with one warning.</summary>
        [Test]
        public void Record_BeyondTheEventLimit_DiscardsTheRecording()
        {
            var warnings = CountWarnings(() =>
            {
                FillToTheLimit();
                Array.Fill(_sensors, SwitchStatus.On);
                Step(2f);
                Assert.That(_recorder.Finish(), Is.Null);
            });

            Assert.That(warnings, Is.EqualTo(1));
        }

        /// <summary>Checks that a play without input has an empty recording rather than none.</summary>
        [Test]
        public void Finish_WithoutInput_ReturnsAnEmptyRecording()
        {
            Step(1f);

            var records = _recorder.Finish();

            Assert.That(records.HasValue, Is.True);
            Assert.That(records!.Value.Length, Is.EqualTo(0));
        }

        /// <summary>Checks that finishing again returns the same data and that later input changes nothing.</summary>
        [Test]
        public void Finish_IsIdempotent_AndIgnoresLaterInput()
        {
            _sensors[0] = SwitchStatus.On;
            Step(1f);
            var first = _recorder.Finish();
            _sensors[0] = SwitchStatus.Off;
            _buttons[0] = SwitchStatus.On;
            Step(1.02f);

            var second = _recorder.Finish();

            Assert.That(second, Is.EqualTo(first));
            AssertRecords((0, true, 1));
        }

        /// <summary>Checks the order and the alternating states for arbitrary input.</summary>
        [Test]
        public void Record_RandomInput_StaysOrderedAndAlternates()
        {
            var random = new System.Random(20261225);
            for (var frame = 0; frame < 2000; frame++)
            {
                var seconds = -1 + frame * 0.01;
                for (var i = 0; i < InputClickFrame.SensorCount; i++)
                {
                    _sensors[i] = random.Next(4) == 0 ? SwitchStatus.On : SwitchStatus.Off;
                    for (var count = random.Next(8) - 5; count > 0; count--)
                    {
                        _clicks.GetSensorBuffer(i).Add(ClockTicks(seconds - random.NextDouble() * 0.025));
                    }
                }
                Step((float)seconds);
            }

            var records = Finish();

            Assert.That(records.Length, Is.GreaterThan(10000));
            Assert.That(records.Zip(records.Skip(1), (a, b) => a.TimestampMs <= b.TimestampMs).All(x => x), Is.True);
            foreach (var input in records.GroupBy(x => x.InputId))
            {
                var expected = Enumerable.Range(0, input.Count()).Select(x => x % 2 == 0);
                Assert.That(input.Select(x => x.IsOn), Is.EqualTo(expected), $"Input {input.Key}");
                Assert.That(input.Last().IsOn, Is.EqualTo(_sensors[input.Key] == SwitchStatus.On), $"Input {input.Key}");
            }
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
            _recorder.Record(_buttons, _sensors, _clicks.AsReadOnly(), _clock);
            _clicks.Clear();
        }

        /// <summary>Records the largest number of events a play may have, leaving every input released.</summary>
        private void FillToTheLimit()
        {
            // The first press, a release and a press for each further one, and the release at the end of the frame.
            for (var i = 0; i < GameIORecord.MaxRecordsPerPlay / 2; i++)
            {
                _clicks.GetSensorBuffer(0).Add(0);
            }
            Step(1f);
        }

        /// <summary>Finishes the recording and copies its events.</summary>
        /// <returns>The recorded events.</returns>
        private InputRecord[] Finish()
        {
            var records = _recorder.Finish();
            Assert.That(records.HasValue, Is.True, "The recording is incomplete");
            return records!.Value.ToArray();
        }

        /// <summary>Finishes the recording and compares its events in order.</summary>
        /// <param name="expected">The expected input numbers, states and gameplay times in seconds.</param>
        private void AssertRecords(params (int InputId, bool IsOn, double Seconds)[] expected)
        {
            var records = Finish();
            Assert.That(records.Select(x => ((int)x.InputId, x.IsOn)), Is.EqualTo(expected.Select(x => (x.InputId, x.IsOn))));
            for (var i = 0; i < expected.Length; i++)
            {
                var milliseconds = expected[i].Seconds * 1000;
                Assert.That(records[i].TimestampMs, Is.EqualTo(milliseconds).Within(MappingTolerance), $"Event {i}");
            }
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
