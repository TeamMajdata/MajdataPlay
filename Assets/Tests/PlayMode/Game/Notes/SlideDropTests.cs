using System.Collections;
using System.Text.RegularExpressions;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Slide;
using MajdataPlay.Settings;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.Notes.PlayMode.Support;
using NUnit.Framework;
#if GODOT
using Quaternion = Godot.Quaternion;
#else
using UnityEngine;
#endif
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Notes.PlayMode
{
    /// <summary>
    /// Drives <see cref="SlideDrop"/> through the slide updater: table lookup and end positions, initialization, skins,
    /// fade-in, the star animation, sensor play, too-late misses, autoplay, mines and connection slides.
    /// </summary>
    public class SlideDropTests
    {
        /// <summary>The line3 slide constant.</summary>
        private const float Line3Const = 0.182f;

        /// <summary>The gameplay objects of the current test.</summary>
        private GameplayRig _rig = null!;

        /// <summary>Gets the slide types with their expected end key and slide result shape.</summary>
        private static object[] TypeCases => new object[]
        {
            new object[] { "line3", 3, SlideOKShape.Str },
            new object[] { "line4", 4, SlideOKShape.Str },
            new object[] { "line5", 5, SlideOKShape.Str },
            new object[] { "line6", 6, SlideOKShape.Str },
            new object[] { "line7", 7, SlideOKShape.Str },
            new object[] { "circle1", 2, SlideOKShape.Curv },
            new object[] { "circle2", 3, SlideOKShape.Curv },
            new object[] { "circle3", 4, SlideOKShape.Curv },
            new object[] { "circle4", 5, SlideOKShape.Curv },
            new object[] { "circle5", 6, SlideOKShape.Curv },
            new object[] { "circle6", 7, SlideOKShape.Curv },
            new object[] { "circle7", 8, SlideOKShape.Curv },
            new object[] { "circle8", 1, SlideOKShape.Curv },
            new object[] { "v1", 1, SlideOKShape.Str },
            new object[] { "v2", 2, SlideOKShape.Str },
            new object[] { "v3", 3, SlideOKShape.Str },
            new object[] { "v4", 4, SlideOKShape.Str },
            new object[] { "v6", 6, SlideOKShape.Str },
            new object[] { "v7", 7, SlideOKShape.Str },
            new object[] { "v8", 8, SlideOKShape.Str },
            new object[] { "ppqq1", 1, SlideOKShape.Str },
            new object[] { "ppqq2", 2, SlideOKShape.Str },
            new object[] { "ppqq3", 3, SlideOKShape.Str },
            new object[] { "ppqq4", 4, SlideOKShape.Str },
            new object[] { "ppqq5", 5, SlideOKShape.Str },
            new object[] { "ppqq6", 6, SlideOKShape.Str },
            new object[] { "ppqq7", 7, SlideOKShape.Str },
            new object[] { "ppqq8", 8, SlideOKShape.Str },
            new object[] { "pq1", 1, SlideOKShape.Str },
            new object[] { "pq2", 2, SlideOKShape.Str },
            new object[] { "pq3", 3, SlideOKShape.Str },
            new object[] { "pq4", 4, SlideOKShape.Str },
            new object[] { "pq5", 5, SlideOKShape.Str },
            new object[] { "pq6", 6, SlideOKShape.Str },
            new object[] { "pq7", 7, SlideOKShape.Str },
            new object[] { "pq8", 8, SlideOKShape.Str },
            new object[] { "s", 5, SlideOKShape.Str },
            new object[] { "L2", 2, SlideOKShape.Str },
            new object[] { "L3", 3, SlideOKShape.Str },
            new object[] { "L4", 4, SlideOKShape.Str },
            new object[] { "L5", 5, SlideOKShape.Str }
        };

        /// <summary>Gets the skin cases as break, each and mine flags with the expected bar and star sprite names.</summary>
        private static object[] SkinCases => new object[]
        {
            new object[] { false, false, false, "Slide", "Star", false },
            new object[] { false, true, false, "Slide_Each", "Star_Each", false },
            new object[] { true, false, false, "Slide_Break", "Star_Break", true },
            new object[] { true, true, false, "Slide_Break", "Star_Break", true },
            new object[] { false, false, true, "Slide_Mine", "Star_Mine", false },
            new object[] { true, false, true, "Slide_Break_Mine", "Star_Break_Mine", true }
        };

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

        /// <summary>Checks that Awake loads the slide table, the end key and the slide result shape of every slide type.</summary>
        /// <param name="testCase">The slide type, the expected end key and the expected result shape.</param>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Awake_ResolvesTypeInformation([ValueSource(nameof(TypeCases))] object[] testCase)
        {
#if GODOT
            var slide = _rig.SpawnNative((string)testCase[0]);
#else
            var slide = _rig.SpawnSlide<SlideDrop>(_rig.CreateSlideTemplate((string)testCase[0]));
#endif
            yield return null;

            Assert.That(slide.EndPos, Is.EqualTo((int)testCase[1]));
#if GODOT
            Assert.That(slide.View.Slide!.Result!.Shape, Is.EqualTo((SlideOKShape)testCase[2]));
#else
            Assert.That(slide.transform.GetComponentInChildren<SlideOK>(true).Shape, Is.EqualTo((SlideOKShape)testCase[2]));
#endif
            Assert.That(slide.SlideType, Is.EqualTo((string)testCase[0]));
        }

        /// <summary>Checks that an unknown slide type fails during Awake.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Awake_RejectsUnknownSlideType()
        {
#if GODOT
            Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() => _rig.SpawnNative("unknown"));
#else
            LogAssert.Expect(LogType.Exception, new Regex("Slide table of \"unknown\" is not found"));

            _rig.SpawnSlide<SlideDrop>(_rig.CreateSlideTemplate("unknown"));
#endif
            yield return null;
        }

        /// <summary>Checks that Awake creates a hidden star, hides the bars and finds the slide result.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Awake_PreparesStarBarsAndResult()
        {
#if GODOT
            var slide = _rig.SpawnNative("line3");
#else
            var slide = _rig.SpawnSlide<SlideDrop>(_rig.CreateSlideTemplate("line3"));
#endif
            yield return null;

#if GODOT
            Assert.That(slide.View.Slide!.Star, Is.Not.Null);
            Assert.That(slide.View.Slide!.StarScale, Is.Zero);
            Assert.That(slide.View.Slide!.Star.enabled, Is.False);
            Assert.That(slide.SlideLength, Is.EqualTo(14f), "The serialized line3 has thirteen bars and one judgment child");
            Assert.That(slide.View.Slide!.Bars[0].enabled, Is.False);
#else
            Assert.That(_rig.SlideStarCount, Is.EqualTo(1));
            Assert.That(_rig.SlideStar(0).localScale, Is.EqualTo(new Vector3(0f, 0f, 1f)));
            Assert.That(_rig.SlideStar(0).GetComponent<SpriteRenderer>().enabled, Is.False);
            Assert.That(slide.SlideLength, Is.EqualTo(13f));
            Assert.That(slide.transform.GetChild(0).GetComponent<SpriteRenderer>().enabled, Is.False);
#endif
            Assert.That(slide.Active, Is.False);
            Assert.That(slide.State, Is.EqualTo(NoteStatus.Start));
        }

        /// <summary>Checks the timings, rotation and slide result placement set up by Init.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_ComputesTimingsAndRotation()
        {
            var slide = CreateSlide(startPos: 3);
            yield return null;

            Assert.That(slide.State, Is.EqualTo(NoteStatus.Inited));
#if GODOT
            Assert.That(Godot.Mathf.PosMod(slide.RotationDegrees, 360f), Is.EqualTo(270f).Within(0.01f));
#else
            Assert.That(slide.transform.rotation.eulerAngles.z, Is.EqualTo(270f).Within(0.01f));
#endif
            Assert.That(slide.JudgeTimingWithOffset, Is.EqualTo(1f + (1f - Line3Const)).Within(1e-4f));
            Assert.That(PrivateMember.GetField<float>(slide, "LastWaitTimeSec"), Is.EqualTo(Line3Const).Within(1e-4f));
            Assert.That(PrivateMember.GetField<float>(slide, "FadeInTiming"), Is.EqualTo(0.5f - (3.926913f / 7.5f)).Within(1e-4f));
            Assert.That(PrivateMember.GetField<float>(slide, "FadeInCompletedTiming"), Is.EqualTo(0.45f).Within(1e-4f));
            Assert.That(slide.ArriveTiming, Is.EqualTo(2f));
#if GODOT
            Assert.That(slide.View.Slide!.Result, Is.Not.Null);
#else
            Assert.That(slide.transform.GetComponentInChildren<SlideOK>(true), Is.Null);
#endif
            Assert.That(slide.QueueRemaining, Is.EqualTo(3));
#if GODOT
            var resultSprite = slide.View.Slide!.Result!.Texture!;
            Assert.That(resultSprite.ResourceName, Is.EqualTo("Just[4]"));
#else
            var resultSprite = _rig.SlideParent.GetComponentInChildren<SlideOK>(true).GetComponent<SpriteRenderer>().sprite;
            Assert.That(resultSprite.name, Is.EqualTo("Just[4]"));
#endif

            slide.Init();
            Assert.That(slide.State, Is.EqualTo(NoteStatus.Inited));
        }

        /// <summary>Checks the mirrored layout, the right-hand result sprite and the classic constant.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_MirroredClassicSlide()
        {
            _rig.UserSettings.Judge.Mode = JudgeModeOption.Classic;
            _rig.UserSettings.Judge.OffsetUnit = OffsetUnitOption.Second;
            _rig.UserSettings.Game.SlideFadeInOffset = 0.1f;
            var slide = CreateSlide(startPos: 2, isMirror: true, isJustR: true);
            yield return null;

#if GODOT
            Assert.That(slide.View.Slide!.Bars[0].localScale.X, Is.LessThan(0f));
            Assert.That(Godot.Mathf.PosMod(slide.RotationDegrees, 360f), Is.EqualTo(270f).Within(0.01f));
#else
            Assert.That(slide.transform.localScale, Is.EqualTo(new Vector3(-1f, 1f, 1f)));
            Assert.That(slide.transform.rotation.eulerAngles.z, Is.EqualTo(270f).Within(0.01f));
#endif
            Assert.That(slide.JudgeTimingWithOffset, Is.EqualTo(1f + (1f - 0.2106f)).Within(1e-4f));
            Assert.That(PrivateMember.GetField<float>(slide, "FadeInTiming"), Is.EqualTo(0.6f - (3.926913f / 7.5f)).Within(1e-4f));
#if GODOT
            var result = slide.View.Slide!.Result!;
#else
            var result = _rig.SlideParent.GetComponentInChildren<SlideOK>(true);
#endif
            Assert.That(result.IsClassic, Is.True);
#if GODOT
            Assert.That(result.Texture!.ResourceName, Is.EqualTo("Just[1]"));
#else
            Assert.That(result.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo("Just[1]"));
#endif
        }

        /// <summary>Checks the frame based fade-in offset.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_ConvertsFrameFadeInOffset()
        {
            _rig.UserSettings.Game.SlideFadeInOffset = 6f;
            var slide = CreateSlide();
            yield return null;

            Assert.That(PrivateMember.GetField<float>(slide, "FadeInTiming"), Is.EqualTo(0.6f - (3.926913f / 7.5f)).Within(1e-4f));
        }

        /// <summary>Checks the bar, star and material choices for every slide variant.</summary>
        /// <param name="testCase">
        /// The break, each and mine flags followed by the expected bar and star sprite names and whether the star uses the
        /// break material.
        /// </param>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoadSkin_PicksSpritesForVariant([ValueSource(nameof(SkinCases))] object[] testCase)
        {
            var slide = CreateSlide(isBreak: (bool)testCase[0], isEach: (bool)testCase[1], isMine: (bool)testCase[2]);
            yield return null;

#if GODOT
            var bar = slide.View.Slide!.Bars[0];
            var star = slide.View.Slide!.Star;
            Assert.That(bar.sprite!.ResourceName, Is.EqualTo((string)testCase[3]));
            Assert.That(bar.color.A, Is.EqualTo(0f));
            Assert.That(star.sprite!.ResourceName, Is.EqualTo((string)testCase[4]));
            Assert.That(star.sharedMaterial == GodotPlayer.NoteMaterial.Break, Is.EqualTo((bool)testCase[5]));
#else
            var bar = slide.transform.GetChild(0).GetComponent<SpriteRenderer>();
            var star = _rig.SlideStar(0).GetComponent<SpriteRenderer>();
            Assert.That(bar.sprite.name, Is.EqualTo((string)testCase[3]));
            Assert.That(bar.color.a, Is.EqualTo(0f));
            Assert.That(star.sprite.name, Is.EqualTo((string)testCase[4]));
            Assert.That(star.sharedMaterial == _rig.BreakMaterial, Is.EqualTo((bool)testCase[5]));
#endif
        }

        /// <summary>Checks that the state captured for the slide inspector shows the prefab table and its arrows.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CaptureDebugInfo_ReportsThePrefabTable()
        {
            var slide = CreateSlide();
            yield return null;

            var info = slide.CaptureDebugInfo();

            Assert.That(info.TableName, Is.EqualTo("line3"));
            Assert.That(info.TableConst, Is.EqualTo(Line3Const));
            Assert.That(info.Queues, Has.Length.EqualTo(1));
            Assert.That(info.Queues[0].Areas, Has.Length.EqualTo(3));
            Assert.That(info.Queues[0].Areas[1].Sensors, Is.EqualTo(new[] { SensorArea.A2, SensorArea.B2 }));
            Assert.That(info.Queues[0].Areas[1].IsSkippable, Is.False);
#if GODOT
            Assert.That(info.ArrowPositions, Has.Length.EqualTo(13), "The real line3 prefab contains thirteen bars");
#else
            Assert.That(info.ArrowPositions, Has.Length.EqualTo(12));
#endif
        }

        /// <summary>
        /// Checks that the state captured for the slide inspector marks where the star is at the judge timing, where the
        /// star movement places the star in that frame.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CaptureDebugInfo_MarksTheStarAtTheJudgeTiming()
        {
            var slide = CreateSlide();
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            var info = slide.CaptureDebugInfo();

            Assert.That(info.HasJudgeTiming, Is.True);
            Assert.That(info.JudgeFrameProgress, Is.EqualTo(1f - Line3Const).Within(1e-5f));
            Assert.That(info.JudgeFrameStarPositions, Has.Length.EqualTo(1));

            _rig.Step(0.6f);
            _rig.Step(1.1f);
            _rig.Step(1f + (1f - Line3Const));
#if GODOT
            var star = slide.View.Slide!.Star;
#else
            var star = PrivateMember.GetField<System.Memory<Transform?>>(slide, "StarTransforms").Span[0];
#endif
            Assert.That(star, Is.Not.Null);
#if GODOT
            Assert.That(slide.DisplayPosition.DistanceTo(info.JudgeFrameStarPositions[0]), Is.LessThan(1e-4f), "The star is there at the judge timing");
#else
            Assert.That(Vector2.Distance(star!.position, info.JudgeFrameStarPositions[0]), Is.LessThan(1e-4f), "The star is there at the judge timing");
#endif
        }

        /// <summary>
        /// Checks that only the end part of a connection slide, which judges the whole group, marks the star at the judge
        /// timing.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CaptureDebugInfo_MarksTheJudgeFrameOnTheConnectionEnd()
        {
            var head = CreateSlide(initialize: false);
            var tail = CreateSlide(startPos: 3, initialize: false);
            head.ConnectInfo = new ConnSlideInfo()
            {
                IsGroupPart = true,
                IsGroupPartHead = true,
                TotalJudgeQueueLen = 6,
                StartTiming = 1f
            };
            tail.ConnectInfo = new ConnSlideInfo()
            {
                IsGroupPart = true,
                IsGroupPartEnd = true,
                TotalJudgeQueueLen = 6,
                StartTiming = 1f,
                Parent = head
            };
            head.Init();
            tail.Init();
            yield return null;

            var headInfo = head.CaptureDebugInfo();
            var tailInfo = tail.CaptureDebugInfo();

            Assert.That(headInfo.HasJudgeTiming, Is.False);
            Assert.That(headInfo.JudgeFrameStarPositions, Is.Empty);
            Assert.That(tailInfo.HasJudgeTiming, Is.True);
            Assert.That(tailInfo.JudgeFrameProgress, Is.EqualTo(1f - tailInfo.TableConst).Within(1e-5f));
            Assert.That(tailInfo.JudgeFrameStarPositions, Has.Length.EqualTo(1));
        }

        /// <summary>Checks that disabling slide skipping makes every judge area mandatory.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Init_DisablesSkippingWhenRequested()
        {
            _rig.UserSettings.Game.SlideSkipping = false;
            var slide = CreateSlide();
            yield return null;

            var queue = PrivateMember.GetField<System.Memory<SlideArea>[]>(slide, "JudgeQueues")[0];
            foreach (var area in queue.ToArray())
            {
                Assert.That(area.IsSkippable, Is.False);
            }
        }

        /// <summary>Checks the star fade-in, scaling, travel and arrival.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator OnUpdate_AnimatesStar()
        {
            var slide = CreateSlide();
#if GODOT
            var star = slide.View.Slide!;
            var starRenderer = star.Star;
#else
            var star = _rig.SlideStar(0);
            var starRenderer = star.GetComponent<SpriteRenderer>();
#endif
            yield return null;

            UpdateAt(slide, 0.4f);
            Assert.That(slide.State, Is.EqualTo(NoteStatus.Inited));
            Assert.That(starRenderer.enabled, Is.False);

            UpdateAt(slide, 0.75f);
            Assert.That(slide.State, Is.EqualTo(NoteStatus.Scaling));
            Assert.That(starRenderer.enabled, Is.True);
#if GODOT
            Assert.That(star.StarAlpha, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(star.StarScale, Is.EqualTo(1f).Within(1e-4f));
#else
            Assert.That(starRenderer.color.a, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(star.localScale.x, Is.EqualTo(1f).Within(1e-4f));
#endif

            UpdateAt(slide, 1.5f);
            Assert.That(slide.State, Is.EqualTo(NoteStatus.Running));
#if GODOT
            Assert.That(star.StarScale, Is.EqualTo(1.5f));
            Assert.That(star.StarAlpha, Is.EqualTo(1f));
#else
            Assert.That(star.localScale.x, Is.EqualTo(1.5f));
            Assert.That(starRenderer.color.a, Is.EqualTo(1f));
#endif

            UpdateAt(slide, 2.1f);
            Assert.That(slide.State, Is.EqualTo(NoteStatus.Arrived));
            var end = MajdataPlay.Scenes.Game.Utils.NoteHelper.GetTapPosition(3, 4.8f);
#if GODOT
            Assert.That(star.Star.localPosition.X, Is.EqualTo(end.X).Within(1e-3f));
            Assert.That(star.Star.localPosition.Y, Is.EqualTo(end.Y).Within(1e-3f));
#else
            Assert.That(star.position.x, Is.EqualTo(end.x).Within(1e-3f));
            Assert.That(star.position.y, Is.EqualTo(end.y).Within(1e-3f));
#endif
        }

        /// <summary>Checks that classic slides grow the star from its normal size while fading in.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator OnUpdate_ClassicStarScaling()
        {
            _rig.UserSettings.Judge.Mode = JudgeModeOption.Classic;
            var slide = CreateSlide();
#if GODOT
            var star = slide.View.Slide!;
#else
            var star = _rig.SlideStar(0);
#endif
            yield return null;

            UpdateAt(slide, 0.75f);

#if GODOT
            Assert.That(star.StarScale, Is.EqualTo(1.25f).Within(1e-4f));
#else
            Assert.That(star.localScale.x, Is.EqualTo(1.25f).Within(1e-4f));
#endif
        }

        /// <summary>Plays a whole slide by sliding over its sensors and checks the bars, sounds, judgment and result.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Play_SlidingOverSensorsFinishesSlide()
        {
            var slide = CreateSlide();
#if GODOT
            var bars = slide.View.Slide!.Bars;
#else
            var bars = slide.GetComponentsInChildren<SpriteRenderer>(true);
#endif
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            _rig.Step(0.1f);
            Assert.That(slide.Active, Is.False);
            _rig.Step(0.2f);
            Assert.That(slide.Active, Is.True);
#if GODOT
            Assert.That(bars[0].color.A, Is.EqualTo(0.5f).Within(1e-4f));
#else
            Assert.That(bars[0].color.a, Is.EqualTo(0.5f).Within(1e-4f));
#endif
            _rig.Step(0.6f);
#if GODOT
            Assert.That(bars[0].color.A, Is.EqualTo(1f));
#else
            Assert.That(bars[0].color.a, Is.EqualTo(1f));
#endif

            _rig.SetSensor(SensorArea.A1, SwitchStatus.Off, SwitchStatus.On);
            _rig.Step(1f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxSlide], Is.True);
#if GODOT
            Assert.That(bars[0].color.A, Is.EqualTo(1f));
#else
            Assert.That(bars[0].color.a, Is.EqualTo(1f));
#endif

            _rig.SetSensor(SensorArea.A1, SwitchStatus.On, SwitchStatus.Off);
            _rig.SetSensor(SensorArea.A2, SwitchStatus.Off, SwitchStatus.On);
            _rig.Step(1.3f);
            Assert.That(bars[5].enabled, Is.False);
            Assert.That(bars[6].enabled, Is.True);

            _rig.SetSensor(SensorArea.A2, SwitchStatus.On, SwitchStatus.Off);
            _rig.SetSensor(SensorArea.A3, SwitchStatus.Off, SwitchStatus.On);
            _rig.Step(1.6f);
            Assert.That(slide.IsFinished, Is.True);

            _rig.Step(1.62f);
            Assert.That(PrivateMember.GetField<bool>(slide, "IsJudged"), Is.True);
            for (var frame = 1; frame <= 15; frame++)
            {
                _rig.Step(1.62f + (frame / 60f));
            }

            Assert.That(slide.State, Is.EqualTo(NoteStatus.End));
            Assert.That(_rig.Counter.JudgeStats.SlideCriticalCount, Is.EqualTo(1));
#if GODOT
            var result = slide.View.Slide!.Result!;
#else
            var result = _rig.SlideParent.GetComponentInChildren<SlideOK>(true);
#endif
            Assert.That(result.State, Is.EqualTo(NoteStatus.Running));
#if GODOT
            Assert.That(result.Texture!.ResourceName, Is.EqualTo("Just[10]"));
#else
            Assert.That(result.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo("Just[10]"));
#endif

            for (var frame = 0; frame < 40; frame++)
            {
                _rig.Step(2f + (frame / 60f));
            }
            Assert.That(result.State, Is.EqualTo(NoteStatus.End));
        }

        /// <summary>Checks that classic mode judges a finished slide with the classic windows.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Play_ClassicSlideUsesClassicJudgment()
        {
            _rig.UserSettings.Judge.Mode = JudgeModeOption.Classic;
            var slide = CreateSlide();
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            PlaySensors(1f, SensorArea.A1, SensorArea.A2, SensorArea.A3);
            _rig.Step(1.32f);
            Assert.That(PrivateMember.GetField<float>(slide, "JudgeDiff"), Is.LessThan(0f));
            for (var frame = 1; frame <= 20; frame++)
            {
                _rig.Step(1.32f + (frame / 60f));
            }

            Assert.That(slide.State, Is.EqualTo(NoteStatus.End));
            Assert.That(_rig.Counter.JudgeStats.SlideJudgedCount, Is.EqualTo(1));
        }

        /// <summary>Checks that a mirrored slide turns its star half a revolution.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator OnUpdate_MirroredStarIsFlipped()
        {
            var slide = CreateSlide(isMirror: true);
            yield return null;

            UpdateAt(slide, 0.75f);

            var rotations = PrivateMember.GetField<MajdataPlay.Buffers.PooledList<Quaternion>>(slide, "StarRotations");
#if GODOT
            var expected = rotations[0] * new Quaternion(Godot.Vector3.Back, Godot.Mathf.Pi);
            Assert.That(Godot.Mathf.RadToDeg(slide.DisplayRotation.AngleTo(expected)), Is.LessThan(0.01f));
#else
            var expected = rotations[0] * Quaternion.Euler(0f, 0f, 180f);
            Assert.That(Quaternion.Angle(_rig.SlideStar(0).rotation, expected), Is.LessThan(0.01f));
#endif
        }

        /// <summary>Checks that autoplay picks a valid random grade when the configured grade is invalid.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Play_AutoplayRandomGrade()
        {
            _rig.Controller.SetMods(AutoplayModeOption.Enable);
            _rig.Controller.AutoplayGrade = (JudgeGrade)99;
            var slide = CreateSlide();
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            _rig.Step(1.1f);
            _rig.Step(2f);
            _rig.Step(2.02f);

            Assert.That(slide.State, Is.EqualTo(NoteStatus.End));
            Assert.That(_rig.Counter.JudgeStats.SlideJudgedCount, Is.EqualTo(1));
        }

        /// <summary>Checks that an untouched slide becomes a miss after its good window.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Play_UntouchedSlideIsMiss()
        {
            var slide = CreateSlide();
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            _rig.Step(1f);
            _rig.Step(2.55f);
            Assert.That(slide.State, Is.Not.EqualTo(NoteStatus.End));
            _rig.Step(2.61f);

            Assert.That(slide.State, Is.EqualTo(NoteStatus.End));
            Assert.That(_rig.Counter.JudgeStats.SlideMissCount, Is.EqualTo(1));
#if GODOT
            var result = slide.View.Slide!.Result!;
            Assert.That(result.Texture!.ResourceName, Is.EqualTo("Just[52]"));
#else
            var result = _rig.SlideParent.GetComponentInChildren<SlideOK>(true);
            Assert.That(result.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo("Just[52]"));
#endif
        }

        /// <summary>Checks that autoplay hides the bars as the star travels and judges the slide at its end.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Play_AutoplayFinishesSlide()
        {
            _rig.Controller.SetMods(AutoplayModeOption.Enable);
            var slide = CreateSlide();
#if GODOT
            var bars = slide.View.Slide!.Bars;
#else
            var bars = slide.GetComponentsInChildren<SpriteRenderer>(true);
#endif
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            _rig.Step(0.6f);
            _rig.Step(1.1f);
            Assert.That(slide.State, Is.EqualTo(NoteStatus.Running));
            _rig.Step(1.5f);
            Assert.That(_rig.SoundRequests[GameplayRig.SfxSlide], Is.True);
            Assert.That(bars[2].enabled, Is.False);
            Assert.That(bars[3].enabled, Is.True);

            _rig.Step(2f);
            Assert.That(PrivateMember.GetField<bool>(slide, "IsJudged"), Is.True);
            _rig.Step(2.02f);

            Assert.That(slide.State, Is.EqualTo(NoteStatus.End));
            Assert.That(_rig.Counter.JudgeStats.SlideCriticalCount, Is.EqualTo(1));
        }

        /// <summary>Checks that an untouched mine slide is a perfect once its answer timing passes.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Play_AvoidedMineSlideIsPerfect()
        {
            var slide = CreateSlide(isMine: true);
            _rig.RegisterSlides((slide, 0.3f));
            yield return null;

            _rig.Step(1.1f);
            _rig.Step(1.5f);
            Assert.That(PrivateMember.GetField<bool>(slide, "IsJudged"), Is.False);
            _rig.Step(1.85f);
            Assert.That(PrivateMember.GetField<bool>(slide, "IsJudged"), Is.True);
            for (var frame = 1; frame <= 15; frame++)
            {
                _rig.Step(1.85f + (frame / 60f));
            }

            Assert.That(slide.State, Is.EqualTo(NoteStatus.End));
            Assert.That(_rig.Counter.JudgeStats.SlideCriticalCount, Is.EqualTo(1));
        }

        /// <summary>
        /// Plays a two-part connection slide: the second part starts when the first is nearly done, forces the first to
        /// finish, and reports one result for the group when it ends.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Play_ConnectionSlideReportsOnce()
        {
            var head = CreateSlide(initialize: false);
            var tail = CreateSlide(startPos: 3, initialize: false);
            head.ConnectInfo = new ConnSlideInfo()
            {
                IsGroupPart = true,
                IsGroupPartHead = true,
                TotalJudgeQueueLen = 6,
                StartTiming = 1f
            };
            tail.ConnectInfo = new ConnSlideInfo()
            {
                IsGroupPart = true,
                IsGroupPartEnd = true,
                TotalJudgeQueueLen = 6,
                StartTiming = 1f,
                Parent = head
            };
            head.Init();
            tail.Init();
            _rig.RegisterSlides((head, 0.3f), (tail, 0.31f));
            yield return null;

            Assert.That(tail.StartTiming, Is.EqualTo(2f));
            Assert.That(tail.Parent, Is.SameAs(head));
            Assert.That(head.FinalStarAngle, Is.Not.EqualTo(default(Quaternion)));

            PlaySensors(1f, SensorArea.A1, SensorArea.A2, SensorArea.A3);
            Assert.That(head.IsFinished, Is.True);
            PlaySensors(1.4f, SensorArea.A3, SensorArea.A4, SensorArea.A5);
            Assert.That(tail.IsFinished, Is.True);

            for (var frame = 1; frame <= 20; frame++)
            {
                _rig.Step(1.8f + (frame / 60f));
            }

            Assert.That(tail.State, Is.EqualTo(NoteStatus.End));
            Assert.That(head.State, Is.EqualTo(NoteStatus.End));
            Assert.That(_rig.Counter.JudgeStats.SlideJudgedCount, Is.EqualTo(1));
        }

        /// <summary>Creates, configures and optionally initializes a line3 slide.</summary>
        /// <param name="startPos">The start key.</param>
        /// <param name="isBreak">Whether the slide is a break.</param>
        /// <param name="isEach">Whether the slide is an each slide.</param>
        /// <param name="isMine">Whether the slide is a mine.</param>
        /// <param name="isMirror">Whether the slide is mirrored.</param>
        /// <param name="isJustR">Whether the slide result faces right.</param>
        /// <param name="initialize">Whether to call Init.</param>
        /// <returns>The slide.</returns>
        private SlideDrop CreateSlide(int startPos = 1,
                                      bool isBreak = false,
                                      bool isEach = false,
                                      bool isMine = false,
                                      bool isMirror = false,
                                      bool isJustR = false,
                                      bool initialize = true)
        {
#if GODOT
            var slide = _rig.SpawnNative("line3");
#else
            var slide = _rig.SpawnSlide<SlideDrop>(_rig.CreateSlideTemplate("line3"));
#endif
            slide.StartPos = startPos;
            slide.Timing = 0.5f;
            slide.StartTiming = 1f;
            slide.Length = 1f;
            slide.Speed = 7.5f;
            slide.IsBreak = isBreak;
            slide.IsEach = isEach;
            slide.IsMine = isMine;
            slide.IsMirror = isMirror;
            slide.IsJustR = isJustR;
            slide.SortOrder = 50;
            if (initialize)
            {
                slide.Init();
            }
            return slide;
        }

        /// <summary>Slides a finger over three sensors in three steps a tenth of a second apart.</summary>
        /// <param name="start">The time of the first step.</param>
        /// <param name="first">The first sensor.</param>
        /// <param name="second">The second sensor.</param>
        /// <param name="third">The third sensor.</param>
        private void PlaySensors(float start, SensorArea first, SensorArea second, SensorArea third)
        {
            _rig.ClearInput();
            _rig.SetSensor(first, SwitchStatus.Off, SwitchStatus.On);
            _rig.Step(start);
            _rig.SetSensor(first, SwitchStatus.On, SwitchStatus.Off);
            _rig.SetSensor(second, SwitchStatus.Off, SwitchStatus.On);
            _rig.Step(start + 0.1f);
            _rig.SetSensor(second, SwitchStatus.On, SwitchStatus.Off);
            _rig.Step(start + 0.2f);
            _rig.SetSensor(third, SwitchStatus.Off, SwitchStatus.On);
            _rig.Step(start + 0.3f);
        }

        /// <summary>Runs only the animation update of a slide at a given time.</summary>
        /// <param name="slide">The slide.</param>
        /// <param name="time">The chart time.</param>
        private void UpdateAt(SlideDrop slide, float time)
        {
            _rig.Controller.ThisFrameSec = time;
            slide.OnUpdate();
        }
    }
}
