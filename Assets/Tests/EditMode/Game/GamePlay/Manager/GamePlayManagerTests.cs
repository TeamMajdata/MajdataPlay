using FakeAudioSample = MajdataPlay.Tests.Game.Scenes.PlayMode.Support.FakeAudioSample;
using FakeSongDetail = MajdataPlay.Tests.Game.Scenes.PlayMode.Support.FakeSongDetail;
using PlaybackSettings = MajdataNet.Client.Models.PlaybackSettings;
using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Reflection;
using MajdataPlay.FFmpeg;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Settings;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.GamePlay.PlayMode.Support;
using MajdataPlay.Tests.Game.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Tests.Game.GamePlay.Manager
{
    /// <summary>
    /// Checks the parts of <see cref="GamePlayManager"/> that work without the gameplay scene: mode flags, dan mod
    /// overrides, enforced failure thresholds and the guards of the ending flows.
    /// </summary>
    public class GamePlayManagerTests
    {
        /// <summary>Tracks objects created by a test.</summary>
        private TestObjects _objects = null!;

        /// <summary>Restores the settings.</summary>
        private GamePlaySettingsScope _settings = null!;

        /// <summary>The manager under test, never awakened.</summary>
        private GamePlayManager _manager = null!;

        /// <summary>The timeline time at which the simulated play started.</summary>
        private long _playStartTicks;

        /// <summary>The last update time of the timeline before the test.</summary>
        private TimeSpan _savedLastUpdateTime;

        /// <summary>Creates a manager with default settings and mods.</summary>
        [SetUp]
        public void SetUp()
        {
            _objects = new TestObjects();
            _settings = new GamePlaySettingsScope();
            _settings.SetDeltaTime(0.016543f);
            _savedLastUpdateTime = PrivateMember.GetStaticField<TimeSpan>(typeof(MajTimeline), "_lastUpdateTime");
            _manager = _objects.Add<GamePlayManager>();
            PrivateMember.SetField(_manager, "_userSettings", _settings.UserSettings);
            PrivateMember.SetField(_manager, "_systemSettings", _settings.SystemSettings);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.ModInfo), new GameModInfo(new ModOptions(), new GameOptions()));
        }

        /// <summary>Destroys the manager and restores the settings.</summary>
        [TearDown]
        public void TearDown()
        {
            _objects.Dispose();
            PrivateMember.SetStaticField(typeof(MajTimeline), "_lastUpdateTime", _savedLastUpdateTime);
            _settings.Dispose();
        }

        /// <summary>Checks the initial state and the values derived from the mods.</summary>
        [Test]
        public void InitialState_IsWaitingToStart()
        {
            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.Start));
            Assert.That(_manager.IsStart, Is.False);
            Assert.That(_manager.AudioStartTime, Is.EqualTo(-114514f));
            Assert.That(_manager.ThisFrameSec, Is.EqualTo(0f));
            Assert.That(_manager.AudioLength, Is.EqualTo(0f));
            Assert.That(_manager.NoteSpeed, Is.EqualTo(7f));
            Assert.That(_manager.TouchSpeed, Is.EqualTo(7f));
            Assert.That(_manager.AutoplayGrade, Is.EqualTo(JudgeGrade.Perfect));
            Assert.That(_manager.IsAutoplay, Is.False);
            Assert.That(_manager.AutoplayMode, Is.EqualTo(AutoplayModeOption.Disable));
            Assert.That(_manager.PlaybackSpeed, Is.EqualTo(1f));
            Assert.That(_manager.HistoryScore, Is.Null);
        }

        /// <summary>Checks that the first note appear timing can be lowered by the note loader.</summary>
        [Test]
        public void FirstNoteAppearTiming_IsWritable()
        {
            _manager.FirstNoteAppearTiming = -7.5f;

            Assert.That(_manager.FirstNoteAppearTiming, Is.EqualTo(-7.5f));
        }

        /// <summary>Checks that autoplay follows the autoplay mod.</summary>
        [Test]
        public void IsAutoplay_FollowsTheMod()
        {
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.ModInfo), new GameModInfo(new ModOptions { AutoPlay = AutoplayModeOption.DJAuto_ButtonRing_First, PlaybackSpeed = 1.5f }, new GameOptions()));

            Assert.That(_manager.IsAutoplay, Is.True);
            Assert.That(_manager.AutoplayMode, Is.EqualTo(AutoplayModeOption.DJAuto_ButtonRing_First));
            Assert.That(_manager.PlaybackSpeed, Is.EqualTo(1.5f));
        }

        /// <summary>Checks that the classic mode follows the judge mode and defaults to modern without settings.</summary>
        [Test]
        public void IsClassicMode_FollowsTheJudgeMode()
        {
            Assert.That(_manager.IsClassicMode, Is.False);

            _settings.UserSettings.Judge.Mode = JudgeModeOption.Classic;
            Assert.That(_manager.IsClassicMode, Is.True);

            PrivateMember.SetField(_manager, "_userSettings", null);
            Assert.That(_manager.IsClassicMode, Is.False);
        }

        /// <summary>Checks the session mode flags read from the game info.</summary>
        [Test]
        public void Mode_IsReadFromTheGameInfo()
        {
            var song = new GamePlayFakeSongDetail();
            PrivateMember.SetField(_manager, "_gameInfo", new GameInfo(GameMode.Practice, new ISongDetail[] { song }, new[] { ChartLevel.Easy }, 2));

            Assert.That(_manager.IsPracticeMode, Is.True);
            Assert.That(_manager.Mode, Is.EqualTo(GameMode.Practice));
        }

        /// <summary>Checks that loading a cached track applies the current chart offset once, before backend gain.</summary>
        /// <param name="normalize">Whether loudness normalization is enabled.</param>
        /// <param name="offset">The current chart's music volume offset.</param>
        /// <param name="expected">The clamped volume sent to the sample.</param>
        [TestCase(true, -0.25f, 0.5f)]
        [TestCase(true, 0.5f, 1.25f)]
        [TestCase(false, 0.5f, 1.25f)]
        [TestCase(true, -2f, 0f)]
        [TestCase(true, 2f, 2f)]
        public void LoadAudioTrack_AppliesChartVolumeOffset(bool normalize, float offset, float expected)
        {
            var volume = _settings.UserSettings.Volume;
            volume.Track = 0.75f;
            volume.LoudnessNormalization = normalize;
            using var sample = new FakeAudioSample { Volume = 0.1f };
            var song = new FakeSongDetail("volume") { AudioTrack = sample };
            var game = new GameInfo(GameMode.Normal, null!, null!);
            game.ChartSettings.TrackVolumeOffset = offset;
            PrivateMember.SetField(_manager, "_gameInfo", game);
            PrivateMember.SetField(_manager, "_songDetail", song);
            PrivateMember.SetField(_manager, "_chartSetting", game.ChartSettings);

            PrivateMember.Invoke<UniTask>(_manager, "LoadAudioTrack").GetAwaiter().GetResult();

            Assert.That(sample.LastSetVolume, Is.EqualTo(expected));
            Assert.That(volume.Track, Is.EqualTo(0.75f));
        }

        /// <summary>Checks that dan mods with typed values override the player's mods.</summary>
        [Test]
        public void LoadDanModSettings_AppliesTypedOverrides()
        {
            SetDanMods(new Dictionary<string, JToken>
            {
                { "PlaybackSpeed", new JValue(1.5f) },
                { "AllBreak", new JValue(true) },
                { "AllEx", new JValue(true) },
                { "AllTouch", new JValue(true) },
                { "ButtonRingForTouch", new JValue(true) },
                { "IsSlideNoHead", new JValue(true) },
                { "IsSlideNoTrack", new JValue(true) },
                { "SubdivideSlideJudgeGrade", new JValue(true) },
                { "AutoPlay", new JValue(1) },
                { "JudgeStyle", new JValue(2) },
                { "NoteMask", new JValue("Inner") },
                { "Unknown", new JValue(42) },
            });

            PrivateMember.Invoke(_manager, "LoadDanModSettings");

            var mods = _manager.ModInfo;
            Assert.That(mods.PlaybackSpeed, Is.EqualTo(1.5f));
            Assert.That(mods.AllBreak && mods.AllEx && mods.AllTouch && mods.ButtonRingForTouch, Is.True);
            Assert.That(mods.SlideNoHead && mods.SlideNoTrack && mods.SubdivideSlideJudgeGrade, Is.True);
            Assert.That(mods.AutoPlay, Is.EqualTo(AutoplayModeOption.Enable));
            Assert.That(mods.JudgeStyle, Is.EqualTo(JudgeStyleOption.GACHI));
            Assert.That(mods.NoteMask, Is.EqualTo("Inner"));
        }

        /// <summary>Checks that dan mods given as strings are parsed and invalid strings are ignored.</summary>
        [Test]
        public void LoadDanModSettings_ParsesStringOverrides()
        {
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.ModInfo), new GameModInfo(new ModOptions { AllTouch = true, PlaybackSpeed = 0.5f }, new GameOptions()));
            SetDanMods(new Dictionary<string, JToken>
            {
                { "PlaybackSpeed", new JValue("1.25") },
                { "AllBreak", new JValue("True") },
                { "AllEx", new JValue("false") },
                { "AllTouch", new JValue("maybe") },
                { "ButtonRingForTouch", new JValue("true") },
                { "IsSlideNoHead", new JValue("true") },
                { "IsSlideNoTrack", new JValue("true") },
                { "SubdivideSlideJudgeGrade", new JValue("true") },
                { "AutoPlay", new JValue("DJAuto_TouchPanel_First") },
                { "JudgeStyle", new JValue("MAJI") },
            });

            PrivateMember.Invoke(_manager, "LoadDanModSettings");

            var mods = _manager.ModInfo;
            Assert.That(mods.PlaybackSpeed, Is.EqualTo(1.25f));
            Assert.That(mods.AllBreak, Is.True);
            Assert.That(mods.AllEx, Is.False);
            Assert.That(mods.AllTouch, Is.True, "An unparsable value keeps the player's mod");
            Assert.That(mods.ButtonRingForTouch && mods.SlideNoHead && mods.SlideNoTrack && mods.SubdivideSlideJudgeGrade, Is.True);
            Assert.That(mods.AutoPlay, Is.EqualTo(AutoplayModeOption.DJAuto_TouchPanel_First));
            Assert.That(mods.JudgeStyle, Is.EqualTo(JudgeStyleOption.MAJI));
        }

        /// <summary>Checks that unparsable speed, autoplay and judge style strings keep the player's mods.</summary>
        [Test]
        public void LoadDanModSettings_IgnoresInvalidStrings()
        {
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.ModInfo), new GameModInfo(new ModOptions { PlaybackSpeed = 0.75f, JudgeStyle = JudgeStyleOption.GORI }, new GameOptions()));
            SetDanMods(new Dictionary<string, JToken>
            {
                { "PlaybackSpeed", new JValue("fast") },
                { "AutoPlay", new JValue("sometimes") },
                { "JudgeStyle", new JValue("strict") },
                { "PlaybackSpeed2", new JValue(3) },
            });

            PrivateMember.Invoke(_manager, "LoadDanModSettings");

            Assert.That(_manager.ModInfo.PlaybackSpeed, Is.EqualTo(0.75f));
            Assert.That(_manager.ModInfo.AutoPlay, Is.EqualTo(AutoplayModeOption.Disable));
            Assert.That(_manager.ModInfo.JudgeStyle, Is.EqualTo(JudgeStyleOption.GORI));
        }

        /// <summary>Checks that an integer playback speed is accepted.</summary>
        [Test]
        public void LoadDanModSettings_AcceptsIntegerSpeeds()
        {
            SetDanMods(new Dictionary<string, JToken> { { "PlaybackSpeed", new JValue(2) } });

            PrivateMember.Invoke(_manager, "LoadDanModSettings");

            Assert.That(_manager.ModInfo.PlaybackSpeed, Is.EqualTo(2f));
        }

        /// <summary>Checks that enforced failure does nothing when disabled, not running or in dan and practice sessions.</summary>
        [Test]
        public void EnforceGameFailure_SkipsWhenNotApplicable()
        {
            var counter = CreateCounter();
            PrivateMember.SetField(_manager, "_objectCounter", counter);
            PrivateMember.SetField(_manager, "_gameInfo", new GameInfo(GameMode.Normal, null!, null!));
            PrivateMember.SetField(_manager, "_enforceGameFailureCondition", EnforceGameFailureCondition.Disabled);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);
            counter.ReportResult(_objects.Add<TapDrop>(), new NoteJudgeResult { Grade = JudgeGrade.Miss });

            PrivateMember.Invoke(_manager, "EnforceGameFailureLateUpdate");
            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.Running), "Disabled");

            PrivateMember.SetField(_manager, "_enforceGameFailureCondition", EnforceGameFailureCondition.Retry_FC);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.WaitForEnd);
            PrivateMember.Invoke(_manager, "EnforceGameFailureLateUpdate");
            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.WaitForEnd), "Not running");

            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);
            PrivateMember.SetField(_manager, "_gameInfo", new GameInfo(GameMode.Practice, new ISongDetail[] { new GamePlayFakeSongDetail() }, new[] { ChartLevel.Easy }, 1));
            PrivateMember.Invoke(_manager, "EnforceGameFailureLateUpdate");
            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.Running), "Practice");
        }

        /// <summary>Checks that a play that can still reach the target never triggers the enforced failure.</summary>
        /// <param name="condition">The enforced failure condition.</param>
        [TestCase(EnforceGameFailureCondition.TrackSkip_S)]
        [TestCase(EnforceGameFailureCondition.Retry_S)]
        [TestCase(EnforceGameFailureCondition.TrackSkip_SS)]
        [TestCase(EnforceGameFailureCondition.Retry_SS)]
        [TestCase(EnforceGameFailureCondition.TrackSkip_SSS)]
        [TestCase(EnforceGameFailureCondition.Retry_SSS)]
        [TestCase(EnforceGameFailureCondition.TrackSkip_SSSPlus)]
        [TestCase(EnforceGameFailureCondition.Retry_SSSPlus)]
        [TestCase(EnforceGameFailureCondition.TrackSkip_Best)]
        [TestCase(EnforceGameFailureCondition.Retry_Best)]
        [TestCase(EnforceGameFailureCondition.TrackSkip_FC)]
        [TestCase(EnforceGameFailureCondition.Retry_FC)]
        [TestCase(EnforceGameFailureCondition.TrackSkip_AP)]
        [TestCase(EnforceGameFailureCondition.Retry_AP)]
        public void EnforceGameFailure_KeepsPlayingWhileTheTargetIsReachable(EnforceGameFailureCondition condition)
        {
            PrivateMember.SetField(_manager, "_objectCounter", CreateCounter());
            PrivateMember.SetField(_manager, "_gameInfo", new GameInfo(GameMode.Normal, null!, null!));
            PrivateMember.SetField(_manager, "_enforceGameFailureCondition", condition);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Blocking);

            PrivateMember.Invoke(_manager, "EnforceGameFailureLateUpdate");

            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.Blocking));
        }

        /// <summary>Checks that classic mode compares the classic achievement with the target.</summary>
        [Test]
        public void EnforceGameFailure_UsesTheClassicAchievementInClassicMode()
        {
            _settings.UserSettings.Judge.Mode = JudgeModeOption.Classic;
            PrivateMember.SetField(_manager, "_objectCounter", CreateCounter());
            PrivateMember.SetField(_manager, "_gameInfo", new GameInfo(GameMode.Normal, null!, null!));
            PrivateMember.SetField(_manager, "_enforceGameFailureCondition", EnforceGameFailureCondition.Retry_SSS);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);

            PrivateMember.Invoke(_manager, "EnforceGameFailureLateUpdate");

            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.Running), "The classic maximum of 100% still reaches SSS");
        }

        /// <summary>Checks that an unknown enforced failure condition is rejected.</summary>
        [Test]
        public void EnforceGameFailure_RejectsUnknownConditions()
        {
            PrivateMember.SetField(_manager, "_objectCounter", CreateCounter());
            PrivateMember.SetField(_manager, "_gameInfo", new GameInfo(GameMode.Normal, null!, null!));
            PrivateMember.SetField(_manager, "_enforceGameFailureCondition", (EnforceGameFailureCondition)99);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);

            var exception = Assert.Throws<TargetInvocationException>(() => PrivateMember.Invoke(_manager, "EnforceGameFailureLateUpdate"));

            Assert.That(exception!.InnerException, Is.TypeOf<ArgumentOutOfRangeException>());
        }

        /// <summary>Checks that the audio clock is not advanced before an audio track is loaded and playback started.</summary>
        [Test]
        public void AudioTimeUpdate_WaitsForAudioAndStart()
        {
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);

            PrivateMember.Invoke(_manager, "AudioTimeUpdate", 0L, 0L);
            Assert.That(_manager.ThisFrameSec, Is.EqualTo(0f), "No audio track");

            PrivateMember.SetField(_manager, "_audioSample", AudioSampleWrap.Empty);
            PrivateMember.Invoke(_manager, "AudioTimeUpdate", 0L, 0L);
            Assert.That(_manager.ThisFrameSec, Is.EqualTo(0f), "Playback has not started");
        }

        /// <summary>Checks that the end-of-chart check waits for audio, a running chart and every note.</summary>
        [Test]
        public void GameControlLateUpdate_WaitsUntilEveryNoteIsJudged()
        {
            var counter = CreateCounter();
            PrivateMember.SetField(_manager, "_objectCounter", counter);

            PrivateMember.Invoke(_manager, "GameControlLateUpdate");
            Assert.That(PrivateMember.GetField<float?>(_manager, "_allNotesFinishedTiming"), Is.Null, "No audio track");

            PrivateMember.SetField(_manager, "_audioSample", AudioSampleWrap.Empty);
            PrivateMember.Invoke(_manager, "GameControlLateUpdate");
            Assert.That(PrivateMember.GetField<float?>(_manager, "_allNotesFinishedTiming"), Is.Null, "Not running");

            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);
            PrivateMember.SetProperty(counter, nameof(ObjectCounter.TapSum), 1);
            PrivateMember.Invoke(_manager, "GameControlLateUpdate");
            Assert.That(PrivateMember.GetField<float?>(_manager, "_allNotesFinishedTiming"), Is.Null, "Notes remain");

            PrivateMember.SetProperty(counter, nameof(ObjectCounter.TapSum), 0);
            PrivateMember.SetField(_manager, "_thisFrameSec", 12f);
            PrivateMember.Invoke(_manager, "GameControlLateUpdate");
            Assert.That(PrivateMember.GetField<float?>(_manager, "_allNotesFinishedTiming"), Is.EqualTo(12f));

            PrivateMember.SetField(_manager, "_thisFrameSec", 12.05f);
            PrivateMember.Invoke(_manager, "GameControlLateUpdate");
            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.Running), "The end is delayed by 0.1 s");
        }

        /// <summary>Checks that a score is calculated and recorded without effects.</summary>
        [Test]
        public void CalculateScore_RecordsTheResult()
        {
            var song = new GamePlayFakeSongDetail();
            var info = new GameInfo(GameMode.Normal, new ISongDetail[] { song }, new[] { ChartLevel.Expert });
            var counter = CreateCounter();
            PrivateMember.SetField(_manager, "_objectCounter", counter);
            PrivateMember.SetField(_manager, "_gameInfo", info);
            PrivateMember.SetField(_manager, "_songDetail", song);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.ModInfo), new GameModInfo { JudgeStyle = JudgeStyleOption.MAJI });
            counter.ReportResult(_objects.Add<TapDrop>(), new NoteJudgeResult { Grade = JudgeGrade.Miss });

            var silent = (GameResult)PrivateMember.Invoke(_manager, "CalculateScore", false)!;
            var withEffect = (GameResult)PrivateMember.Invoke(_manager, "CalculateScore", true)!;

            Assert.That(silent.SongDetail, Is.SameAs(song));
            Assert.That(silent.JudgeStyle, Is.EqualTo(JudgeStyleOption.MAJI));
            Assert.That(info.GetLastResult().JudgeStyle, Is.EqualTo(JudgeStyleOption.MAJI));
            Assert.That(silent.ComboState, Is.EqualTo(ComboState.None));
            Assert.That(withEffect.ComboState, Is.EqualTo(ComboState.None));
            Assert.That(info.GetLastResult().SongDetail, Is.SameAs(song));
        }

        /// <summary>Captures actual applied offsets independently of subsequent changes to user and chart settings.</summary>
        /// <param name="unit">The units applied to the settings before this play.</param>
        /// <param name="mirror">The requested mirror operation.</param>
        /// <param name="wireMirror">The corresponding wire value.</param>
        [TestCase(OffsetUnitOption.Frame, MirrorOption.UDMirror, "ud")]
        [TestCase(OffsetUnitOption.Second, MirrorOption.LRMirror, "lr")]
        [TestCase(OffsetUnitOption.Second, MirrorOption.Off, "off")]
        public void CapturePlaybackSettings_PreservesEffectiveValues(OffsetUnitOption unit, MirrorOption mirror, string wireMirror)
        {
            var user = _settings.UserSettings;
            var debug = _settings.SystemSettings.Debug;
            user.Judge.OffsetUnit = unit;
            user.Judge.Mode = JudgeModeOption.Classic;
            user.Judge.AudioOffset = 0.25f;
            user.Judge.JudgeOffset = -0.4f;
            user.Judge.TouchPanelOffset = 0.0123f;
            user.Game.Mirror = mirror;
            user.Game.Rotation = -7;
            user.Game.SlideSkipping = true;
            debug.DisplayOffset = 0.15f;
            debug.InputTimestampJudge = false;

            var scale = unit == OffsetUnitOption.Second ? 1f : MajEnv.FRAME_LENGTH_SEC;
            var chart = new ChartSetting { SlideSkipping = false, AudioOffset = 0.5f };
            var loader = _objects.Add<NoteLoader>();
            loader.ChartRotation = -5;
            loader.SlidePathStyle = SlidePathStyle.Perfect;
            var mods = new GameModInfo { ButtonRingForTouch = true, SubdivideSlideJudgeGrade = true };
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.ModInfo), mods);
            PrivateMember.SetField(_manager, "_noteLoader", loader);
            PrivateMember.SetField(_manager, "_chartSetting", chart);
            PrivateMember.SetField(_manager, "_audioTimeOffsetSec", 0.017812345f);
            PrivateMember.SetField(_manager, "_displayOffsetSec", debug.DisplayOffset * scale);

            var settings = _manager.CapturePlaybackSettings();
            chart.AudioOffset = 0;
            chart.SlideSkipping = null;
            user.Judge.Mode = JudgeModeOption.Modern;
            debug.InputTimestampJudge = true;
            loader.SlidePathStyle = SlidePathStyle.Medium;

            Assert.That(settings.AudioOffsetSec, Is.EqualTo(0.017812345f));
            Assert.That(settings.DisplayOffsetSec, Is.EqualTo(0.15f * scale));
            Assert.That(settings.JudgeOffsetSec, Is.EqualTo((-0.4f + 0.15f) * scale));
            Assert.That(settings.TouchPanelOffsetSec, Is.EqualTo(0.0123f * scale));
            Assert.That(settings.InputTimestampJudge, Is.False);
            Assert.That(settings.JudgeMode, Is.EqualTo("classic"));
            Assert.That(settings.Mirror, Is.EqualTo(wireMirror));
            Assert.That(settings.Rotation, Is.EqualTo(3));
            Assert.That(settings.SlideSkipping, Is.False);
            Assert.That(settings.SubdivideSlideJudgeGrade, Is.True);
            Assert.That(settings.ContinuousSlidePath, Is.True);
