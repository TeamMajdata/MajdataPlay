using System;
using System.Collections;
using System.Collections.Generic;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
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
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _rig = new GameplayRig();
            yield return null;
        }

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

        /// <summary>
        /// Checks that a press inside the window is judged even when the frame that observes it is already past the
        /// window: the press check now runs before the too-late check instead of being ended by it.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LatePressInsideTheWindow_IsJudgedInsteadOfMissed()
        {
            var period = 1f / 60f;
            var noteTime = BaseNoteTime;
            var latchTime = noteTime + 0.150f + (period * 0.5f);
            const float pressError = 0.145f;

            var withoutTimestamp = PressAtFrame(noteTime, pressError, latchTime, false);
            Assert.That(withoutTimestamp.State, Is.EqualTo(NoteStatus.End));
            Assert.That(withoutTimestamp.Grade, Is.EqualTo(JudgeGrade.Miss),
                "without a press time the frame is outside the window and the too-late check wins");

            var withTimestamp = PressAtFrame(noteTime, pressError, latchTime, true);
            Assert.That(withTimestamp.State, Is.EqualTo(NoteStatus.End));
            Assert.That(withTimestamp.Grade, Is.EqualTo(JudgeGrade.LateGood));
            Assert.That(withTimestamp.DiffMSec, Is.EqualTo(145f).Within(0.2f));

            yield return null;
        }

        /// <summary>
        /// Locks the chosen scope of the fix: the frame keeps its own gate, so a press outside the window that the frame
        /// admits is still accepted. Only the order of the press check and the too-late check changed.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator EarlyPressOutsideTheWindow_IsStillAcceptedByTheFrameGate()
        {
            var noteTime = BaseNoteTime;
            var latchTime = noteTime - 0.145f;
            const float pressError = -0.156f;

            var result = PressAtFrame(noteTime, pressError, latchTime, true);
            Assert.That(result.State, Is.EqualTo(NoteStatus.End));
            Assert.That(result.DiffMSec, Is.EqualTo(-156f).Within(0.2f));
            Assert.That(result.Grade, Is.EqualTo(JudgeGrade.FastGood));

            yield return null;
        }

        /// <summary>
        /// Spawns a tap, delivers one press at the given frame and reads the result the production judge code produced.
        /// </summary>
        /// <param name="noteTime">The judge time of the note in seconds.</param>
        /// <param name="pressErrorSeconds">How long after the note the press happens, in seconds.</param>
        /// <param name="latchTime">The chart time of the frame that observes the press, in seconds.</param>
        /// <param name="withTimestamp">Whether the press carries the input-clock time it happened at.</param>
        /// <returns>The reported judge difference, the grade and the note state after the frame.</returns>
        private (float DiffMSec, JudgeGrade Grade, NoteStatus State) PressAtFrame(float noteTime, float pressErrorSeconds,
            float latchTime, bool withTimestamp)
        {
            var previousTime = latchTime - (1f / 60f);
            var baseTicks = InputClock.Now;
            var latchTicks = baseTicks + (long)Math.Round((latchTime - previousTime) * InputClock.Frequency);

            var tap = _rig.SpawnTap(GameplayRig.TapInfo(startPos: 1, timing: noteTime));
            _rig.SetButton(ButtonZone.A1, SwitchStatus.Off, SwitchStatus.Off);
            _rig.Step(previousTime, baseTicks);

            var pressTicks = withTimestamp
                ? latchTicks - (long)Math.Round((latchTime - (noteTime + pressErrorSeconds)) * InputClock.Frequency)
                : 0;
            _rig.SetButton(ButtonZone.A1, SwitchStatus.Off, SwitchStatus.On, pressTicks);
            _rig.Step(latchTime, latchTicks);

            var diffMSec = PrivateMember.GetField<float>(tap, "JudgeDiff");
            var grade = PrivateMember.GetField<JudgeGrade>(tap, "JudgeResult");
            var state = tap.State;

            _rig.SetButton(ButtonZone.A1, SwitchStatus.On, SwitchStatus.Off);
            _rig.NoteManager.ResetCounter();
            return (diffMSec, grade, state);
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
