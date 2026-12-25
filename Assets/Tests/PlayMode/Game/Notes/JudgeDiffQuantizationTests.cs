using System;
using System.Collections;
using System.Collections.Generic;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Settings;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.Notes.PlayMode.Support;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Notes.PlayMode
{
    /// <summary>
    /// Measures the judge difference the current frame-quantized pipeline reports for a fixed synthetic input.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A press is delivered to the input frame state at the first frame at or after the moment it happens, which is what
    /// <see cref="MajdataPlay.IO.InputManager.OnPreUpdate"/> does with one device snapshot per frame. Everything after
    /// that runs through the production note, note manager and judge code, so the recorded difference is the value the
    /// game reports to the player.
    /// </para>
    /// <para>
    /// The baseline these tests measure is described in <c>Doc/JudgeDiffBaselineAnalysis.md</c>: the reported difference is
    /// the distance from the note to the next frame boundary, not the distance to the press, so it is quantized to the
    /// frame period and always late by up to one frame.
    /// </para>
    /// </remarks>
    public class JudgeDiffQuantizationTests
    {
        /// <summary>The number of note phases sampled for each frame rate.</summary>
        private const int PhaseCount = 24;

        /// <summary>The chart time the sampled notes start at, in seconds; an exact multiple of every sampled frame period.</summary>
        private const float BaseNoteTime = 1f;

        /// <summary>The tolerance that keeps a press landing exactly on a frame boundary inside that frame.</summary>
        private const double FrameEpsilon = 1e-6;

        /// <summary>The gameplay objects of the current test.</summary>
        private GameplayRig _rig = null!;

        /// <summary>Builds the gameplay objects and lets Unity run their Start messages.</summary>
        /// <returns>The setup coroutine.</returns>
#if GODOT
        [SetUp]
        public void SetUp()
        {
            _rig = new GameplayRig();
        }
#else
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _rig = new GameplayRig();
            yield return null;
        }
#endif

        /// <summary>Destroys the gameplay objects and restores the global state.</summary>
        [TearDown]
        public void TearDown()
        {
            _rig.Dispose();
        }

        /// <summary>
        /// Presses exactly when each note arrives, at many note phases and three frame rates, and checks that the reported
        /// difference equals the distance to the next frame boundary. Also logs the distribution of that difference.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PerfectPress_ReportsDistanceToNextFrame()
        {
            foreach (var framesPerSecond in new[] { 60, 120, 144 })
            {
                var period = 1f / framesPerSecond;
                var measured = new float[PhaseCount];
                var grades = new JudgeGrade[PhaseCount];
                for (var i = 0; i < PhaseCount; i++)
                {
                    var phase = period * i / PhaseCount;
                    var expected = ExpectedDiffMSec(period, phase, 0f);
                    var (diffMSec, grade) = Judge(period, phase, 0f, KeyFor(i));
                    measured[i] = diffMSec;
                    grades[i] = grade;
                    Assert.That(diffMSec, Is.EqualTo(expected).Within(0.05f),
                        $"fps={framesPerSecond} phase={i}/{PhaseCount}");
                }

                var mean = Mean(measured);
                var sigma = Sigma(measured);
                var minimum = Min(measured);
                var maximum = Max(measured);
                TestContext.WriteLine(
                    $"[judge-diff] fps={framesPerSecond} period={period * 1000f:F3}ms samples={PhaseCount} " +
                    $"mean={mean:F3}ms sigma={sigma:F3}ms min={minimum:F3}ms max={maximum:F3}ms grades={Describe(grades)}");

                Assert.That(minimum, Is.GreaterThanOrEqualTo(-0.05f), "A press is never reported earlier than it happened.");
                Assert.That(maximum, Is.LessThanOrEqualTo((period * 1000f) + 0.05f), "The error never exceeds one frame.");
                Assert.That(mean, Is.EqualTo(period * 500f).Within(0.5f), "The error averages half a frame.");
                Assert.That(sigma, Is.EqualTo(period * 1000f / Mathf.Sqrt(12f)).Within(0.5f),
                    "The error is uniformly distributed over one frame.");
            }
            yield return null;
        }

        /// <summary>
        /// Repeats early, exact and late presses with the press timestamp supplied, and checks that the reported difference
        /// is the intended error at every note phase and frame rate instead of the distance to the next frame boundary.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator TimestampedPress_IsJudgedAtThePressTime()
        {
            foreach (var framesPerSecond in new[] { 60, 120, 144 })
            {
                var period = 1f / framesPerSecond;
                var periodTicks = (long)Math.Round(period * InputClock.Frequency);
                var baseTicks = InputClock.Now;
                foreach (var intendedErrorSeconds in new[] { -0.010f, 0f, 0.010f })
                {
                    var grades = new HashSet<JudgeGrade>();
                    for (var i = 0; i < PhaseCount; i += 4)
                    {
                        var phase = period * i / PhaseCount;
                        var (diffMSec, grade) = Judge(period, phase, intendedErrorSeconds, KeyFor(i), baseTicks, periodTicks);
                        Assert.That(diffMSec, Is.EqualTo(intendedErrorSeconds * 1000f).Within(0.1f),
                            $"fps={framesPerSecond} phase={i}/{PhaseCount} intended={intendedErrorSeconds * 1000f:F1}ms");
                        grades.Add(grade);
                    }
                    TestContext.WriteLine(
                        $"[judge-diff] timestamped fps={framesPerSecond} intended={intendedErrorSeconds * 1000f:F0}ms " +
                        $"grades={Describe(grades)}");
                }
            }
            yield return null;
        }

        /// <summary>Checks that an eligible tap uses the time of a press received after the chart sample.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator TimestampedPress_AfterChartSample_UsesItsOwnTime()
        {
            const float noteTime = 1f;
            var tap = _rig.SpawnTap(GameplayRig.TapInfo(timing: noteTime));
            var previousTicks = InputClock.Now;
            var frameTicks = previousTicks + (long)Math.Round(0.016 * InputClock.Frequency);
            var pressTicks = frameTicks + (long)Math.Round(0.004 * InputClock.Frequency);

            _rig.Step(noteTime - 0.016f, previousTicks);
            _rig.SetButton(ButtonZone.A1, SwitchStatus.Off, SwitchStatus.On, pressTicks);
            _rig.Step(noteTime, frameTicks, pressTicks);

            Assert.That(tap.State, Is.EqualTo(NoteStatus.End));
            Assert.That(PrivateMember.GetField<float>(tap, "JudgeDiff"), Is.EqualTo(4f).Within(0.1f));
            yield return null;
        }

        /// <summary>Checks that a touch and a touch hold can use a second same-zone click after an early click.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator TimestampedTouch_SkipsEarlyClickAndPreservesLaterClick()
        {
            const float noteTime = 1f;
            const float frameTime = noteTime - 0.145f;
            var touch = _rig.SpawnTouch(GameplayRig.TouchInfo(area: SensorArea.C, timing: noteTime));
            var hold = _rig.SpawnTouchHold(GameplayRig.TouchHoldInfo(area: SensorArea.B1, timing: noteTime));
            var previousTicks = InputClock.Now;
            var earlyTicks = previousTicks + (long)Math.Round(0.008 * InputClock.Frequency);
            var validTicks = previousTicks + (long)Math.Round(0.014 * InputClock.Frequency);
            var laterTicks = previousTicks + (long)Math.Round(0.015 * InputClock.Frequency);
            var frameTicks = previousTicks + (long)Math.Round(0.016 * InputClock.Frequency);
            _rig.Step(frameTime - 0.016f, previousTicks);

            foreach (var area in new[] { SensorArea.C, SensorArea.B1 })
            {
                _rig.SetSensor(area, SwitchStatus.Off, SwitchStatus.On, earlyTicks);
                _rig.AppendSensorClicks(area, validTicks, laterTicks);
            }
            _rig.Step(frameTime, frameTicks);

            Assert.That(touch.State, Is.EqualTo(NoteStatus.End));
            Assert.That(PrivateMember.GetField<bool>(hold, "IsJudged"), Is.True);
            Assert.That(PrivateMember.GetField<JudgeGrade>(touch, "JudgeResult"), Is.EqualTo(JudgeGrade.Perfect));
            Assert.That(PrivateMember.GetField<JudgeGrade>(hold, "JudgeResult"), Is.EqualTo(JudgeGrade.Perfect));
            Assert.That(PrivateMember.GetField<float>(touch, "JudgeDiff"), Is.EqualTo(-147f).Within(0.1f));
            Assert.That(PrivateMember.GetField<float>(hold, "JudgeDiff"), Is.EqualTo(-147f).Within(0.1f));
            Assert.That(_rig.NoteManager.TryUseSensorClickEvent(SensorArea.C, frameTime, out var remainingTime), Is.True);
            Assert.That(remainingTime, Is.EqualTo(noteTime - 0.146f).Within(0.0001f));
            Assert.That(_rig.NoteManager.TryUseSensorClickEvent(SensorArea.C), Is.False);
            yield return null;
        }

#if !(UNITY_ANDROID || UNITY_IOS)
        /// <summary>Checks that outer touch notes try the next button click when the first one is too early.</summary>
        [Test]
        public void TimestampedOuterTouch_UsesTheNextButtonClick()
        {
            _rig.Controller.SetMods(AutoplayModeOption.Disable, buttonRingForTouch: true);
#if GODOT
            PrivateMember.SetField(_rig.NoteManager, "_isUseButtonRingForTouch", _rig.Controller.ModInfo.ButtonRingForTouch);
#else
            UnityMessages.Send(_rig.NoteManager, "Start");
#endif
            const float noteTime = 1f;
            const float frameTime = noteTime - 0.145f;
            var touch = _rig.SpawnTouch(GameplayRig.TouchInfo(area: SensorArea.A1, timing: noteTime));
            var hold = _rig.SpawnTouchHold(GameplayRig.TouchHoldInfo(area: SensorArea.A2, timing: noteTime));
            var previousTicks = InputClock.Now;
            var earlyTicks = previousTicks + (long)Math.Round(0.008 * InputClock.Frequency);
            var validTicks = previousTicks + (long)Math.Round(0.014 * InputClock.Frequency);
            var frameTicks = previousTicks + (long)Math.Round(0.016 * InputClock.Frequency);
            _rig.Step(frameTime - 0.016f, previousTicks);

            foreach (var zone in new[] { ButtonZone.A1, ButtonZone.A2 })
            {
                _rig.SetButton(zone, SwitchStatus.Off, SwitchStatus.On, earlyTicks);
                _rig.AppendButtonClicks(zone, validTicks);
            }
            _rig.Step(frameTime, frameTicks);

            Assert.That(touch.State, Is.EqualTo(NoteStatus.End));
            Assert.That(PrivateMember.GetField<bool>(hold, "IsJudged"), Is.True);
            Assert.That(PrivateMember.GetField<float>(touch, "JudgeDiff"), Is.EqualTo(-147f).Within(0.1f));
            Assert.That(PrivateMember.GetField<float>(hold, "JudgeDiff"), Is.EqualTo(-147f).Within(0.1f));
            Assert.That(_rig.NoteManager.TryUseSensorClickEvent(SensorArea.A1), Is.False);
            Assert.That(_rig.NoteManager.TryUseSensorClickEvent(SensorArea.A2), Is.False);
        }
#endif

        /// <summary>Checks that mapped tap and hold presses outside the early window leave the head available.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator TimestampedTapAndHold_RejectPressesBeforeTheWindow()
        {
            const float noteTime = 1f;
            const float frameTime = noteTime - 0.145f;
            var tap = _rig.SpawnTap(GameplayRig.TapInfo(startPos: 1, timing: noteTime));
            var hold = _rig.SpawnHold(GameplayRig.HoldInfo(startPos: 2, timing: noteTime));
            PrivateMember.SetField(hold, "USERSETTING_TOUCHPANEL_OFFSET_SEC", 0.010f);
            var previousTicks = InputClock.Now;
            var frameDurationTicks = (long)Math.Round(0.016 * InputClock.Frequency);
            var frameTicks = previousTicks + frameDurationTicks;
            var earlyButtonTicks = previousTicks + (long)Math.Round(0.006 * InputClock.Frequency);
            var earlySensorTicks = previousTicks + (long)Math.Round(0.012 * InputClock.Frequency);
            _rig.Step(frameTime - 0.016f, previousTicks);

            _rig.SetButton(ButtonZone.A1, SwitchStatus.Off, SwitchStatus.On, earlyButtonTicks);
            _rig.SetSensor(SensorArea.A2, SwitchStatus.Off, SwitchStatus.On, earlySensorTicks);
            _rig.Step(frameTime, frameTicks);

            Assert.That(tap.State, Is.Not.EqualTo(NoteStatus.End));
            Assert.That(PrivateMember.GetField<bool>(hold, "IsJudged"), Is.False);

            var nextButtonTicks = frameTicks + (long)Math.Round(0.003 * InputClock.Frequency);
            var nextSensorTicks = frameTicks + (long)Math.Round(0.008 * InputClock.Frequency);
            // The next sample is still on, but both inputs released and pressed again between samples.
            _rig.AppendButtonClicks(ButtonZone.A1, nextButtonTicks);
            _rig.AppendSensorClicks(SensorArea.A2, nextSensorTicks);
            _rig.Step(frameTime + 0.016f, frameTicks + frameDurationTicks);

            Assert.That(tap.State, Is.EqualTo(NoteStatus.End));
            Assert.That(PrivateMember.GetField<bool>(hold, "IsJudged"), Is.True);
            Assert.That(PrivateMember.GetField<float>(tap, "JudgeDiff"), Is.EqualTo(-142f).Within(0.1f));
            Assert.That(PrivateMember.GetField<float>(hold, "JudgeDiff"), Is.EqualTo(-147f).Within(0.1f));
            yield return null;
        }

        /// <summary>Checks that an expired processing frame still misses even if the queued press preceded the deadline.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator TimestampedPress_AfterProcessingWindow_StillMisses()
        {
            var tap = _rig.SpawnTap(GameplayRig.TapInfo(timing: 1f));
            var previousTicks = InputClock.Now;
            var pressTicks = previousTicks + (long)Math.Round(0.006 * InputClock.Frequency);
            var frameTicks = previousTicks + (long)Math.Round(0.016 * InputClock.Frequency);

            _rig.Step(1.139f, previousTicks);
            _rig.SetButton(ButtonZone.A1, SwitchStatus.Off, SwitchStatus.On, pressTicks);
            _rig.Step(1.155f, frameTicks);

            Assert.That(tap.State, Is.EqualTo(NoteStatus.End));
            Assert.That(PrivateMember.GetField<JudgeGrade>(tap, "JudgeResult"), Is.EqualTo(JudgeGrade.Miss));
            yield return null;
        }

        /// <summary>
        /// Presses 0, 2 and 5 ms after the same note, all inside one frame, and checks that the three presses are judged
        /// identically: the pipeline has no sub-frame resolution to tell them apart.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator PressesInsideOneFrame_AreIndistinguishable()
        {
            var period = 1f / 60f;
            var phase = 0.005f;
            var exact = Judge(period, phase, 0f, ButtonZone.A1);
            var plusTwo = Judge(period, phase, 0.002f, ButtonZone.A2);
            var plusFive = Judge(period, phase, 0.005f, ButtonZone.A3);

            Assert.That(plusTwo.DiffMSec, Is.EqualTo(exact.DiffMSec).Within(0.01f));
            Assert.That(plusFive.DiffMSec, Is.EqualTo(exact.DiffMSec).Within(0.01f));
            Assert.That(plusTwo.Grade, Is.EqualTo(exact.Grade));
            Assert.That(plusFive.Grade, Is.EqualTo(exact.Grade));
            TestContext.WriteLine(
                $"[judge-diff] same-frame presses intended=0/2/5ms diff={exact.DiffMSec:F3}ms grade={exact.Grade}");
            yield return null;
        }

        /// <summary>
        /// Presses 10 ms late at many note phases and checks that the identical physical input error is graded in more than
        /// one way, because the reported difference depends on where the note falls inside its frame.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SameInputError_ChangesGradeWithNotePhase()
        {
            var period = 1f / 60f;
            const float intendedErrorSeconds = 0.01f;
            var grades = new HashSet<JudgeGrade>();
            var diffs = new List<float>(PhaseCount);
            for (var i = 0; i < PhaseCount; i++)
            {
                var phase = period * i / PhaseCount;
                var (diffMSec, grade) = Judge(period, phase, intendedErrorSeconds, KeyFor(i));
                diffs.Add(diffMSec);
                grades.Add(grade);
            }

            TestContext.WriteLine(
                $"[judge-diff] intended=+10ms diffs=[{string.Join(", ", diffs.ConvertAll(x => x.ToString("F1")))}] " +
                $"grades={Describe(grades)}");
            Assert.That(grades.Count, Is.GreaterThan(1),
                "The same physical input error is graded differently depending on the note phase.");
            yield return null;
        }

        /// <summary>Gets the button used for a sample; the samples rotate so consecutive notes never share a key.</summary>
        /// <param name="index">The sample index.</param>
        /// <returns>The button.</returns>
        private static ButtonZone KeyFor(int index)
        {
            return (ButtonZone)(index % 8);
        }

        /// <summary>
        /// Spawns one tap, delivers a synthetic press through the input frame state and reads the result the production
        /// judge code produced.
        /// </summary>
        /// <param name="period">The frame period in seconds.</param>
        /// <param name="phase">The note phase inside its frame in seconds.</param>
        /// <param name="errorSeconds">How long after the note the press happens, in seconds.</param>
        /// <param name="key">The key the note and the press use.</param>
        /// <returns>The reported judge difference in milliseconds and the resulting grade.</returns>
        private (float DiffMSec, JudgeGrade Grade) Judge(float period, float phase, float errorSeconds, ButtonZone key)
        {
            return Judge(period, phase, errorSeconds, key, 0, 0);
        }

        /// <summary>
        /// Spawns one tap and delivers a synthetic press that carries the input-clock timestamp it happened at.
        /// </summary>
        /// <param name="period">The frame period in seconds.</param>
        /// <param name="phase">The note phase inside its frame in seconds.</param>
        /// <param name="errorSeconds">How long after the note the press happens, in seconds.</param>
        /// <param name="key">The key the note and the press use.</param>
        /// <param name="baseTicks">The input-clock timestamp of frame zero, or zero to deliver a press without a timestamp.</param>
        /// <param name="periodTicks">The number of input-clock ticks one frame lasts.</param>
        /// <returns>The reported judge difference in milliseconds and the resulting grade.</returns>
        private (float DiffMSec, JudgeGrade Grade) Judge(float period, float phase, float errorSeconds, ButtonZone key,
            long baseTicks, long periodTicks)
        {
            var noteTime = BaseNoteTime + phase;
            var pressTime = noteTime + errorSeconds;
            var latchFrame = (int)Math.Ceiling((pressTime - FrameEpsilon) / (double)period);
            var latchTime = (float)(latchFrame * (double)period);

            var tap = _rig.SpawnTap(GameplayRig.TapInfo(startPos: (int)key + 1, timing: noteTime));
            Assert.That(tap.JudgeTimingWithOffset, Is.EqualTo(noteTime).Within(1e-5f),
                "The note must have no judge offset in this environment.");

            var firstFrame = Math.Max(1, latchFrame - 2);
            for (var frame = firstFrame; frame < latchFrame; frame++)
            {
                _rig.SetButton(key, SwitchStatus.Off, SwitchStatus.Off);
                var frameTime = (float)(frame * (double)period);
                if (baseTicks != 0)
                {
                    _rig.Step(frameTime, baseTicks + (frame * periodTicks));
                }
                else
                {
                    _rig.Step(frameTime);
                }
            }

            if (baseTicks != 0)
            {
                var frameTicks = baseTicks + (latchFrame * periodTicks);
                var backSeconds = latchTime - pressTime;
                var pressTicks = frameTicks - (long)Math.Round(backSeconds * InputClock.Frequency);
                _rig.SetButton(key, SwitchStatus.Off, SwitchStatus.On, pressTicks);
                _rig.Step(latchTime, frameTicks);
            }
            else
            {
                _rig.SetButton(key, SwitchStatus.Off, SwitchStatus.On);
                _rig.Step(latchTime);
            }

            Assert.That(tap.State, Is.EqualTo(NoteStatus.End),
                $"The press at frame {latchFrame} (fps={1f / period:F0}) did not judge the note.");
            var diffMSec = PrivateMember.GetField<float>(tap, "JudgeDiff");
            var grade = PrivateMember.GetField<JudgeGrade>(tap, "JudgeResult");

            _rig.SetButton(key, SwitchStatus.On, SwitchStatus.Off);
            _rig.NoteManager.ResetCounter();
            return (diffMSec, grade);
        }

        /// <summary>Computes the difference the frame-quantized pipeline should report for a press.</summary>
        /// <param name="period">The frame period in seconds.</param>
        /// <param name="phase">The note phase inside its frame in seconds.</param>
        /// <param name="errorSeconds">How long after the note the press happens, in seconds.</param>
        /// <returns>The expected judge difference in milliseconds.</returns>
        private static float ExpectedDiffMSec(float period, float phase, float errorSeconds)
        {
            var noteTime = BaseNoteTime + phase;
            var pressTime = noteTime + errorSeconds;
            var latchFrame = (int)Math.Ceiling((pressTime - FrameEpsilon) / (double)period);
            var latchTime = (float)(latchFrame * (double)period);
            return (latchTime - noteTime) * 1000f;
        }

        /// <summary>Computes the mean of the samples.</summary>
        /// <param name="samples">The samples.</param>
        /// <returns>The mean.</returns>
        private static float Mean(IReadOnlyList<float> samples)
        {
            var sum = 0f;
            for (var i = 0; i < samples.Count; i++)
            {
                sum += samples[i];
            }
            return sum / samples.Count;
        }

        /// <summary>Computes the population standard deviation of the samples.</summary>
        /// <param name="samples">The samples.</param>
        /// <returns>The standard deviation.</returns>
        private static float Sigma(IReadOnlyList<float> samples)
        {
            var mean = Mean(samples);
            var sum = 0f;
            for (var i = 0; i < samples.Count; i++)
            {
                var delta = samples[i] - mean;
                sum += delta * delta;
            }
            return Mathf.Sqrt(sum / samples.Count);
        }

        /// <summary>Gets the smallest sample.</summary>
        /// <param name="samples">The samples.</param>
        /// <returns>The smallest value.</returns>
        private static float Min(IReadOnlyList<float> samples)
        {
            var value = float.MaxValue;
            for (var i = 0; i < samples.Count; i++)
            {
                value = Mathf.Min(value, samples[i]);
            }
            return value;
        }

        /// <summary>Gets the largest sample.</summary>
        /// <param name="samples">The samples.</param>
        /// <returns>The largest value.</returns>
        private static float Max(IReadOnlyList<float> samples)
        {
            var value = float.MinValue;
            for (var i = 0; i < samples.Count; i++)
            {
                value = Mathf.Max(value, samples[i]);
            }
            return value;
        }

        /// <summary>Formats how often each grade occurred, in enum order.</summary>
        /// <param name="grades">The grades of the samples.</param>
        /// <returns>The formatted counts.</returns>
        private static string Describe(IEnumerable<JudgeGrade> grades)
        {
            var counts = new Dictionary<JudgeGrade, int>();
            foreach (var grade in grades)
            {
                counts.TryGetValue(grade, out var count);
                counts[grade] = count + 1;
            }

            var order = (JudgeGrade[])Enum.GetValues(typeof(JudgeGrade));
            var parts = new List<string>(counts.Count);
            foreach (var grade in order)
            {
                if (counts.TryGetValue(grade, out var count))
                {
                    parts.Add($"{grade}={count}");
                }
            }
            return string.Join(" ", parts);
        }
    }
}
