using System;
using System.Collections;
using System.Linq;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Slide;
using MajdataPlay.Scenes.Game.Notes.Slide.Utils;
using MajdataPlay.Scenes.Game.Parsing.Slide;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Settings;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.Notes.PlayMode.Support;
using NUnit.Framework;
#if GODOT
using Vector3 = Godot.Vector3;
#else
using UnityEngine;
#endif
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Notes.PlayMode
{
    /// <summary>
    /// Drives <see cref="ExtendSlideDrop"/>, the slide built from parsed path metadata: arrows, judge queue, slide result
    /// pose and shape, and a full play-through.
    /// </summary>
    public class ExtendSlideDropTests
    {
        /// <summary>The slide constant used by the generated metadata.</summary>
        private const float SlideConst = 0.2f;

        /// <summary>The gameplay objects of the current test.</summary>
        private GameplayRig _rig = null!;

        /// <summary>Gets the result type cases as result type, expected right-hand flag and expected shape.</summary>
        private static object[] OkTypeCases => new object[]
        {
            new object[] { SlideOkType.StraightL, false, SlideOKShape.Str },
            new object[] { SlideOkType.StraightR, true, SlideOKShape.Str },
            new object[] { SlideOkType.CircleL, false, SlideOKShape.Curv },
            new object[] { SlideOkType.CircleR, true, SlideOKShape.Curv },
            new object[] { SlideOkType.WifiU, false, SlideOKShape.Wifi },
            new object[] { SlideOkType.WifiD, false, SlideOKShape.Wifi }
        };

        /// <summary>Builds the gameplay objects, which load the runtime database with the arrow prefab.</summary>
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
            Assume.That(_rig.Runtime, Is.Not.Null, "The runtime database with the slide arrow prefab is required.");
        }

#endif
        /// <summary>Destroys the gameplay objects and restores the global state.</summary>
        [TearDown]
        public void TearDown()
        {
            _rig.Dispose();
        }

        /// <summary>Checks that Init refuses to run without metadata.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_RequiresMetadata()
        {
            var slide = Spawn();
            yield return null;

            Assert.Throws<InvalidOperationException>(() => slide.Init());
        }

        /// <summary>Checks that Awake creates a hidden star and moves the slide result next to the slide.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Awake_CreatesStarAndDetachesResult()
        {
            var slide = Spawn();
            yield return null;

#if GODOT
            Assert.That(slide.View.Slide!.Star, Is.Not.Null);
            Assert.That(slide.View.Slide!.StarScale, Is.Zero);
            Assert.That(slide.View.Slide!.Bars.Count, Is.EqualTo(0));
            Assert.That(slide.View.Slide!.Result!, Is.Not.Null);
#else
            Assert.That(_rig.SlideStarCount, Is.EqualTo(1));
            Assert.That(_rig.SlideStar(0).localScale, Is.EqualTo(new Vector3(0f, 0f, 1f)));
            Assert.That(slide.transform.childCount, Is.EqualTo(0));
            Assert.That(_rig.SlideParent.GetComponentInChildren<SlideOK>(true), Is.Not.Null);
#endif
        }

        /// <summary>Checks the arrows, judge queue, timings and slide result built from the metadata.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_BuildsSlideFromMetadata()
        {
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false);
            yield return null;

            Assert.That(slide.State, Is.EqualTo(NoteStatus.Inited));
#if GODOT
            Assert.That(slide.View.Slide!.Bars.Count, Is.EqualTo(4));
#else
            Assert.That(slide.transform.childCount, Is.EqualTo(4));
#endif
            Assert.That(slide.SlideLength, Is.EqualTo(5f));
            Assert.That(slide.StartPos, Is.EqualTo(1));
            Assert.That(slide.EndPos, Is.EqualTo(3));
            Assert.That(slide.QueueRemaining, Is.EqualTo(3));
            Assert.That(slide.JudgeTimingWithOffset, Is.EqualTo(1f + (1f - SlideConst)).Within(1e-4f));
            Assert.That(PrivateMember.GetField<float>(slide, "LastWaitTimeSec"), Is.EqualTo(SlideConst).Within(1e-4f));
#if GODOT
            var arrow = slide.View.Slide!.Bars[0];
            Assert.That(arrow.sprite!.ResourceName, Is.EqualTo("Slide"));
#else
            var arrow = slide.transform.GetChild(0).GetComponent<SpriteRenderer>();
            Assert.That(arrow.sprite.name, Is.EqualTo("Slide"));
#endif
            Assert.That(arrow.enabled, Is.False);
            var queue = PrivateMember.GetField<Memory<SlideArea>[]>(slide, "JudgeQueues")[0].ToArray();
            Assert.That(queue[1].IsSkippable, Is.False);
            Assert.That(queue[0].IsSkippable, Is.True);
#if GODOT
            var result = slide.View.Slide!.Result!;
            Assert.That(result.Position.X, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(-Godot.Mathf.RadToDeg(result.Angle), Is.EqualTo(30f).Within(0.01f));
#else
            var result = _rig.SlideParent.GetComponentInChildren<SlideOK>(true);
            Assert.That(result.transform.position.x, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(result.transform.rotation.eulerAngles.z, Is.EqualTo(30f).Within(0.01f));
#endif
        }

        /// <summary>Checks that a conditional last arrow is left out and a two-area queue makes its first area mandatory.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_HandlesConditionalArrowAndShortQueue()
        {
            var areas = new[]
            {
                new ParsingSlideArea(0, 2, SensorArea.A1, null),
                new ParsingSlideArea(3, 5, SensorArea.A3, null)
            };
            var slide = CreateSlide(areas, SlideOkType.StraightL, conditionalLastArrow: true);
            yield return null;

#if GODOT
            Assert.That(slide.View.Slide!.Bars.Count, Is.EqualTo(3));
#else
            Assert.That(slide.transform.childCount, Is.EqualTo(3));
#endif
            var queue = PrivateMember.GetField<Memory<SlideArea>[]>(slide, "JudgeQueues")[0].ToArray();
            Assert.That(queue.Length, Is.EqualTo(2));
            Assert.That(queue[0].IsSkippable, Is.False);
        }

        /// <summary>
        /// Checks that a predefined table replaces the generated one: its areas, skippable flags and constant decide the
        /// judge queue and the judge timing.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_UsesThePredefinedTable()
        {
            var table = SlideTables.FindTableBySlideCode("1K4")!;
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false, predefinedTable: table);
            yield return null;

            var queue = PrivateMember.GetField<Memory<SlideArea>[]>(slide, "JudgeQueues")[0].ToArray();
            Assert.That(queue.Length, Is.EqualTo(4));
            Assert.That(queue[1].IncludedAreas.ToArray(), Is.EqualTo(new[] { SensorArea.B2 }));
            Assert.That(queue[1].IsSkippable, Is.True, "line4 keeps every area skippable");
            Assert.That(slide.QueueRemaining, Is.EqualTo(4));
            Assert.That(slide.JudgeTimingWithOffset, Is.EqualTo(1f + (1f - 0.19f)).Within(1e-4f));
            Assert.That(PrivateMember.GetField<float>(slide, "LastWaitTimeSec"), Is.EqualTo(0.19f).Within(1e-4f));
        }

        /// <summary>Checks that classic mode judges with the classic constant of the predefined table.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_UsesTheClassicConstantOfThePredefinedTable()
        {
            _rig.UserSettings.Judge.Mode = JudgeModeOption.Classic;
            var table = SlideTables.FindTableBySlideCode("1K4")!;
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false, predefinedTable: table);
            yield return null;

            Assert.That(slide.JudgeTimingWithOffset, Is.EqualTo(1f + (1f - 0.2106f)).Within(1e-4f));
        }

        /// <summary>Checks that disabling slide skipping makes every judge area mandatory.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_DisablesSkippingWhenRequested()
        {
            _rig.UserSettings.Game.SlideSkipping = false;
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false);
            yield return null;

            var queue = PrivateMember.GetField<Memory<SlideArea>[]>(slide, "JudgeQueues")[0].ToArray();
            foreach (var area in queue)
            {
                Assert.That(area.IsSkippable, Is.False);
            }
        }

        /// <summary>Checks that destroying the slide disposes the predefined table it owns.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator OnDestroy_DisposesTheTable()
        {
            var table = SlideTables.FindTableBySlideCode("1K4")!;
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false, predefinedTable: table);
            yield return null;

