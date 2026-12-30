using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Tests.Game.Misc.Support;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using MajdataPlay.Settings;
using ManagedBass;
using ManagedBass.Mix;
using NUnit.Framework;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies the sound effect registry, sample loading, mixing matrix and recorder factory of <see cref="AudioManager"/>
    /// without initializing an audio output; BASS runs on its silent device.
    /// </summary>
    public class AudioManagerTests
    {
        /// <summary>The value of the global mixer field before any mixer is created.</summary>
        private const int NoMixer = -114514;

        /// <summary>The BASS_DEVICE_REINIT flag, which ManagedBass does not name.</summary>
        private const DeviceInitFlags Reinitialize = (DeviceInitFlags)128;

        /// <summary>The created objects.</summary>
        private TestObjects _objects = null!;

        /// <summary>The installed default settings.</summary>
        private SettingsScope _settings = null!;

        /// <summary>The temporary directory for generated audio files.</summary>
        private TemporaryDirectory _temporary = null!;

        /// <summary>The manager under test.</summary>
        private AudioManager _manager = null!;

        /// <summary>The manager's sound effect list.</summary>
        private List<AudioSampleWrap> _samples = null!;

        /// <summary>The mixing matrix before the test.</summary>
        private float[,] _savedMatrix = new float[0, 0];

        /// <summary>A decoding mixer standing in for the global mixer.</summary>
        private int _mixer;

        /// <summary>Indicates that this test took exclusive control of the silent device.</summary>
        private bool _ownsOutputGain;

        /// <summary>The device keep-alive setting before the test installed its gain.</summary>
        private bool _savedDeviceNonStop;

        /// <summary>The global stream volume before the test installed its gain.</summary>
        private int _savedStreamVolume;

        /// <summary>Initializes BASS on the silent device once for the fixture.</summary>
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            BassTestSupport.InitNoSoundDevice();
        }

        /// <summary>Frees BASS after the fixture.</summary>
        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            BassTestSupport.FreeNoSoundDevice();
        }

        /// <summary>Creates the manager without running its lifecycle.</summary>
        [SetUp]
        public void SetUp()
        {
            _objects = new TestObjects();
            _settings = new SettingsScope();
            _temporary = new TemporaryDirectory();
            _savedMatrix = AudioManager.MixingMatrix;
            _manager = _objects.Add<AudioManager>();
            _samples = PrivateMember.GetField<List<AudioSampleWrap>>(_manager, "SFXSamples");
            _mixer = BassMix.CreateMixerStream(BassTestSupport.SampleRate, 2, BassFlags.MixerNonStop | BassFlags.Decode | BassFlags.Float);
        }

        /// <summary>Restores the static audio state and destroys the manager.</summary>
        [TearDown]
        public void TearDown()
        {
            PrivateMember.SetStaticField(typeof(AudioManager), "BassGlobalMixer", NoMixer);
            PrivateMember.SetStaticProperty(typeof(AudioManager), nameof(AudioManager.MixingMatrix), _savedMatrix);
            Bass.StreamFree(_mixer);
            if (_ownsOutputGain)
            {
                // Free the device with its remaining syncs before the next test uses it.
                if (Bass.CurrentDevice == Bass.NoSoundDevice)
                {
                    UnityMessages.Send(_manager, "OnDestroy");
                }
                Bass.DeviceNonStop = _savedDeviceNonStop;
                Bass.GlobalStreamVolume = _savedStreamVolume;
                BassTestSupport.InitNoSoundDevice();
                _ownsOutputGain = false;
            }
            if (ReferenceEquals(MajdataPlay.Majdata<AudioManager>.Instance, _manager))
            {
                MajdataPlay.Majdata<AudioManager>.Free();
            }
            _objects.Dispose();
            _temporary.Dispose();
            _settings.Dispose();
        }

        /// <summary>Checks that the selected backend is the active one, except for the OpenHarmony engine when it is not running.</summary>
        /// <param name="selected">The stored setting.</param>
        /// <param name="active">The backend that has to play.</param>
        [TestCase(SoundBackendOption.Unity, SoundBackendOption.Unity)]
        [TestCase(SoundBackendOption.Wasapi, SoundBackendOption.Wasapi)]
        [TestCase(SoundBackendOption.Asio, SoundBackendOption.Asio)]
        [TestCase(SoundBackendOption.BassSimple, SoundBackendOption.BassSimple)]
        [TestCase(SoundBackendOption.OHAudio, SoundBackendOption.Unity)]
        public void ActiveBackend_ReplacesAnEngineThatIsNotRunning(SoundBackendOption selected, SoundBackendOption active)
        {
            _settings.SystemSettings.Audio.Backend = selected;

            Assert.That(AudioManager.ActiveBackend, Is.EqualTo(active));
            Assert.That(_settings.SystemSettings.Audio.Backend, Is.EqualTo(selected), "The setting must survive the fallback.");
        }

        /// <summary>Checks that command groups can be used on a backend that has none.</summary>
        [Test]
        public void BeginGroup_DoesNothingWithoutAnEngine()
        {
            _settings.SystemSettings.Audio.Backend = SoundBackendOption.BassSimple;

            Assert.DoesNotThrow(() =>
            {
                using (AudioManager.BeginGroup())
                using (AudioManager.BeginGroup())
                {
                }
            });
        }

