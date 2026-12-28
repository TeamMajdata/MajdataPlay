using System;
using System.Collections;
using System.IO;
using Cysharp.Threading.Tasks;
using MajdataPlay.FFmpeg;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Timer;
using PlaybackSettings = MajdataNet.Client.Models.PlaybackSettings;
using MajdataPlay.IO.Storage;
using MajdataPlay.Settings;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.IO.PlayMode
{
    /// <summary>
    /// Verifies the Unity audio backend sample <see cref="UnityAudioSample"/> and the Play Mode lifecycle of
    /// <see cref="AudioManager"/> with the Unity backend, which never initializes BASS.
    /// </summary>
    public class AudioPlayModeTests
    {
        /// <summary>The created objects.</summary>
        private TestObjects _objects = null!;

        /// <summary>The user settings before the test.</summary>
        private UserSetting _savedUserSettings = null!;

        /// <summary>The system settings before the test.</summary>
        private SystemSetting _savedSystemSettings = null!;

        /// <summary>The installed default user settings.</summary>
        private UserSetting _userSettings = null!;

        /// <summary>The installed default system settings.</summary>
        private SystemSetting _systemSettings = null!;

        /// <summary>Installs default settings and the object tracker.</summary>
        [SetUp]
        public void SetUp()
        {
            _objects = new TestObjects();
            _savedUserSettings = MajEnv.UserSettings;
            _savedSystemSettings = MajEnv.SystemSettings;
            _userSettings = new UserSetting();
            _systemSettings = new SystemSetting();
            _userSettings.Volume.Global = 0.5f;
            _systemSettings.Audio.Backend = SoundBackendOption.Unity;
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.UserSettings), _userSettings);
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SystemSettings), _systemSettings);
        }

        /// <summary>Destroys the objects and restores the settings.</summary>
        [TearDown]
        public void TearDown()
        {
            _objects.Dispose();
            if (MajdataPlay.Majdata<AudioManager>.IsSingleton)
            {
                MajdataPlay.Majdata<AudioManager>.Free();
            }
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.UserSettings), _savedUserSettings);
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SystemSettings), _savedSystemSettings);
        }

        /// <summary>Checks the clip backed sample properties and transport controls.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator UnitySample_ControlsItsAudioSource()
        {
            var host = _objects.Create("AudioHost");
            var clip = _objects.Track(AudioClip.Create("Tone", 44100, 1, 44100, false));
            var sample = new UnityAudioSample(clip, host);
            var source = host.GetComponent<AudioSource>();

            Assert.That(source, Is.Not.Null);
            Assert.That(source.clip, Is.SameAs(clip));
            Assert.That(sample.IsEmpty, Is.False);
            Assert.That(sample.CanSeek, Is.False);
            Assert.That(sample.Length.TotalSeconds, Is.EqualTo(clip.length).Within(0.01));

            sample.IsLoop = true;
            Assert.That(sample.IsLoop, Is.True);
            sample.Volume = 0.8f;
            Assert.That(sample.Volume, Is.EqualTo(0.4f).Within(1e-4f));
            sample.SetVolume(4f);
            Assert.That(sample.Volume, Is.EqualTo(0.5f).Within(1e-4f));
            sample.Speed = 1.5f;
            Assert.That(sample.Speed, Is.EqualTo(1.5f));
            sample.CurrentSec = 0.5;
            Assert.Throws<NotSupportedException>(() => _ = sample.CurrentSec);

            sample.Play();
            yield return null;
            Assert.That(sample.IsPlaying, Is.EqualTo(source.isPlaying));
            sample.Pause();
            Assert.That(sample.IsPlaying, Is.False);
            sample.PlayOneShot();
            sample.Stop();
            Assert.That(sample.IsPlaying, Is.False);
            Assert.That(source.time, Is.EqualTo(0f));

            sample.Dispose();
            sample.Dispose();
            Assert.Throws<ObjectDisposedException>(() => sample.Play());
            Assert.Throws<ObjectDisposedException>(() => _ = sample.IsPlaying);
            Assert.Throws<ObjectDisposedException>(() => sample.Volume = 1f);
            yield return null;
            yield return null;
            Assert.That(source == null, Is.True, "disposal destroys the audio source on the main thread");
        }

        /// <summary>Checks that asynchronous disposal releases the clip and source immediately.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator UnitySample_DisposeAsync_ReleasesTheSource()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var host = _objects.Create("AsyncAudioHost");
                var clip = AudioClip.Create("AsyncTone", 4410, 1, 44100, false);
                var sample = new UnityAudioSample(clip, host);

                await sample.DisposeAsync();
                await sample.DisposeAsync();
                await UniTask.Yield();

                Assert.That(host.GetComponent<AudioSource>() == null, Is.True);
                Assert.That(clip == null, Is.True);
                Assert.Throws<ObjectDisposedException>(() => sample.Stop());
            });
        }

        /// <summary>Checks a frame that crosses chart zero before the source is started in late update.</summary>
        /// <param name="preRoll">Whether the source is already running without a heard-position reference.</param>
        /// <param name="nextMs">The interval from the late start to the next frame, in milliseconds.</param>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LeadIn_KeepsFramesAcrossChartZero([Values] bool preRoll, [Values(0, 8)] int nextMs)
        {
            return UniTask.ToCoroutine(async () =>
            {
                var host = _objects.Create("SilentAudio");
                var clip = AudioClip.Create("Silent", 44100, 1, 44100, false);
                await using var sample = new UnityAudioSample(clip, host);
                PrivateMember.SetProperty(sample, nameof(AudioSampleWrap.CanSeek), true);
                Assert.That(AudioManager.TryCreatePreRollMusic(sample, 1), Is.Null);
                var services = _objects.Create("Services");
                services.SetActive(false);
                var manager = services.AddComponent<GamePlayManager>();
                var background = services.AddComponent<BGManager>();
                PrivateMember.SetField(background, "_videoPlayer", services.GetComponent<FFmpegVideoPlayer>());
                PrivateMember.SetField(manager, "_bgManager", background);
                PrivateMember.SetField(manager, "_noteAudioManager", services.AddComponent<NoteAudioManager>());
                PrivateMember.SetField(manager, "_audioSample", preRoll ? AudioSampleWrap.Empty : sample);
                PrivateMember.SetField(manager, "_audioStartTime", 1f);
                PrivateMember.SetField(manager, "_hasPreRollMusic", preRoll);
                PrivateMember.SetProperty(manager, nameof(GamePlayManager.State), GamePlayStatus.Running);
                PrivateMember.SetProperty(manager, nameof(GamePlayManager.ModInfo), new GameModInfo(new ModOptions(), new GameOptions()));

                var original = MajTimeline.TimeProvider;
                var clock = new UnityTimeProvider();
                var recorder = new IORecorder(new PlaybackSettings());
                var buttons = new SwitchStatus[InputClickFrame.ButtonCount];
                var sensors = new SwitchStatus[InputClickFrame.SensorCount];
                var clicks = new InputClickFrame();
                void Step(int timeMs)
                {
                    var ticks = timeMs * TimeSpan.TicksPerMillisecond;
                    var delta = (float)((ticks - clock.Ticks) / (double)TimeSpan.TicksPerSecond);
                    PrivateMember.SetProperty(clock, nameof(UnityTimeProvider.Ticks), ticks);
                    PrivateMember.Invoke(manager, "AudioTimeUpdate", 0L, 0L);
                    recorder.Record(buttons, sensors, clicks.AsReadOnly(), manager, delta);
                    clicks.Clear();
                }
                try
                {
                    MajTimeline.TimeProvider = clock;
                    PrivateMember.SetField(manager, "_timer", MajTimeline.CreateTimer());
                    Step(987);
                    buttons[0] = SwitchStatus.On;
                    clicks.GetButtonBuffer(0).Add(0);
                    Step(1018);
                    PrivateMember.Invoke(manager, "CompleteMusicLeadIn", 0f);
                    buttons[0] = SwitchStatus.Off;
                    Step(1018 + nextMs);
                }
                finally
                {
                    MajTimeline.TimeProvider = original;
                }

                var recording = recorder.Finish();
                Assert.That(recording, Is.Not.Null);
                Assert.That(recording!.Frames, Has.Length.EqualTo(3));
                Assert.That(recording.Frames[0].Time, Is.EqualTo(-0.013f).Within(1e-6f));
                var atStart = preRoll ? 0.018f : 0f;
                Assert.That(recording.Frames[1].Time, Is.EqualTo(atStart).Within(1e-6f));
                Assert.That(recording.Frames[2].Time, Is.EqualTo(atStart + nextMs / 1000f).Within(1e-6f));
                Assert.That(recording.Records, Has.Length.EqualTo(2));
                Assert.That(recording.Records[0].FrameIndex, Is.EqualTo(1));
                Assert.That(recording.Records[1].FrameIndex, Is.EqualTo(2));
            });
        }

        /// <summary>Checks that initialization with the Unity backend registers the manager and tolerates empty sound folders.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator AudioManager_InitWithUnityBackend()
        {
            var temporary = new TemporaryDirectory();
            var savedAssets = MajEnv.AssetsDirectory;
            try
            {
                temporary.Directory.CreateDirectory("SFX");
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.AssetsDirectory), temporary.Directory);
                PrivateMember.SetStaticField(typeof(AudioManager), "_isInited", false);
                var root = _objects.Create("AudioManager");
                root.SetActive(false);
                var manager = root.AddComponent<AudioManager>();
                manager.PlayDebug = true;
                root.SetActive(true);

                manager.Init();
                manager.Init();
                yield return null;

                Assert.That(MajdataPlay.Majdata<AudioManager>.Instance, Is.SameAs(manager));
                Assert.That(PrivateMember.GetStaticField<bool>(typeof(AudioManager), "_isInited"), Is.True);
                Assert.That(manager.GetSFX("answer.wav"), Is.SameAs(AudioSampleWrap.Empty));
                Assert.That(manager.LoadMusic(Path.Combine(temporary.Location, "missing.wav")), Is.SameAs(AudioSampleWrap.Empty));
            }
            finally
            {
                InputManager.ClearAllSubscriber();
                PrivateMember.SetStaticField(typeof(AudioManager), "_isInited", false);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.AssetsDirectory), savedAssets);
                temporary.Dispose();
            }
        }
    }
}