#if GODOT
            slide.Dispose();
#else
            UnityEngine.Object.Destroy(slide.gameObject);
#endif
            yield return null;

            Assert.Throws<ObjectDisposedException>(() => _ = table.JudgeQueue);
        }

        /// <summary>
        /// Checks the state captured for the slide inspector while the slide is played: the generated table, the passed
        /// areas, the pressed sensors of the current area, the hidden arrows and the judgment.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CaptureDebugInfo_TracksPassedAreasAndPressedSensors()
        {
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false);
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            var before = slide.CaptureDebugInfo();
            Assert.That(before.TableName, Is.Empty, "A generated table has no name");
            Assert.That(before.TableConst, Is.EqualTo(SlideConst));
            Assert.That(before.Queues, Has.Length.EqualTo(1));
            Assert.That(before.Queues[0].Name, Is.EqualTo("Judge queue"));
            Assert.That(before.Queues[0].Areas, Has.Length.EqualTo(3));
            Assert.That(before.Queues[0].PassedCount, Is.EqualTo(0));
            Assert.That(before.Queues[0].Areas[1].Sensors, Is.EqualTo(new[] { SensorArea.A2, SensorArea.B2 }));
            Assert.That(before.Queues[0].Areas[1].ArrowProgressWhenOn, Is.EqualTo(2));
            Assert.That(before.Queues[0].Areas[1].ArrowProgressWhenFinished, Is.EqualTo(3));
            Assert.That(before.ArrowPositions, Has.Length.EqualTo(4));
            Assert.That(before.HiddenArrowCount, Is.EqualTo(0));
            Assert.That(before.IsJudged, Is.False);

            Press(1f, SensorArea.A1);
            Press(1.3f, SensorArea.B2);
            var during = slide.CaptureDebugInfo();
            Assert.That(during.Queues[0].PassedCount, Is.EqualTo(1));
            Assert.That(during.Queues[0].Areas[1].IsOn, Is.True);
            Assert.That(during.Queues[0].Areas[1].SensorStatuses, Is.EqualTo(new[] { SwitchStatus.Off, SwitchStatus.On }));
            Assert.That(during.HiddenArrowCount, Is.EqualTo(2));
            Assert.That(during.IsCheckable, Is.True);

            Press(1.6f, SensorArea.A3);
            for (var frame = 1; frame <= 3; frame++)
            {
                _rig.Step(1.6f + (frame / 60f));
            }
            var after = slide.CaptureDebugInfo();
            Assert.That(after.Queues[0].PassedCount, Is.EqualTo(3));
            Assert.That(after.IsJudged, Is.True);
            Assert.That(after.JudgeDiffMSec, Is.LessThan(0f), "Finishing before the judge timing is fast");
            Assert.That(after.IsDJAutoEnabled, Is.False);
            Assert.That(after.DJAutoTouchFrame, Is.EqualTo(-1));
            Assert.That(after.DJAutoTouches, Is.Empty);
        }

        /// <summary>
        /// Checks that the state captured for the slide inspector holds the touches of the latest DJAuto run: every touch
        /// lies on the path no further than one frame past the DJAuto progress, and reports its radius rounded up to whole
        /// sampling rings.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CaptureDebugInfo_RecordsTheLatestDJAutoTouches()
        {
            _rig.Controller.SetMods(AutoplayModeOption.DJAuto_TouchPanel_First);
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false);
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            var before = slide.CaptureDebugInfo();
            Assert.That(before.IsDJAutoEnabled, Is.True);
            Assert.That(before.AutoplayMode, Is.EqualTo(AutoplayModeOption.DJAuto_TouchPanel_First));
            Assert.That(before.DJAutoTouchFrame, Is.EqualTo(-1), "DJAuto does not run before the star starts");
            Assert.That(before.DJAutoTouches, Is.Empty);

            for (var frame = 0; frame <= 30; frame++)
            {
                _rig.Step(1f + (frame / 60f));
            }
            var info = slide.CaptureDebugInfo();