#if UNITY_STANDALONE
        /// <summary>Checks the stereo routing for every named speaker layout, and that other layouts play on the first two channels only.</summary>
        /// <param name="channels">The output channel count.</param>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(8)]
        [TestCase(10)]
        public void MixingMatrix_RoutesStereoToEachLayout(int channels)
        {
            var volumes = _settings.SystemSettings.Audio.Channel;
            volumes.FrontVolume = 0.9f;
            volumes.CenterAndLFEVolume = 0.8f;
            volumes.SideVolume = 0.7f;
            volumes.RearVolume = 0.6f;

            PrivateMember.InvokeStatic(typeof(AudioManager), "GenerateMixingMatrix", channels);
            var matrix = AudioManager.MixingMatrix;

            var expected = channels switch
            {
                1 => new float[,] { { 0.5f, 0.5f } },
                2 => new float[,] { { 0.9f, 0f }, { 0f, 0.9f } },
                3 => new float[,] { { 0.9f, 0f }, { 0f, 0.9f }, { 0.4f, 0.4f } },
                4 => new float[,] { { 0.9f, 0f }, { 0f, 0.9f }, { 0.6f, 0f }, { 0f, 0.6f } },
                6 => new float[,] { { 0.9f, 0f }, { 0f, 0.9f }, { 0.8f, 0f }, { 0f, 0.8f }, { 0.7f, 0f }, { 0f, 0.7f } },
                8 => new float[,] { { 0.9f, 0f }, { 0f, 0.9f }, { 0.8f, 0f }, { 0f, 0.8f }, { 0.7f, 0f }, { 0f, 0.7f }, { 0.6f, 0f }, { 0f, 0.6f } },
                _ => new float[channels, 2],
            };
            if (channels is 5 or 10)
            {
                expected[0, 0] = 0.9f;
                expected[1, 1] = 0.9f;
            }
            Assert.That(matrix, Is.EqualTo(expected));
        }