#if UNITY_ANDROID || UNITY_IOS || UNITY_OPENHARMONY
            Assert.That(settings.ButtonRingForTouch, Is.False);
#else
            Assert.That(settings.ButtonRingForTouch, Is.True);
#endif
            var next = _manager.CapturePlaybackSettings();
            Assert.That(next.SlideSkipping, Is.True);
            Assert.That(next.JudgeMode, Is.EqualTo("modern"));
            Assert.That(next.InputTimestampJudge, Is.True);
            Assert.That(next.ContinuousSlidePath, Is.False);
        }

        /// <summary>Checks that a partial score does not expose a recording that ends prematurely.</summary>
        [Test]
        public void CalculateScore_UnfinishedChartHasNoPlayback()
        {
            var song = new GamePlayFakeSongDetail();
            var info = new GameInfo(GameMode.Normal, new ISongDetail[] { song }, new[] { ChartLevel.Expert });
            var counter = CreateCounter();
            PrivateMember.SetProperty(counter, nameof(ObjectCounter.TapSum), 1);
            PrivateMember.SetField(_manager, "_objectCounter", counter);
            PrivateMember.SetField(_manager, "_gameInfo", info);
            PrivateMember.SetField(_manager, "_songDetail", song);
            PrivateMember.SetField(_manager, "_ioRecorder", new IORecorder(new PlaybackSettings()));
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);
            RecordPressedButton();
            PrivateMember.Invoke(_manager, "CalculateScore", false);
            Assert.That(info.GetLastResult().PlaybackRecord, Is.Null);
        }

        /// <summary>Checks that the result carries the input recording, also when the score is calculated again.</summary>
        [Test]
        public void CalculateScore_CarriesTheInputRecording()
        {
            var song = new GamePlayFakeSongDetail();
            var info = new GameInfo(GameMode.Normal, new ISongDetail[] { song }, new[] { ChartLevel.Expert });
            PrivateMember.SetField(_manager, "_objectCounter", CreateCounter());
            PrivateMember.SetField(_manager, "_gameInfo", info);
            PrivateMember.SetField(_manager, "_songDetail", song);

            PrivateMember.Invoke(_manager, "CalculateScore", false);
            Assert.That(info.GetLastResult().PlaybackRecord, Is.Null, "A play without a recorder");

            PrivateMember.SetField(_manager, "_ioRecorder", new IORecorder(new PlaybackSettings()));
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);
            RecordPressedButton();
            var result = (GameResult)PrivateMember.Invoke(_manager, "CalculateScore", false)!;
            PrivateMember.Invoke(_manager, "CalculateScore", false);

            Assert.That(result.PlaybackRecord!.Records.Length, Is.EqualTo(1));
            Assert.That(result.PlaybackRecord.Records[0].InputId, Is.EqualTo(128));
            Assert.That(result.PlaybackRecord.Frames[0].Delta, Is.EqualTo(0.016543f));
            Assert.That(info.GetLastResult().PlaybackRecord, Is.EqualTo(result.PlaybackRecord));
        }

        /// <summary>Checks that input is recorded only while the chart is being played.</summary>
        /// <param name="state">The state of the play.</param>
        /// <param name="count">The expected number of events for a pressed button.</param>
        [TestCase(GamePlayStatus.Start, 0)]
        [TestCase(GamePlayStatus.Loading, 0)]
        [TestCase(GamePlayStatus.Running, 1)]
        [TestCase(GamePlayStatus.Blocking, 1)]
        [TestCase(GamePlayStatus.WaitForEnd, 0)]
        [TestCase(GamePlayStatus.Ended, 0)]
        public void RecordInput_FollowsTheState(GamePlayStatus state, int count)
        {
            var recorder = new IORecorder(new PlaybackSettings());
            PrivateMember.SetField(_manager, "_ioRecorder", recorder);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), state);

            RecordPressedButton();

            var recording = recorder.Finish();
            Assert.That(recording?.Frames.Length ?? 0, Is.EqualTo(count));
            Assert.That(recording?.Records.Length ?? 0, Is.EqualTo(count));
        }

        /// <summary>Checks that a frame records its input after advancing the clock, so a change has the new frame's time.</summary>
        [Test]
        public void OnPreUpdate_RecordsInputAtTheNewFrameTime()
        {
            using var input = new InputManagerScope();
            var recorder = StartRecordedPlay();
            StepFrame(input.Clock, 1);
            PressFirstButton();

            StepFrame(input.Clock, 1.02);

            AssertFirstButtonPress(recorder, 1.02f, null);
        }

        /// <summary>Checks that a dated press of the published input frame is recorded at its own time.</summary>
        [Test]
        public void OnPreUpdate_RecordsThePublishedClicks()
        {
            using var input = new InputManagerScope();
            var recorder = StartRecordedPlay();
            StepFrame(input.Clock, 1);
            StepFrame(input.Clock, 1.02);
            PressFirstButton();
            var clicks = new InputClickFrame();
            clicks.GetButtonBuffer(0).Add(ClockTicks(1.03));
            PrivateMember.SetStaticField(typeof(InputManager), "_publishedClicks", clicks.AsReadOnly());

            StepFrame(input.Clock, 1.04);

            AssertFirstButtonPress(recorder, 1.04f, 1.03f);
        }

        /// <summary>Checks the source-time practice window at different speeds and track boundaries.</summary>
        /// <param name="time">The gameplay clock in seconds.</param>
        /// <param name="speed">The playback speed.</param>
        /// <param name="length">The track duration in seconds.</param>
        /// <param name="start">The expected start in source seconds.</param>
        /// <param name="end">The expected end in source seconds.</param>
        [TestCase(16, 2, 90, 27, 42)]
        [TestCase(18, 0.5, 12, 4, 12)]
        [TestCase(-3, 1, 90, 0, 10)]
        [TestCase(95, 1, 90, 85, 90)]
        public void FastPractice_UsesSourceTime(double time, double speed, double length, double start, double end)
        {
            var range = GamePlayManager.GetFastPracticeRange(time, speed, length);
            Assert.That(range.Start, Is.EqualTo(start));
            Assert.That(range.End, Is.EqualTo(end));
        }

        /// <summary>Checks that the ending flows do nothing once the game has ended.</summary>
        [Test]
        public void EndingFlows_AreIgnoredAfterTheEnd()
        {
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Ended);

            _manager.GameOver();
            _manager.EndGame();
            _manager.FastRetry().Forget();
            _manager.SkipTrack().Forget();
            _manager.SkipTrack(quickReturn: true).Forget();
            _manager.FastPractice();
            PrivateMember.Invoke(_manager, "NextRound4Practice", 0);
            PrivateMember.Invoke(_manager, "TrackSkipTo", "List", 0);
            PrivateMember.Invoke(_manager, "EnforceTrackSkipTo", "List");
            PrivateMember.Invoke(_manager, "EnforceFastRetry");

            Assert.That(_manager.State, Is.EqualTo(GamePlayStatus.Ended));
            Assert.That(PrivateMember.GetField<System.Threading.CancellationTokenSource>(_manager, "_cts").IsCancellationRequested, Is.False);
        }

        /// <summary>Checks that disposing the audio track stops and releases it.</summary>
        [Test]
        public void DisposeAudioTrack_ReleasesTheSample()
        {
            PrivateMember.SetField(_manager, "_audioSample", AudioSampleWrap.Empty);

            PrivateMember.Invoke(_manager, "DisposeAudioTrack");
            PrivateMember.Invoke(_manager, "DisposeAudioTrack");

            Assert.That(PrivateMember.GetField<AudioSampleWrap?>(_manager, "_audioSample"), Is.Null);
        }

        /// <summary>Checks that the game over effect is skipped when no animation is assigned.</summary>
        [Test]
        public void PlayGameOverEffect_WithoutAnimationDoesNothing()
        {
            Assert.DoesNotThrow(() => PrivateMember.Invoke(_manager, "PlayGameOverEffect"));
            Assert.That(PrivateMember.GetField<UnityEngine.GameObject?>(_manager, "_gameOverAnimation"), Is.Null);
        }

        /// <summary>Checks that the diagnostic text values are smoothed instead of following every frame.</summary>
        [Test]
        public void UpdateDiagnosticText_SmoothsValues()
        {
            PrivateMember.Invoke(_manager, "UpdateDiagnosticText", 0f, 0f, 0f, 0f, 1f / 60f);
            for (var i = 0; i < 60; i++)
            {
                PrivateMember.Invoke(_manager, "UpdateDiagnosticText", 1f, 1f, 1f, 1f, 1f / 60f);
            }

            var expected = 1 - Math.Exp(-2);
            Assert.That(PrivateMember.GetField<float>(_manager, "_displayedAudioDifference"), Is.EqualTo(expected).Within(1e-3));
            Assert.That(PrivateMember.GetField<float>(_manager, "_displayedVideoDifference"), Is.EqualTo(expected).Within(1e-3));
            Assert.That(PrivateMember.GetField<float>(_manager, "_displayedLatency"), Is.EqualTo(expected).Within(1e-3));
            Assert.That(PrivateMember.GetField<float>(_manager, "_displayedRatePpm"), Is.EqualTo(expected).Within(1e-3));
            Assert.That(PrivateMember.GetField<float>(_manager, "_displayedAudioDifference"), Is.LessThan(1f));
        }

        /// <summary>Creates a cleared object counter in a normal session.</summary>
        /// <returns>The counter.</returns>
        private ObjectCounter CreateCounter()
        {
            var counter = _objects.Add<ObjectCounter>();
            PrivateMember.SetField(counter, "_gameInfo", new GameInfo(GameMode.Normal, null!, null!));
            counter.Clear();
            return counter;
        }

        /// <summary>Connects the manager to empty gameplay components and starts an empty chart at time zero.</summary>
        /// <returns>The recorder of the play.</returns>
        /// <remarks>The timeline clock must already be replaced, as the play measures time from its current value.</remarks>
        private IORecorder StartRecordedPlay()
        {
            var background = _objects.Add<BGManager>();
            PrivateMember.SetField(background, "_videoPlayer", background.GetComponent<FFmpegVideoPlayer>());

            var slides = _objects.Add<SlideUpdater>();
            PrivateMember.SetField(slides, "_noteTimeProvider", _manager);
            var notes = _objects.Add<NoteManager>();
            PrivateMember.SetField(notes, "_tapUpdater", _objects.Add<TapUpdater>());
            PrivateMember.SetField(notes, "_holdUpdater", _objects.Add<HoldUpdater>());
            PrivateMember.SetField(notes, "_slideUpdater", slides);
            PrivateMember.SetField(notes, "_touchUpdater", _objects.Add<TouchUpdater>());
            PrivateMember.SetField(notes, "_touchHoldUpdater", _objects.Add<TouchHoldUpdater>());
            PrivateMember.SetField(notes, "_eachLineUpdater", _objects.Add<EachLineUpdater>());

            var time = _objects.Add<TimeDisplayer>();
            time.timeText = _objects.Add<TextMeshProUGUI>("Time", time.transform);
            time.rTimeText = _objects.Add<TextMeshProUGUI>("Remaining", time.transform);
            time.progress = _objects.Add<Slider>("Progress", time.transform);
            PrivateMember.SetField(time, "_noteController", _manager);

            var recorder = new IORecorder(new PlaybackSettings());
            PrivateMember.SetField(_manager, "_bgManager", background);
            PrivateMember.SetField(_manager, "_noteAudioManager", _objects.Add<NoteAudioManager>());
            PrivateMember.SetField(_manager, "_noteManager", notes);
            PrivateMember.SetField(_manager, "_notePoolManager", _objects.Add<NotePoolManager>());
            PrivateMember.SetField(_manager, "_objectCounter", CreateCounter());
            PrivateMember.SetField(_manager, "_timeDisplayer", time);
            PrivateMember.SetField(_manager, "_audioSample", AudioSampleWrap.Empty);
            PrivateMember.SetField(_manager, "_timer", MajTimeline.CreateTimer());
            PrivateMember.SetField(_manager, "_audioStartTime", 0f);
            PrivateMember.SetField(_manager, "_ioRecorder", recorder);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.AudioLength), 120f);
            PrivateMember.SetProperty(_manager, nameof(GamePlayManager.State), GamePlayStatus.Running);
            _playStartTicks = MajTimeline.UnscaledTime.Ticks;
            PrivateMember.SetStaticField(typeof(MajTimeline), "_lastUpdateTime", MajTimeline.UnscaledTime);
            return recorder;
        }

        /// <summary>Runs the gameplay frame at a time of the current play.</summary>
        /// <param name="clock">The manual timeline clock.</param>
        /// <param name="seconds">The seconds since the start of the play.</param>
        private void StepFrame(ManualTimeProvider clock, double seconds)
        {
            clock.Ticks = _playStartTicks + TimeSpan.FromSeconds(seconds).Ticks;
            // Advances the frame number, which the clock mapping of dated presses depends on.
            MajTimeline.OnPreUpdate();
            _manager.OnPreUpdate(clock, ClockTicks(seconds), ClockTicks(seconds + 0.005));
        }

        /// <summary>Converts a time of the play into an input-clock timestamp.</summary>
        /// <param name="seconds">The seconds since the start of the play.</param>
        /// <returns>The input-clock timestamp.</returns>
        private static long ClockTicks(double seconds)
        {
            return (long)((1000 + seconds) * InputClock.Frequency);
        }

        /// <summary>Holds the first button in the published input state; <see cref="InputManagerScope"/> releases it.</summary>
        private static void PressFirstButton()
        {
            PrivateMember.GetStaticField<SwitchStatus[]>(typeof(InputManager), "_btnStatusInThisFrame")[0] = SwitchStatus.On;
        }

        /// <summary>Finishes a recording and checks that it holds a single press of the first button.</summary>
        /// <param name="recorder">The recorder to finish.</param>
        /// <param name="frameTime">The expected processing time in seconds.</param>
        /// <param name="pressTime">The expected mapped time in seconds, or null for a held state without a click.</param>
        private static void AssertFirstButtonPress(IORecorder recorder, float frameTime, float? pressTime)
        {
            var play = recorder.Finish()!;
            Assert.That(play.Records, Has.Length.EqualTo(1));
            var input = play.Records[0];
            Assert.That(input.InputId, Is.EqualTo(128));
            Assert.That(input.FrameIndex, Is.EqualTo(play.Frames.Length - 1));
            Assert.That(play.Frames[input.FrameIndex].Time, Is.EqualTo(frameTime).Within(0.000001f));
            Assert.That(play.Frames[input.FrameIndex].Delta, Is.EqualTo(MajTimeline.DeltaTime));
            if (pressTime.HasValue)
            {
                Assert.That(input.State, Is.EqualTo(1));
                Assert.That(input.PressTime, Is.EqualTo(pressTime.Value).Within(0.000001f));
            }
            else
            {
                Assert.That(input.State, Is.EqualTo(2));
                Assert.That(input.PressTime, Is.Null);
            }
        }

        /// <summary>Records one frame in which only the first button is pressed.</summary>
        private void RecordPressedButton()
        {
            var buttons = PrivateMember.GetStaticField<SwitchStatus[]>(typeof(InputManager), "_btnStatusInThisFrame");
            var sensors = PrivateMember.GetStaticField<SwitchStatus[]>(typeof(InputManager), "_sensorStatusInThisFrame");
            var savedButtons = (SwitchStatus[])buttons.Clone();
            var savedSensors = (SwitchStatus[])sensors.Clone();
            try
            {
                Array.Clear(buttons, 0, buttons.Length);
                Array.Clear(sensors, 0, sensors.Length);
                buttons[0] = SwitchStatus.On;
                PrivateMember.Invoke(_manager, "RecordInput");
            }
            finally
            {
                savedButtons.CopyTo(buttons, 0);
                savedSensors.CopyTo(sensors, 0);
            }
        }

        /// <summary>Installs a dan session with mod overrides.</summary>
        /// <param name="mods">The dan mod overrides.</param>
        private void SetDanMods(Dictionary<string, JToken> mods)
        {
            var info = new GameInfo(GameMode.Dan, new ISongDetail[] { new GamePlayFakeSongDetail() }, new[] { ChartLevel.Master })
            {
                DanInfo = new DanInfo { Mods = mods },
            };
            PrivateMember.SetField(_manager, "_gameInfo", info);
        }
    }
}