#if GODOT
            Assert.That(info.DJAutoTouchFrame, Is.EqualTo((int)Godot.Engine.GetProcessFrames()));
#else
            Assert.That(info.DJAutoTouchFrame, Is.EqualTo(Time.frameCount));
#endif
            Assert.That(info.DJAutoplayProgress, Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(info.DJAutoTouches, Is.Not.Empty);
            var start = NoteHelper.GetTapPosition(1, 4.8f);
            var end = NoteHelper.GetTapPosition(3, 4.8f);
            var path = end - start;
            foreach (var touch in info.DJAutoTouches)
            {
                Assert.That(touch.Radius, Is.EqualTo(0.3f));
                Assert.That(touch.SampledRadius, Is.EqualTo(0.375f).Within(1e-6f), "0.3 rounds up to three rings of 0.125");
                var offset = touch.Position - start;
#if GODOT
                var along = offset.Dot(path) / path.LengthSquared();
#else
                var along = Vector3.Dot(offset, path) / path.sqrMagnitude;
#endif
                // DJAuto 在进度越过当前进度后还会再按一次，然后才把进度截断，所以最后一个触摸最多超前一帧的进度
                Assert.That(along, Is.InRange(0f, info.DJAutoplayProgress + (1f / 60f)));
#if GODOT
                Assert.That(touch.Position.DistanceTo(start + (path * along)), Is.LessThan(1e-4f), "The touch lies on the path");
#else
                Assert.That(Vector3.Distance(touch.Position, start + (path * along)), Is.LessThan(1e-4f), "The touch lies on the path");
#endif
            }
        }

        /// <summary>
        /// Checks that DJAuto keeps moving after a long frame leaves it far behind the star: it moves at most 0.2 of the
        /// path in that frame and catches up over the next frames, instead of stopping for the rest of the slide.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator DJAutoplay_CatchesUpAfterALongFrame()
        {
            _rig.Controller.SetMods(AutoplayModeOption.DJAuto_TouchPanel_First);
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false);
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            // 前两帧让滑条进入 Running，第三帧 DJAuto 才开始按
            for (var frame = 0; frame <= 2; frame++)
            {
                _rig.Step(1f + (frame / 60f));
            }
            var beforeLongFrame = slide.CaptureDebugInfo().DJAutoplayProgress;
            Assume.That(beforeLongFrame, Is.GreaterThan(0f), "DJAuto has started");

            // 4 个箭头的滑条 DJAutoplayRatio 为 5/14，0.77 的差距使单步超过每帧 0.2 的上限
            _rig.Step(1.8f);
            Assert.That(slide.CaptureDebugInfo().DJAutoplayProgress, Is.EqualTo(beforeLongFrame + 0.2f).Within(1e-4f));

            for (var frame = 1; frame <= 5; frame++)
            {
                _rig.Step(1.8f + (frame / 60f));
            }
            Assert.That(slide.CaptureDebugInfo().DJAutoplayProgress, Is.EqualTo(0.8f + (5f / 60f)).Within(1e-4f), "DJAuto has caught up with the star");
        }

        /// <summary>
        /// Checks that the state captured for the slide inspector marks where the star is at the judge timing: the share
        /// of the path the slide constant leaves before the end, where the star movement places the star in that frame.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CaptureDebugInfo_MarksTheStarAtTheJudgeTiming()
        {
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false);
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            var info = slide.CaptureDebugInfo();

            Assert.That(info.HasJudgeTiming, Is.True);
            Assert.That(info.JudgeFrameProgress, Is.EqualTo(1f - SlideConst).Within(1e-5f));
            Assert.That(info.JudgeFrameStarPositions, Has.Length.EqualTo(1));
            var start = NoteHelper.GetTapPosition(1, 4.8f);
            var end = NoteHelper.GetTapPosition(3, 4.8f);