#endif

        /// <summary>Checks that forced mono sends both inputs equally to every audible speaker.</summary>
        /// <param name="channels">The output channel count.</param>
        /// <param name="audibleRows">The number of leading channels that play.</param>
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        [TestCase(3, 3)]
        [TestCase(4, 4)]
        [TestCase(5, 2)]
        [TestCase(6, 6)]
        [TestCase(8, 8)]
        [TestCase(10, 2)]
        public void MixingMatrix_ForceMono_UsesEqualWeights(int channels, int audibleRows)
        {
            _settings.SystemSettings.Audio.ForceMono = true;

            PrivateMember.InvokeStatic(typeof(AudioManager), "GenerateMixingMatrix", channels);
            var matrix = AudioManager.MixingMatrix;

            Assert.That(matrix.GetLength(0), Is.EqualTo(channels));
            Assert.That(matrix.GetLength(1), Is.EqualTo(2));
            for (var row = 0; row < channels; row++)
            {
                var expected = row < audibleRows ? 0.5f : 0f;
                Assert.That(matrix[row, 0], Is.EqualTo(expected));
                Assert.That(matrix[row, 1], Is.EqualTo(expected));
            }
        }

        /// <summary>Checks that playing a sound effect restarts it and applies the loop flag.</summary>
        [Test]
        public void PlaySFX_PlaysTheNamedSample()
        {
            var tap = AddSample("tap.wav", SFXSampleType.Tap);

            var played = _manager.PlaySFX("tap.wav", true);

            Assert.That(played, Is.SameAs(tap));
            Assert.That(tap.OneShots, Is.EqualTo(1));
            Assert.That(tap.IsLoop, Is.True);
            Assert.That(_manager.GetSFX("tap.wav"), Is.SameAs(tap));
        }

        /// <summary>Checks that a voice stops every other voice before playing.</summary>
        [Test]
        public void PlaySFX_VoiceStopsOtherVoices()
        {
            var first = AddSample("voice_a.wav", SFXSampleType.Voice);
            var second = AddSample("voice_b.wav", SFXSampleType.Voice);
            var tap = AddSample("tap.wav", SFXSampleType.Tap);

            _manager.PlaySFX("voice_b.wav");

            Assert.That(first.Stops, Is.EqualTo(1));
            Assert.That(second.Stops, Is.EqualTo(1));
            Assert.That(second.OneShots, Is.EqualTo(1));
            Assert.That(tap.Stops, Is.EqualTo(0));
        }

        /// <summary>Checks that unknown names return the empty sample and stopping them is harmless.</summary>
        [Test]
        public void UnknownSFX_ReturnsEmpty()
        {
            AddSample("tap.wav", SFXSampleType.Tap);

            Assert.That(_manager.PlaySFX("missing.wav"), Is.SameAs(AudioSampleWrap.Empty));
            Assert.That(_manager.GetSFX("missing.wav"), Is.SameAs(AudioSampleWrap.Empty));
            Assert.DoesNotThrow(() => _manager.StopSFX("missing.wav"));
        }

        /// <summary>Checks that stopping a named sound effect stops it.</summary>
        [Test]
        public void StopSFX_StopsTheNamedSample()
        {
            var bgm = AddSample("bgm.wav", SFXSampleType.BGM);

            _manager.StopSFX("bgm.wav");

            Assert.That(bgm.Stops, Is.EqualTo(1));
        }

        /// <summary>Checks that every sound effect group receives its configured volume and empty samples are skipped.</summary>
        [Test]
        public void ReadVolumeFromSettings_AppliesGroupVolumes()
        {
            var volume = _settings.UserSettings.Volume;
            volume.Answer = 0.11f;
            volume.Tap = 0.12f;
            volume.Ex = 0.13f;
            volume.Break = 0.14f;
            volume.Touch = 0.15f;
            volume.Hanabi = 0.16f;
            volume.BGM = 0.17f;
            volume.Slide = 0.18f;
            volume.Voice = 0.19f;
            var types = new[]
            {
                SFXSampleType.Answer, SFXSampleType.Tap, SFXSampleType.Ex, SFXSampleType.Break, SFXSampleType.Touch,
                SFXSampleType.Hanabi, SFXSampleType.BGM, SFXSampleType.Slide, SFXSampleType.Voice, (SFXSampleType)99,
            };
            var samples = new List<FakeAudioSample>();
            foreach (var type in types)
            {
                samples.Add(AddSample(type.ToString(), type));
            }
            var empty = AddSample("empty", SFXSampleType.Tap, true);
            _samples.Add(null!);

            _manager.ReadVolumeFromSettings();

            var expected = new[] { 0.11f, 0.12f, 0.13f, 0.14f, 0.15f, 0.16f, 0.17f, 0.18f, 0.19f, 1f };
            for (var i = 0; i < samples.Count; i++)
            {
                Assert.That(samples[i].LastSetVolume, Is.EqualTo(expected[i]), types[i].ToString());
            }
            Assert.That(empty.LastSetVolume, Is.EqualTo(-1f));
        }

        /// <summary>Checks that the debug input handler plays the answer sound for buttons and the touch sound for sensors.</summary>
        [Test]
        public void OnAnyAreaDown_PlaysFeedbackForPresses()
        {
            var answer = AddSample("answer.wav", SFXSampleType.Answer);
            var touch = AddSample("touch.wav", SFXSampleType.Touch);

            Invoke("OnAnyAreaDown", new InputEventArgs { IsButton = true, OldStatus = SwitchStatus.Off, Status = SwitchStatus.On });
            Invoke("OnAnyAreaDown", new InputEventArgs { IsButton = false, OldStatus = SwitchStatus.Off, Status = SwitchStatus.On });
            Invoke("OnAnyAreaDown", new InputEventArgs { IsButton = true, OldStatus = SwitchStatus.On, Status = SwitchStatus.Off });

            Assert.That(answer.OneShots, Is.EqualTo(1));
            Assert.That(touch.OneShots, Is.EqualTo(1));
        }

        /// <summary>Checks that loading a missing file or using an unknown backend returns the empty sample.</summary>
        [Test]
        public void LoadMusic_MissingFileOrUnknownBackend_ReturnsEmpty()
        {
            var wav = WriteWave("track.wav");

            Assert.That(_manager.LoadMusic(_temporary.Location + "/missing.wav"), Is.SameAs(AudioSampleWrap.Empty));
            _settings.SystemSettings.Audio.Backend = (SoundBackendOption)99;
            Assert.That(_manager.LoadMusic(wav), Is.SameAs(AudioSampleWrap.Empty));
            Assert.That(_manager.LoadMusicFromUri(new Uri("https://example.invalid/a.wav")), Is.SameAs(AudioSampleWrap.Empty));
        }

        /// <summary>Checks that the BASS backends create the matching sample types.</summary>
        [Test]
        public void LoadMusic_BassBackends_CreateMatchingSamples()
        {
            var wav = WriteWave("track.wav");
            PrivateMember.SetStaticField(typeof(AudioManager), "BassGlobalMixer", _mixer);
            PrivateMember.SetStaticProperty(typeof(AudioManager), nameof(AudioManager.MixingMatrix), new float[,] { { 1f, 0f }, { 0f, 1f } });

            _settings.SystemSettings.Audio.Backend = SoundBackendOption.BassSimple;
            using var simple = _manager.LoadMusic(wav, false);
            _settings.SystemSettings.Audio.Backend = SoundBackendOption.Wasapi;
            using var mixed = _manager.LoadMusic(wav, false);
            _settings.SystemSettings.Audio.Backend = SoundBackendOption.Asio;
            using var asio = _manager.LoadMusic(wav, true, true);

            Assert.That(simple, Is.TypeOf<BassSimpleAudioSample>());
            Assert.That(mixed, Is.TypeOf<BassAudioSample>());
            Assert.That(asio, Is.TypeOf<BassAudioSample>());
            Assert.That(simple.Length.TotalSeconds, Is.EqualTo(0.25).Within(0.01));
        }

        /// <summary>Checks the asynchronous loaders on every backend outcome that needs no network.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoadMusicAsync_ReturnsSamplesOrEmpty()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var wav = WriteWave("async.wav");
                PrivateMember.SetStaticField(typeof(AudioManager), "BassGlobalMixer", _mixer);
                PrivateMember.SetStaticProperty(typeof(AudioManager), nameof(AudioManager.MixingMatrix), new float[,] { { 1f, 0f }, { 0f, 1f } });

                _settings.SystemSettings.Audio.Backend = SoundBackendOption.BassSimple;
                var simple = await _manager.LoadMusicAsync(wav, false);
                _settings.SystemSettings.Audio.Backend = SoundBackendOption.Wasapi;
                var mixed = await _manager.LoadMusicAsync(wav, false);
                var missing = await _manager.LoadMusicAsync(_temporary.Location + "/missing.wav");
                _settings.SystemSettings.Audio.Backend = (SoundBackendOption)99;
                var unknown = await _manager.LoadMusicAsync(wav);
                var unknownUri = await _manager.LoadMusicFromUriAsync(new Uri("https://example.invalid/a.wav"));

                Assert.That(simple, Is.TypeOf<BassSimpleAudioSample>());
                Assert.That(mixed, Is.TypeOf<BassAudioSample>());
                Assert.That(missing, Is.SameAs(AudioSampleWrap.Empty));
                Assert.That(unknown, Is.SameAs(AudioSampleWrap.Empty));
                Assert.That(unknownUri, Is.SameAs(AudioSampleWrap.Empty));
                simple.Dispose();
                mixed.Dispose();
            });
        }

        /// <summary>Checks that an SDK redirect feeds both BASS backends and the stream owns the response.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ChartPreview_UsesSdkStreamForBass()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var http = new StubHttpScope();
                var endpoint = new ApiEndpoint { Url = new Uri("https://api.invalid/prefix/api/") };
                var id = Guid.NewGuid();
                var source = DownloadSource.ForChart(MajEnv.Online.GetContext(endpoint).Client.Files, id, OnlineChartResourceKind.Track);
                var track = new Uri("https://cdn.invalid/preview.wav");
                var wav = BassTestSupport.CreateSquareWave(2, 22050, 0.5f);
                PrivateMember.SetStaticField(typeof(AudioManager), "BassGlobalMixer", _mixer);
                PrivateMember.SetStaticProperty(typeof(AudioManager), nameof(AudioManager.MixingMatrix), new float[,] { { 1f, 0f }, { 0f, 1f } });
                foreach (var backend in new[] { SoundBackendOption.BassSimple, SoundBackendOption.Wasapi })
                {
                    _settings.SystemSettings.Audio.Backend = backend;
                    using var stream = new MemoryStream(wav, false);
                    http.Responder = request =>
                    {
                        if (request.RequestUri == track)
                        {
                            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
                        }
                        var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                        redirect.Headers.Location = track;
                        return redirect;
                    };
                    using (var preview = await _manager.LoadMusicFromSourceAsync(source))
                    {
                        Assert.That(preview.IsEmpty, Is.False);
                        Assert.That(preview.CanSeek, Is.False);
                    }
                    await UniTask.SwitchToMainThread();
                    Assert.That(stream.CanRead, Is.False);
                }
                Assert.That(http.Requests, Has.Length.EqualTo(4));
                Assert.That(http.Requests[0].Uri.AbsolutePath, Is.EqualTo($"/prefix/api/maichart/{id}/track"));
                Assert.That(http.Requests[1].Uri, Is.EqualTo(track));
            });
        }

        /// <summary>Checks which backends can create a recorder without an initialized output.</summary>
        [Test]
        public void CreateAudioRecorder_DependsOnTheBackend()
        {
            _settings.SystemSettings.Audio.Backend = SoundBackendOption.Unity;
            Assert.Throws<NotSupportedException>(() => _manager.CreateAudioRecorder());

            _settings.SystemSettings.Audio.Backend = SoundBackendOption.Wasapi;
#if UNITY_STANDALONE_WIN
            Assert.Throws<InvalidOperationException>(() => _manager.CreateAudioRecorder(), "no global mixer yet");

            PrivateMember.SetStaticField(typeof(AudioManager), "BassGlobalMixer", _mixer);
            Assert.Throws<InvalidOperationException>(() => _manager.CreateAudioRecorder(), "WASAPI is not initialized");

            _settings.SystemSettings.Audio.Backend = SoundBackendOption.Asio;
            using var recorder = _manager.CreateAudioRecorder();
            Assert.That(recorder.Channels, Is.EqualTo(2));
            Assert.That(recorder.SampleRate, Is.EqualTo(BassTestSupport.SampleRate));
#else
            Assert.Throws<NotSupportedException>(() => _manager.CreateAudioRecorder());
            _settings.SystemSettings.Audio.Backend = SoundBackendOption.Asio;
            Assert.Throws<NotSupportedException>(() => _manager.CreateAudioRecorder());
#endif
        }

        /// <summary>Checks that the ASIO control panel is only opened for the ASIO backend and pause notifications are accepted.</summary>
        [Test]
        public void AsioPanelAndPause_AreSafeForOtherBackends()
        {
            _settings.SystemSettings.Audio.Backend = SoundBackendOption.Unity;

            Assert.DoesNotThrow(() => _manager.OpenAsioPannel());
            Assert.DoesNotThrow(() => PrivateMember.Invoke(_manager, "OnAppPause", null, true));
        }

        /// <summary>Checks that the playback volume still applies after every format change of the device, which frees the effect.</summary>
        /// <param name="volume">The requested master volume, including mute.</param>
        [TestCase(0.3f)]
        [TestCase(0f)]
        public void OutputFormatChange_KeepsThePlaybackVolume(float volume)
        {
            using var music = PlayMusicWithOutputGain(volume, out var expectedPeak);
            Assert.That(MeasureOutputPeak(), Is.EqualTo(expectedPeak).Within(0.005f), "before the first change");

            for (var i = 0; i < 6; i++)
            {
                var sampleRate = ChangeOutputFormat();
                Assert.That(MeasureOutputPeak(), Is.EqualTo(expectedPeak).Within(0.005f), $"change {i} to {sampleRate} Hz");
            }
        }

        /// <summary>Checks that a failed replacement protects playing streams and retries without scaling sources twice.</summary>
        /// <param name="volume">The requested master volume, including mute.</param>
        [TestCase(0.3f)]
        [TestCase(0f)]
        public void OutputGain_RebuildFailureProtectsPlaybackAndRetries(float volume)
        {
            using var music = PlayMusicWithOutputGain(volume, out var expectedPeak);
            Assert.That(MeasureOutputPeak(), Is.EqualTo(expectedPeak).Within(0.005f));

            FailOutputGainReplacement();

            Assert.That(AudioManager.BassSourceGain, Is.EqualTo(1f), "new sources must not apply the master gain twice");
            // BASS rounds the stream gain back to integer units when queried.
            Assert.That(Bass.GlobalStreamVolume, Is.EqualTo((int)(volume * 10000)).Within(1));
            // BASS ramps changes to the stream volume over the first block.
            var tolerance = volume == 0f ? 0f : 0.005f;
            var settled = SpinWait.SpinUntil(() => Math.Abs(MeasureOutputPeak() - expectedPeak) <= tolerance, 1000);
            Assert.That(settled, Is.True, "the playing track must keep its volume while the effect is unavailable");

            music.SetVolume(1f);
            UnityMessages.Send(_manager, "Update");
            Assert.That(Bass.GlobalStreamVolume, Is.EqualTo(10000), "the new output effect must take over");
            Assert.That(MeasureOutputPeak(), Is.EqualTo(expectedPeak).Within(0.005f));
            _settings.UserSettings.Volume.Global = 0.6f;
            _manager.ReadVolumeFromSettings();
            Assert.That(MeasureOutputPeak(), Is.EqualTo(0.3f).Within(0.005f));
        }

        /// <summary>Checks that recovering in the background respects the pause mute until the app resumes.</summary>
        [Test]
        public void OutputGain_RecoveryWhilePausedStaysMutedUntilResume()
        {
            using var music = PlayMusicWithOutputGain(0.3f, out var expectedPeak);
            var savedMusicVolume = Bass.GlobalMusicVolume;
            var savedSampleVolume = Bass.GlobalSampleVolume;
            try
            {
                PrivateMember.InvokeStatic(typeof(AudioManager), "SetBassOutputPaused", true);
                FailOutputGainReplacement();
                Assert.That(Bass.GlobalStreamVolume, Is.Zero);

                ChangeOutputFormat();
                Assert.That(Bass.GlobalStreamVolume, Is.Zero);
                Assert.That(MeasureOutputPeak(), Is.Zero);

                PrivateMember.InvokeStatic(typeof(AudioManager), "SetBassOutputPaused", false);
                Assert.That(MeasureOutputPeak(), Is.EqualTo(expectedPeak).Within(0.005f));
            }
            finally
            {
                Bass.GlobalMusicVolume = savedMusicVolume;
                Bass.GlobalSampleVolume = savedSampleVolume;
            }
        }

        /// <summary>Checks that Awake registers the manager as the singleton.</summary>
        [Test]
        public void Awake_RegistersSingleton()
        {
            UnityMessages.Send(_manager, "Awake");

            Assert.That(MajdataPlay.Majdata<AudioManager>.Instance, Is.SameAs(_manager));
        }

        /// <summary>Checks that destruction with a BASS backend disposes every sample, frees BASS and does not restore the output gain.</summary>
        /// <param name="pending">Whether the manager is waiting to restore the output effect.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void OnDestroy_BassBackend_DisposesSamplesAndFreesBass(bool pending)
        {
            var tap = AddSample("tap.wav", SFXSampleType.Tap);
            _samples.Add(null!);
            InstallOutputGain();
            if (pending)
            {
                FailOutputGainReplacement();
            }
            UnityMessages.Send(_manager, "OnDestroy");

            Assert.That(tap.Disposals, Is.EqualTo(1));
            Assert.That(PrivateMember.GetStaticField<int>(typeof(AudioManager), "s_bassDeviceOutputStream"), Is.EqualTo(0));
            Assert.That(PrivateMember.GetStaticField<BassOutputGain?>(typeof(AudioManager), "s_bassOutputGain"), Is.Null);
            Assert.That(PrivateMember.GetStaticField<bool>(typeof(AudioManager), "s_outputGainPending"), Is.False);
            Assert.That(Bass.GlobalStreamVolume, Is.EqualTo(10000));
        }

        /// <summary>Checks that destruction with the Unity backend leaves the samples alone.</summary>
        [Test]
        public void OnDestroy_UnityBackend_KeepsSamples()
        {
            var tap = AddSample("tap.wav", SFXSampleType.Tap);
            _settings.SystemSettings.Audio.Backend = SoundBackendOption.Unity;

            UnityMessages.Send(_manager, "OnDestroy");

            Assert.That(tap.Disposals, Is.EqualTo(0));
        }

        /// <summary>Plays a sine on the silent device at a playback volume below one.</summary>
        /// <param name="volume">The master volume to apply to the test signal.</param>
        /// <param name="expectedPeak">The peak after applying the master volume.</param>
        /// <returns>The playing test signal.</returns>
        private AudioSampleWrap PlayMusicWithOutputGain(float volume, out float expectedPeak)
        {
            const float Amplitude = 0.5f;
            expectedPeak = Amplitude * volume;
            _settings.UserSettings.Volume.Global = volume;
            InstallOutputGain();
            var file = _temporary.Directory.CreateFile("music.wav");
            file.WriteAllBytes(BassTestSupport.CreateSineWave(2, BassTestSupport.SampleRate * 20, Amplitude));
            var music = _manager.LoadMusic(file.Location, false);
            music.Play();
            return music;
        }

        /// <summary>Applies the playback volume to the silent device like the BassSimple backend.</summary>
        private void InstallOutputGain()
        {
            if (!BassTestSupport.OwnsDevice || Bass.CurrentDevice != Bass.NoSoundDevice)
            {
                Assert.Ignore("This test must own the silent device to reinitialize or free it.");
            }
            _savedDeviceNonStop = Bass.DeviceNonStop;
            _savedStreamVolume = Bass.GlobalStreamVolume;
            _ownsOutputGain = true;
            Bass.DeviceNonStop = true;
            Bass.GlobalStreamVolume = 10000;
            _settings.SystemSettings.Audio.Backend = SoundBackendOption.BassSimple;
            PrivateMember.InvokeStatic(typeof(AudioManager), "ConfigureBassOutputGain", SoundBackendOption.BassSimple);
        }

        /// <summary>Substitutes a valid sample channel that BASS cannot attach effects to for one refresh.</summary>
        private void FailOutputGainReplacement()
        {
            var manager = typeof(AudioManager);
            var output = PrivateMember.GetStaticField<int>(manager, "s_bassDeviceOutputStream");
            var sample = Bass.CreateSample(2048, BassTestSupport.SampleRate, 1, 1, BassFlags.Default);
            Assert.That(sample, Is.Not.Zero, Bass.LastError.ToString());
            try
            {
                var channel = Bass.SampleGetChannel(sample);
                Assert.That(Bass.ChannelGetInfo(channel, out _), Is.True, Bass.LastError.ToString());
                PrivateMember.GetStaticField<BassOutputGain>(manager, "s_bassOutputGain").Dispose();
                PrivateMember.SetStaticField(manager, "s_bassDeviceOutputStream", channel);
                _manager.ReadVolumeFromSettings();
            }
            finally
            {
                PrivateMember.SetStaticField(manager, "s_bassDeviceOutputStream", output);
                Bass.SampleFree(sample);
            }
        }

        /// <summary>Switches the silent device to a different rate and waits for the replacement effect.</summary>
        /// <returns>The new device sample rate in Hz.</returns>
        private static int ChangeOutputFormat()
        {
            var sampleRate = Bass.Info.SampleRate == 48000 ? BassTestSupport.SampleRate : 48000;
            var stream = PrivateMember.GetStaticField<int>(typeof(AudioManager), "s_bassDeviceOutputStream");
            Assert.That(Bass.Init(Bass.NoSoundDevice, sampleRate, Reinitialize), Is.True, Bass.LastError.ToString());
            var isFreed = SpinWait.SpinUntil(() => !Bass.ChannelGetInfo(stream, out _), 5000);
            Assert.That(isFreed, Is.True, "BASS must free the output stream");

            var restored = SpinWait.SpinUntil(() =>
            {
                var gain = PrivateMember.GetStaticField<BassOutputGain?>(typeof(AudioManager), "s_bassOutputGain");
                if (gain is null)
                {
                    return false;
                }
                var replacement = PrivateMember.GetField<int>(gain, "_channel");
                return Bass.ChannelGetInfo(replacement, out var info) && info.Frequency == sampleRate;
            }, 1000);
            Assert.That(restored, Is.True, $"the gain must move to the {sampleRate} Hz stream");
            return sampleRate;
        }

        /// <summary>Measures the peak behind all effects of the silent device over at least a tenth of a second.</summary>
        /// <returns>The largest absolute sample in the measured output.</returns>
        private static float MeasureOutputPeak()
        {
            const int SampleCount = 9600;
            var peak = 0f;
            var count = 0;
            var block = new float[SampleCount];
            DSPProcedure procedure = (_, _, buffer, length, _) =>
            {
                var samples = Math.Min(length / sizeof(float), block.Length);
                Marshal.Copy(buffer, block, 0, samples);
                for (var i = 0; i < samples; i++)
                {
                    peak = Math.Max(peak, Math.Abs(block[i]));
                }
                Interlocked.Add(ref count, samples);
            };
            var output = Bass.CreateStream(0, 0, BassFlags.Default, StreamProcedureType.Device);
            var dsp = Bass.ChannelSetDSP(output, procedure, IntPtr.Zero, int.MinValue);
            Assert.That(dsp, Is.Not.Zero, Bass.LastError.ToString());
            var isMeasured = SpinWait.SpinUntil(() => Volatile.Read(ref count) >= SampleCount, 5000);
            Bass.ChannelRemoveDSP(output, dsp);
            GC.KeepAlive(procedure);
            Assert.That(isMeasured, Is.True, "the device must play");
            return peak;
        }

        /// <summary>Adds a fake sound effect to the manager.</summary>
        /// <param name="name">The sample name.</param>
        /// <param name="type">The sound effect group.</param>
        /// <param name="isEmpty">Whether the sample is empty.</param>
        /// <returns>The added sample.</returns>
        private FakeAudioSample AddSample(string name, SFXSampleType type, bool isEmpty = false)
        {
            var sample = new FakeAudioSample(name, type, isEmpty);
            _samples.Add(sample);
            return sample;
        }

        /// <summary>Invokes a private input handler of the manager.</summary>
        /// <param name="name">The method name.</param>
        /// <param name="args">The event.</param>
        private void Invoke(string name, InputEventArgs args)
        {
            PrivateMember.Invoke(_manager, name, this, args);
        }

        /// <summary>Writes a quarter second WAV file.</summary>
        /// <param name="name">The file name.</param>
        /// <returns>The file location.</returns>
        private string WriteWave(string name)
        {
            var file = _temporary.Directory.CreateFile(name);
            file.WriteAllBytes(BassTestSupport.CreateSquareWave(2, BassTestSupport.SampleRate / 4, 0.5f));
            return file.Location;
        }
    }
}
