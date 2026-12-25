using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Settings;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.Notes.PlayMode.Doubles;
using MajdataPlay.Tests.Game.Notes.PlayMode.Support;
using MajSimai;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Tests.Game.Notes.PlayMode
{
    /// <summary>
    /// Covers <see cref="NoteAudioManager"/>: sound requests for every judgment, the touch hold riser, playback of the
    /// requested samples and the answer sound schedule generated from a chart.
    /// </summary>
    public class NoteAudioManagerTests
    {
        /// <summary>The gameplay objects of the current test.</summary>
        private GameplayRig _rig = null!;

        /// <summary>Gets the tap sound cases as grade, break, EX and mine flags with the expected request indexes.</summary>
        private static object[] TapSoundCases => new object[]
        {
            new object[] { JudgeGrade.Perfect, false, false, false, new[] { GameplayRig.SfxTapPerfect } },
            new object[] { JudgeGrade.LatePerfect3rd, false, false, false, new[] { GameplayRig.SfxTapPerfect } },
            new object[] { JudgeGrade.FastGreat2nd, false, false, false, new[] { GameplayRig.SfxTapGreat } },
            new object[] { JudgeGrade.LateGood, false, false, false, new[] { GameplayRig.SfxTapGood } },
            new object[] { JudgeGrade.LateGood, false, true, false, new[] { GameplayRig.SfxTapEx } },
            new object[] { JudgeGrade.Perfect, true, true, false, new[] { GameplayRig.SfxBreakJudge, GameplayRig.SfxBreak } },
            new object[] { JudgeGrade.FastGood, true, false, false, new[] { GameplayRig.SfxBreakJudge } },
            new object[] { JudgeGrade.Miss, false, false, false, Array.Empty<int>() },
            new object[] { JudgeGrade.TooFast, true, false, false, Array.Empty<int>() },
            new object[] { JudgeGrade.Perfect, false, false, true, Array.Empty<int>() },
            new object[] { JudgeGrade.TooFast, false, false, true, new[] { GameplayRig.SfxMiss } },
            new object[] { JudgeGrade.Miss, true, false, true, new[] { GameplayRig.SfxMiss } }
        };

        /// <summary>Builds the gameplay objects.</summary>
        /// <returns>The setup coroutine.</returns>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _rig = new GameplayRig(initializePools: false, initializeEffects: false);
            yield return null;
        }

        /// <summary>Destroys the gameplay objects and restores the global state.</summary>
        [TearDown]
        public void TearDown()
        {
            _rig.Dispose();
        }

        /// <summary>Checks the sounds requested for tap, hold and star judgments.</summary>
        /// <param name="grade">The grade.</param>
        /// <param name="isBreak">Whether the note is a break.</param>
        /// <param name="isEx">Whether the note is an EX note.</param>
        /// <param name="isMine">Whether the note is a mine.</param>
        /// <param name="expected">The indexes of the requested sounds.</param>
        [TestCaseSource(nameof(TapSoundCases))]
        public void PlayTapSound_RequestsMatchingSounds(JudgeGrade grade, bool isBreak, bool isEx, bool isMine, int[] expected)
        {
            _rig.NoteAudio.OnPreUpdate();

            _rig.NoteAudio.PlayTapSound(new NoteJudgeResult() { Grade = grade, IsBreak = isBreak, IsEX = isEx, IsMine = isMine });

            AssertRequests(expected);
        }

        /// <summary>Checks the touch, firework, slide and break slide sound requests.</summary>
        [Test]
        public void OtherSounds_RequestTheirSlots()
        {
            var audio = _rig.NoteAudio;
            audio.OnPreUpdate();
            audio.PlayTouchSound();
            audio.PlayHanabiSound();
            audio.PlaySlideSound(false);
            AssertRequests(GameplayRig.SfxTouch, GameplayRig.SfxFirework, GameplayRig.SfxSlide);

            audio.OnPreUpdate();
            audio.PlaySlideSound(true);
            audio.PlayBreakSlideEndSound();
            AssertRequests(GameplayRig.SfxBreakSlide, GameplayRig.SfxBreakSlideJudge, GameplayRig.SfxBreak);
        }

        /// <summary>Checks that the touch hold riser starts once, keeps playing while requested and stops when released.</summary>
        [Test]
        public void TouchHoldRiser_StartsAndStops()
        {
            var audio = _rig.NoteAudio;
            audio.PlayTouchHoldSound();
            audio.OnLateUpdate();
            Assert.That(PrivateMember.GetField<bool>(audio, "_isTouchHoldRiserPlaying"), Is.True);
            audio.OnLateUpdate();
            Assert.That(PrivateMember.GetField<bool>(audio, "_isTouchHoldRiserPlaying"), Is.True);

            audio.StopTouchHoldSound();
            audio.OnLateUpdate();
            Assert.That(PrivateMember.GetField<bool>(audio, "_isTouchHoldRiserPlaying"), Is.False);
            audio.OnLateUpdate();
            Assert.That(PrivateMember.GetField<bool>(audio, "_isTouchHoldRiserPlaying"), Is.False);
        }

        /// <summary>Checks that requested samples are played once per frame, muted samples are skipped and Clear resets.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator OnLateUpdate_PlaysRequestedSamples()
        {
            var samples = PrivateMember.GetField<List<AudioSampleWrap>>(_rig.AudioOutput, "SFXSamples");
            var touch = new FakeAudioSample("touch.wav", 1f);
            var riser = new FakeAudioSample("touch_Hold_riser.wav", 1f);
            var muted = new FakeAudioSample("tap_perfect.wav", 0f);
            samples.Add(touch);
            samples.Add(riser);
            samples.Add(muted);
            var audio = _rig.NoteAudio;
            UnityMessages.Send(audio, "Awake");
            yield return null;

            var requests = _rig.SoundRequests;
            for (var i = 0; i < requests.Length; i++)
            {
                requests[i] = true;
            }
            audio.OnLateUpdate();

            Assert.That(touch.PlayOneShotCount, Is.EqualTo(1));
            Assert.That(riser.PlayOneShotCount, Is.EqualTo(1));
            Assert.That(muted.PlayOneShotCount, Is.EqualTo(0));

            audio.Clear();
            Assert.That(Array.TrueForAll(requests, x => !x), Is.True);
            Assert.That(PrivateMember.GetField<bool>(audio, "_isTouchHoldRiserPlaying"), Is.False);
            Assert.That(riser.StopCount, Is.EqualTo(1));
        }

        /// <summary>Checks that the answer offset is read in seconds or in frames.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Awake_ReadsAnswerOffset()
        {
            _rig.UserSettings.Judge.OffsetUnit = OffsetUnitOption.Second;
            _rig.UserSettings.Judge.AnswerOffset = 0.1f;
            _rig.SystemSettings.Debug.DisplayOffset = 0.05f;
            var audio = _rig.NoteAudio;
            UnityMessages.Send(audio, "Awake");
            var seconds = PrivateMember.GetField<float>(audio, "_answerOffsetSec");
            _rig.UserSettings.Judge.OffsetUnit = OffsetUnitOption.Frame;
            _rig.UserSettings.Judge.AnswerOffset = 6f;
            _rig.SystemSettings.Debug.DisplayOffset = 0f;
            UnityMessages.Send(audio, "Awake");
            var frames = PrivateMember.GetField<float>(audio, "_answerOffsetSec");
            yield return null;

            Assert.That(seconds, Is.EqualTo(0.15f).Within(1e-5f));
            Assert.That(frames, Is.EqualTo(0.1f).Within(1e-5f));
            Assert.That(Majdata<NoteAudioManager>.Instance, Is.SameAs(audio));
        }

        /// <summary>
        /// Checks that practice charts get answer sounds for notes, hold ends, mines and slide heads but none for headless
        /// slides.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_SchedulesNoteAnswers() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;
            var chart = Chart(
                Point(1.0, Note(SimaiNoteType.Tap)),
                Point(2.0, Note(SimaiNoteType.Hold, holdTime: 0.5)),
                Point(3.0, Note(SimaiNoteType.Tap, isMine: true)),
                Point(4.0, Note(SimaiNoteType.Slide)),
                Point(5.0, HeadedSlide(isHeadMine: false, isPathMine: true)));

            await audio.GenerateAnswerSFX(chart, true);

            Assert.That(audio.FirstClockTiming, Is.EqualTo(1f).Within(1e-4f));
            AnswerAt(audio, 0.9f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.False);
            AnswerAt(audio, 1.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True);
            AnswerAt(audio, 2.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True);
            AnswerAt(audio, 2.5f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True);
            AnswerAt(audio, 3.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxMine], Is.True);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.False);
            AnswerAt(audio, 4.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.False, "A headless slide has no answer");
            Assert.That(_rig.SoundRequests[GameplayRig.SfxMine], Is.False, "A headless slide has no answer");
            AnswerAt(audio, 5.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True, "The slide head answers");
            Assert.That(_rig.SoundRequests[GameplayRig.SfxMine], Is.False, "A mine path does not make the head a mine");
        });

        /// <summary>
        /// Checks the answer sounds of the parsed MajSimai 3.0 slide shapes: a head answers once with its own mine flag,
        /// a same-head group and an <c>@</c> head answer once, and slides without a head (<c>?</c>, <c>!</c>) are silent,
        /// as in the 2.x model.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_ParsedSlideShapes_AnswerOnlyForHeads() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;
            var chart = SimaiParser.ParseChart("(120){4},,1-5[8:1],,1?-5[8:1],,1m-5[8:1],,1-5[8:1]m,,1-3[8:1]*-5[8:1],,1@-5[8:1],,1!-5[8:1]b,E");

            await audio.GenerateAnswerSFX(chart, true);

            var schedule = PrivateMember.GetField<object>(audio, "_answerTimingPoints");
            Assert.That(schedule.GetType().GetProperty("Length")!.GetValue(schedule), Is.EqualTo(5), "One answer per slide head, none for headless slides");
            AnswerAt(audio, 0.9f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.False);
            AnswerAt(audio, 1.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True, "1-5[8:1]");
            AnswerAt(audio, 2.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.False, "1?-5[8:1]");
            Assert.That(_rig.SoundRequests[GameplayRig.SfxMine], Is.False, "1?-5[8:1]");
            AnswerAt(audio, 3.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxMine], Is.True, "1m-5[8:1]");
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.False, "1m-5[8:1]");
            AnswerAt(audio, 4.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True, "1-5[8:1]m");
            Assert.That(_rig.SoundRequests[GameplayRig.SfxMine], Is.False, "1-5[8:1]m");
            AnswerAt(audio, 5.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True, "1-3[8:1]*-5[8:1]");
            AnswerAt(audio, 6.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True, "1@-5[8:1]");
            AnswerAt(audio, 7.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.False, "1!-5[8:1]b");
            Assert.That(_rig.SoundRequests[GameplayRig.SfxMine], Is.False, "1!-5[8:1]b");
        });

        /// <summary>Checks that clock sounds precede the chart when it starts within the first measure.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_AddsClocksBeforeEarlyChart() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;
            var xxlb = CreateXxlb();
            PrivateMember.SetField(audio, "_xxlbController", xxlb);

            await audio.GenerateAnswerSFX(Chart(Point(1.0, Note(SimaiNoteType.Tap))), false);

            Assert.That(audio.FirstClockTiming, Is.EqualTo(-2f).Within(1e-4f));
            AnswerAt(audio, -1.99f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswerClock], Is.True);
            Assert.That(xxlb.GetComponent<Image>().sprite, Is.SameAs(xxlb.sprites[1]));
        });

        /// <summary>Checks that clock sounds start with the music when the first measure is empty.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_AddsClocksWithLateChart() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;

            await audio.GenerateAnswerSFX(Chart(Point(5.0, Note(SimaiNoteType.Tap))), false, 2);

            Assert.That(audio.FirstClockTiming, Is.EqualTo(0f).Within(1e-4f));
        });

        /// <summary>Checks that notes closer than one frame share a single answer sound.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_MergesCloseAnswers() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;

            await audio.GenerateAnswerSFX(Chart(Point(1.0, Note(SimaiNoteType.Tap)), Point(1.005, Note(SimaiNoteType.Tap, isMine: true)), Point(2.0, Note(SimaiNoteType.Tap))), true);

            AnswerAt(audio, 1.01f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxMine], Is.True);
            AnswerAt(audio, 1.5f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.False);
            AnswerAt(audio, 2.0f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.True);
        });

        /// <summary>Checks that the schedule only holds the generated answer points.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_ScheduleHasOnePointPerAnswer() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;

            await audio.GenerateAnswerSFX(Chart(Point(1.0, Note(SimaiNoteType.Tap))), true);

            var schedule = PrivateMember.GetField<object>(audio, "_answerTimingPoints");
            Assert.That(schedule.GetType().GetProperty("Length")!.GetValue(schedule), Is.EqualTo(1));
        });

        /// <summary>Checks that an empty chart produces no answer sounds.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_EmptyChartSchedulesNothing() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;

            await audio.GenerateAnswerSFX(SimaiChart.Empty, false);

            AnswerAt(audio, 10f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswer], Is.False);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxAnswerClock], Is.False);
        });

        /// <summary>Checks that the sample-aligned track receives the note answers and only the clocks stay on the frame loop.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_UsesAnswerTrackForNoteAnswers() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;
            var music = new FakeAudioSample("track.mp3", 1f);
            var track = new FakeAudioSample("answer-track", 1f);
            AnswerSoundEvent[]? received = null;
            var receivedFormat = default(AudioTrackFormat);
            audio.AnswerTrackFactory = (events, format, duration, volume, speedChange, preRollSeconds) =>
            {
                received = events.ToArray();
                receivedFormat = format;
                return Task.FromResult<AudioSampleWrap?>(track);
            };

            await audio.GenerateAnswerSFX(Chart(Point(5.0, Note(SimaiNoteType.Tap))), music, 1f, 1f, false, 1);

            Assert.That(audio.AnswerTrack, Is.SameAs(track));
            Assert.That(receivedFormat.SampleRate, Is.EqualTo(48000));
            Assert.That(received!.Select(x => x.Time).ToArray(), Is.EqualTo(new[] { 5.0 }));
            Assert.That(received[0].Kind, Is.EqualTo(AnswerSoundKind.Normal));
            Assert.That(ScheduleLength(audio), Is.EqualTo(1), "Only the clock stays on the frame loop");

            audio.PlayAnswerTrack();
            audio.PauseAnswerTrack();
            audio.SeekAnswerTrack(10.0, 2f);
            audio.StopAnswerTrack();

            Assert.That(track.PlayCount, Is.EqualTo(1));
            Assert.That(track.PauseCount, Is.EqualTo(1));
            Assert.That(track.CurrentSec, Is.EqualTo(5.0).Within(1e-6));
            Assert.That(track.StopCount, Is.EqualTo(1));
        });

        /// <summary>Checks that hold tails answer and that mines use their own sound.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_TrackKeepsHoldTailsAndMines() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;
            var music = new FakeAudioSample("track.mp3", 1f);
            AnswerSoundEvent[]? received = null;
            audio.AnswerTrackFactory = (events, format, duration, volume, speedChange, preRollSeconds) =>
            {
                received = events.ToArray();
                return Task.FromResult<AudioSampleWrap?>(new FakeAudioSample("answer-track", 1f));
            };

            await audio.GenerateAnswerSFX(
                Chart(Point(1.0, Note(SimaiNoteType.Hold, holdTime: 0.5)), Point(2.0, Note(SimaiNoteType.Tap, isMine: true))),
                music,
                1f,
                1f,
                true);

            Assert.That(received!.Select(x => x.Time).ToArray(), Is.EqualTo(new[] { 1.0, 1.5, 2.0 }));
            Assert.That(received.Select(x => x.Kind).ToArray(),
                Is.EqualTo(new[] { AnswerSoundKind.Normal, AnswerSoundKind.Normal, AnswerSoundKind.Mine }));
        });

        /// <summary>Checks that a track that cannot be created falls back to the frame-driven answers.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_FallsBackWhenTrackFails() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;
            var music = new FakeAudioSample("track.mp3", 1f);
            audio.AnswerTrackFactory = (events, format, duration, volume, speedChange, preRollSeconds) =>
                Task.FromResult<AudioSampleWrap?>(null);

            await audio.GenerateAnswerSFX(Chart(Point(1.0, Note(SimaiNoteType.Tap))), music, 1f, 1f, true);

            Assert.That(audio.AnswerTrack, Is.Null);
            Assert.That(ScheduleLength(audio), Is.EqualTo(1));
        });

        /// <summary>Checks that the debug switch keeps the frame-driven path without creating a track.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_LegacySwitchSkipsTrack() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;
            var music = new FakeAudioSample("track.mp3", 1f);
            var called = false;
            _rig.SystemSettings.Debug.LegacyAnswerSound = true;
            audio.AnswerTrackFactory = (events, format, duration, volume, speedChange, preRollSeconds) =>
            {
                called = true;
                return Task.FromResult<AudioSampleWrap?>(new FakeAudioSample("answer-track", 1f));
            };

            await audio.GenerateAnswerSFX(Chart(Point(1.0, Note(SimaiNoteType.Tap))), music, 1f, 1f, true);

            Assert.That(called, Is.False);
            Assert.That(audio.AnswerTrack, Is.Null);
            Assert.That(ScheduleLength(audio), Is.EqualTo(1));
        });

        /// <summary>Checks that a playback speed modifier keeps the frame-driven path because the tempo stream shifts transients.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GenerateAnswerSfx_SpeedModifierKeepsFrameAnswers() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;
            var music = new FakeAudioSample("track.mp3", 1f);
            var called = false;
            audio.AnswerTrackFactory = (events, format, duration, volume, speedChange, preRollSeconds) =>
            {
                called = true;
                return Task.FromResult<AudioSampleWrap?>(new FakeAudioSample("answer-track", 1f));
            };

            await audio.GenerateAnswerSFX(Chart(Point(1.0, Note(SimaiNoteType.Tap))), music, 1.5f, 1f, true);

            Assert.That(called, Is.False);
            Assert.That(audio.AnswerTrack, Is.Null);
            Assert.That(ScheduleLength(audio), Is.EqualTo(1));
        });

        /// <summary>Checks that the answer track is stopped and released when the gameplay audio is cleared.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Clear_DisposesAnswerTrack() => UniTask.ToCoroutine(async () =>
        {
            var audio = _rig.NoteAudio;
            var music = new FakeAudioSample("track.mp3", 1f);
            var track = new FakeAudioSample("answer-track", 1f);
            audio.AnswerTrackFactory = (events, format, duration, volume, speedChange, preRollSeconds) =>
                Task.FromResult<AudioSampleWrap?>(track);

            await audio.GenerateAnswerSFX(Chart(Point(1.0, Note(SimaiNoteType.Tap))), music, 1f, 1f, true);
            Assert.That(audio.AnswerTrack, Is.SameAs(track));

            audio.Clear();

            Assert.That(audio.AnswerTrack, Is.Null);
            Assert.That(track.StopCount, Is.EqualTo(1));
            Assert.That(ScheduleLength(audio), Is.EqualTo(0));
        });

        /// <summary>Checks that destroying the manager frees its singleton.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator OnDestroy_FreesSingleton()
        {
            UnityEngine.Object.Destroy(_rig.NoteAudio.gameObject);
            yield return null;

            Assert.That(Majdata<NoteAudioManager>.IsNull, Is.True);
        }

        /// <summary>Gets the number of points the frame-driven loop still holds.</summary>
        /// <param name="audio">The audio manager.</param>
        /// <returns>The point count.</returns>
        private static int ScheduleLength(NoteAudioManager audio)
        {
            var schedule = PrivateMember.GetField<object>(audio, "_answerTimingPoints");
            return (int)schedule.GetType().GetProperty("Length")!.GetValue(schedule)!;
        }

        /// <summary>Runs the answer schedule for one frame at a chart time.</summary>
        /// <param name="audio">The audio manager.</param>
        /// <param name="time">The chart time.</param>
        private void AnswerAt(NoteAudioManager audio, float time)
        {
            _rig.Controller.ThisFrameSec = time;
            audio.OnPreUpdate();
            audio.OnLateUpdate();
        }

        /// <summary>Asserts that exactly the given sound slots are requested.</summary>
        /// <param name="expected">The requested slot indexes.</param>
        private void AssertRequests(params int[] expected)
        {
            var requests = _rig.SoundRequests;
            for (var i = 0; i < requests.Length; i++)
            {
                Assert.That(requests[i], Is.EqualTo(Array.IndexOf(expected, i) >= 0), $"Sound slot {i}");
            }
        }

        /// <summary>Creates the dancing mascot controller that answer clocks step.</summary>
        /// <returns>The controller.</returns>
        private XxlbAnimationController CreateXxlb()
        {
            var gameObject = _rig.Objects.Create("Xxlb");
            gameObject.SetActive(false);
            gameObject.AddComponent<Image>();
            gameObject.AddComponent<Animator>();
            var controller = gameObject.AddComponent<XxlbAnimationController>();
            controller.sprites = new[]
            {
                TestSkinFactory.CreateSprite(_rig.Objects, "Left"),
                TestSkinFactory.CreateSprite(_rig.Objects, "Center"),
                TestSkinFactory.CreateSprite(_rig.Objects, "Right")
            };
            gameObject.SetActive(true);
            return controller;
        }

        /// <summary>Creates a chart from timing points.</summary>
        /// <param name="points">The timing points.</param>
        /// <returns>The chart.</returns>
        private static SimaiChart Chart(params SimaiTimingPoint[] points)
        {
            return new SimaiChart("1", "Tester", "1,", points);
        }

        /// <summary>Creates a timing point at 120 BPM.</summary>
        /// <param name="timing">The timing in seconds.</param>
        /// <param name="notes">The notes at that timing.</param>
        /// <returns>The timing point.</returns>
        private static SimaiTimingPoint Point(double timing, params SimaiNote[] notes)
        {
            return new SimaiTimingPoint(timing, notes, "1".AsSpan(), bpm: 120f);
        }

        /// <summary>Creates a note. A <see cref="SimaiNoteType.Slide"/> created here has no head.</summary>
        /// <param name="type">The note type.</param>
        /// <param name="holdTime">The hold time in seconds.</param>
        /// <param name="isMine">Whether the note is a mine.</param>
        /// <returns>The note.</returns>
        private static SimaiNote Note(SimaiNoteType type, double holdTime = 0, bool isMine = false)
        {
            return new SimaiNote()
            {
                Type = type,
                HoldTime = holdTime,
                IsMine = isMine
            };
        }

        /// <summary>
        /// Creates a slide with a head in the MajSimai 3.0 shape: a star head <see cref="SimaiNoteType.Tap"/> that lists
        /// the slide in its related notes, followed by the slide.
        /// </summary>
        /// <param name="isHeadMine">Whether the star head is a mine.</param>
        /// <param name="isPathMine">Whether the slide path is a mine.</param>
        /// <returns>The head and the slide, in timing point order.</returns>
        private static SimaiNote[] HeadedSlide(bool isHeadMine, bool isPathMine)
        {
            var slide = new SimaiNote()
            {
                Type = SimaiNoteType.Slide,
                RawContent = "1-5[8:1]",
                IsMine = isPathMine
            };
            var head = new SimaiNote()
            {
                Type = SimaiNoteType.Tap,
                RawContent = "1",
                IsMine = isHeadMine,
                IsStar = true,
                RelatedNotes = new[] { slide }
            };
            return new[] { head, slide };
        }
    }
}