#if GODOT
            var expected = start.Lerp(end, 1f - SlideConst);
            Assert.That(info.JudgeFrameStarPositions[0].DistanceTo(expected), Is.LessThan(1e-4f));
#else
            var expected = Vector3.Lerp(start, end, 1f - SlideConst);
            Assert.That(Vector2.Distance(info.JudgeFrameStarPositions[0], expected), Is.LessThan(1e-4f));
#endif

            _rig.Step(0.6f);
            _rig.Step(1.1f);
            _rig.Step(1f + (1f - SlideConst));
#if GODOT
            var star = slide.View.Slide!.Star;
#else
            var star = PrivateMember.GetField<Memory<Transform?>>(slide, "StarTransforms").Span[0];
#endif
            Assert.That(star, Is.Not.Null);
#if GODOT
            Assert.That(slide.DisplayPosition.DistanceTo(info.JudgeFrameStarPositions[0]), Is.LessThan(1e-4f), "The star is there at the judge timing");
#else
            Assert.That(Vector2.Distance(star!.position, info.JudgeFrameStarPositions[0]), Is.LessThan(1e-4f), "The star is there at the judge timing");
#endif
        }

        /// <summary>
        /// Checks that the star skips the conditional last arrow, like the star of a prefab slide, so that the judge frame
        /// of a predefined table lands where it does on the prefab slide.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CaptureDebugInfo_StarSkipsTheConditionalLastArrow()
        {
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: true);
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            var info = slide.CaptureDebugInfo();

            // 6 个等距 pose 去掉倒数第二个后剩 5 个星星点：0.8 的进度落在 pose 3 与 pose 5 之间的 20% 处
            var start = NoteHelper.GetTapPosition(1, 4.8f);
            var end = NoteHelper.GetTapPosition(3, 4.8f);
#if GODOT
            var expected = start.Lerp(end, (3f + (0.2f * 2f)) / 5f);
            Assert.That(info.JudgeFrameStarPositions[0].DistanceTo(expected), Is.LessThan(1e-4f));
#else
            var expected = Vector3.Lerp(start, end, (3f + (0.2f * 2f)) / 5f);
            Assert.That(Vector2.Distance(info.JudgeFrameStarPositions[0], expected), Is.LessThan(1e-4f));
#endif
        }

        /// <summary>
        /// Checks that the star follows the star poses of the metadata instead of the arrows, so that it passes a joint of
        /// a connection slide that has no arrow.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CaptureDebugInfo_StarFollowsTheStarPoses()
        {
            var slide = Spawn();
            var start = NoteHelper.GetTapPosition(1, 4.8f);
            var end = NoteHelper.GetTapPosition(3, 4.8f);
            var arrowPoses = new SlidePose[6];
            for (var i = 0; i < arrowPoses.Length; i++)
            {
#if GODOT
                var position = start.Lerp(end, i / 5f);
                arrowPoses[i] = new SlidePose(position.X, position.Y, -90f, i);
#else
                var position = Vector3.Lerp(start, end, i / 5f);
                arrowPoses[i] = new SlidePose(position.x, position.y, -90f, i);
#endif
            }
            // 星星在第 2、3 个箭头之间多经过一个没有箭头的连接点
            var joint = new SlidePose(0f, 0f, -90f, 2.5f);
            var starPoses = new[] { arrowPoses[0], arrowPoses[1], arrowPoses[2], joint, arrowPoses[3], arrowPoses[4], arrowPoses[5] };
            slide.Metadata = new ExtendSlideMetadata(ThreeAreas(),
                                                     0.5f,
                                                     3f,
                                                     arrowPoses,
                                                     starPoses,
                                                     false,
                                                     new SlidePose(0.5f, 0.5f, 30f, 1f),
                                                     SlideOkType.StraightL,
                                                     SlideFlag.None);
            slide.Timing = 0.5f;
            slide.StartTiming = 1f;
            slide.Length = 1f;
            slide.Speed = 7.5f;
            slide.Init();
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            var info = slide.CaptureDebugInfo();

#if GODOT
            Assert.That(slide.View.Slide!.Bars.Count, Is.EqualTo(4), "The joint is not an arrow");
#else
            Assert.That(slide.transform.childCount, Is.EqualTo(4), "The joint is not an arrow");
#endif
            Assert.That(PrivateMember.GetField<MajdataPlay.Buffers.PooledList<Vector3>>(slide, "StarPositions"), Has.Count.EqualTo(7));
            // 7 个星星点、0.5 的进度正好落在第 4 个点，也就是连接点
#if GODOT
            Assert.That(info.JudgeFrameStarPositions[0].Length(), Is.LessThan(1e-4f));
#else
            Assert.That(Vector2.Distance(info.JudgeFrameStarPositions[0], Vector2.zero), Is.LessThan(1e-4f));
#endif
        }

        /// <summary>Checks that the captured state names the predefined table and its constants.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CaptureDebugInfo_ReportsThePredefinedTable()
        {
            var table = SlideTables.FindTableBySlideCode("1K4")!;
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false, predefinedTable: table);
            yield return null;

            var info = slide.CaptureDebugInfo();

            Assert.That(info.TableName, Is.EqualTo("line4"));
            Assert.That(info.TableConst, Is.EqualTo(0.19f));
            Assert.That(info.TableClassicConst, Is.EqualTo(0.2106f));
            Assert.That(info.Queues[0].Areas.Select(x => x.Sensors[0]), Is.EqualTo(new[] { SensorArea.A1, SensorArea.B2, SensorArea.B3, SensorArea.A4 }));
        }

        /// <summary>Checks the slide result shape and facing for every result type.</summary>
        /// <param name="testCase">The result type, the expected right-hand flag and the expected shape.</param>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_MapsResultType([ValueSource(nameof(OkTypeCases))] object[] testCase)
        {
            var slide = CreateSlide(ThreeAreas(), (SlideOkType)testCase[0], conditionalLastArrow: false);
            yield return null;

#if GODOT
            var result = slide.View.Slide!.Result!;
#else
            var result = _rig.SlideParent.GetComponentInChildren<SlideOK>(true);
#endif
            Assert.That(slide.IsJustR, Is.EqualTo((bool)testCase[1]));
            Assert.That(result.Shape, Is.EqualTo((SlideOKShape)testCase[2]));
        }

        /// <summary>Plays the slide over its sensors and checks the judgment and the reported result.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Play_SlidingOverSensorsFinishesSlide()
        {
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false);
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            Press(1f, SensorArea.A1);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxSlide], Is.True);
            Press(1.3f, SensorArea.B2);
#if GODOT
            Assert.That(slide.View.Slide!.Bars[1].enabled, Is.False);
#else
            Assert.That(slide.transform.GetChild(1).GetComponent<SpriteRenderer>().enabled, Is.False);
#endif
            Press(1.6f, SensorArea.A3);
            Assert.That(slide.IsFinished, Is.True);

            for (var frame = 1; frame <= 15; frame++)
            {
                _rig.Step(1.6f + (frame / 60f));
            }

            Assert.That(slide.State, Is.EqualTo(NoteStatus.End));
            Assert.That(_rig.Counter.JudgeStats.SlideCriticalCount, Is.EqualTo(1));
        }

        /// <summary>Checks that the star of an extend slide is hidden together with the slide when it ends.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator End_HidesStar()
        {
            var slide = CreateSlide(ThreeAreas(), SlideOkType.StraightL, conditionalLastArrow: false);
#if GODOT
            var star = slide.View.Slide!.Star;
#else
            var star = _rig.SlideStar(0).GetComponent<SpriteRenderer>();
#endif
            yield return null;

            Assert.That(star.enabled, Is.False);
            PrivateMember.Invoke(slide, "End");

            Assert.That(star.enabled, Is.False);
        }

        /// <summary>Spawns an extend slide.</summary>
        /// <returns>The slide.</returns>
        private ExtendSlideDrop Spawn()
        {
#if GODOT
            return _rig.SpawnSlide<ExtendSlideDrop>();
#else
            return _rig.SpawnSlide<ExtendSlideDrop>(NoteTemplates.ExtendSlide(_rig.Templates, _rig.StarTemplate));
#endif
        }

        /// <summary>Spawns, configures and initializes an extend slide from generated metadata.</summary>
        /// <param name="areas">The judge areas.</param>
        /// <param name="okType">The slide result type.</param>
        /// <param name="conditionalLastArrow">Whether the second to last arrow is conditional.</param>
        /// <param name="predefinedTable">The predefined judge table, or null to generate the table from the areas.</param>
        /// <returns>The slide.</returns>
        private ExtendSlideDrop CreateSlide(ParsingSlideArea[] areas,
                                            SlideOkType okType,
                                            bool conditionalLastArrow,
                                            SlideTable? predefinedTable = null)
        {
            var slide = Spawn();
            var start = NoteHelper.GetTapPosition(1, 4.8f);
            var end = NoteHelper.GetTapPosition(3, 4.8f);
            var poses = new SlidePose[6];
            for (var i = 0; i < poses.Length; i++)
            {
#if GODOT
                var position = start.Lerp(end, i / 5f);
                poses[i] = new SlidePose(position.X, position.Y, -90f, i);
#else
                var position = Vector3.Lerp(start, end, i / 5f);
                poses[i] = new SlidePose(position.x, position.y, -90f, i);
#endif
            }
            slide.Metadata = new ExtendSlideMetadata(areas,
                                                     SlideConst,
                                                     3f,
                                                     poses,
                                                     conditionalLastArrow,
                                                     new SlidePose(0.5f, 0.5f, 30f, 1f),
                                                     okType,
                                                     SlideFlag.None);
            slide.PredefinedTable = predefinedTable;
            slide.Timing = 0.5f;
            slide.StartTiming = 1f;
            slide.Length = 1f;
            slide.Speed = 7.5f;
            slide.Init();
            return slide;
        }

        /// <summary>Creates a three-area queue from key 1 over the second key to key 3.</summary>
        /// <returns>The judge areas.</returns>
        private static ParsingSlideArea[] ThreeAreas()
        {
            return new[]
            {
                new ParsingSlideArea(0, 1, SensorArea.A1, null),
                new ParsingSlideArea(2, 3, SensorArea.A2, SensorArea.B2),
                new ParsingSlideArea(4, 5, SensorArea.A3, null)
            };
        }

        /// <summary>Releases every sensor and presses the given one for one frame.</summary>
        /// <param name="time">The frame time.</param>
        /// <param name="area">The pressed sensor.</param>
        private void Press(float time, SensorArea area)
        {
            _rig.ClearInput();
            _rig.SetSensor(area, SwitchStatus.Off, SwitchStatus.On);
            _rig.Step(time);
        }
    }
}
