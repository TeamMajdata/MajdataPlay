using System;
using System.Collections;
using System.Runtime.InteropServices;
using Cysharp.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Settings;
using ManagedBass;
using ManagedBass.Mix;
using NUnit.Framework;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies the BASS backed samples <see cref="BassSimpleAudioSample"/> and <see cref="BassAudioSample"/> on the silent
    /// BASS device, so no audio hardware is opened.
    /// </summary>
    public class BassAudioSampleTests
    {
        /// <summary>The temporary directory holding generated WAV files.</summary>
        private TemporaryDirectory _temporary = null!;

        /// <summary>The installed default settings.</summary>
        private SettingsScope _settings = null!;

        /// <summary>The decoding mixer standing in for the global output mixer.</summary>
        private int _mixer;

        /// <summary>The mixing matrix before the test.</summary>
        private float[,] _savedMatrix = new float[0, 0];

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

        /// <summary>Creates the temporary directory, settings and the decoding mixer.</summary>
        [SetUp]
        public void SetUp()
        {
            _temporary = new TemporaryDirectory();
            _settings = new SettingsScope();
            _settings.UserSettings.Volume.Global = 0.5f;
            _savedMatrix = AudioManager.MixingMatrix;
            PrivateMember.SetStaticProperty(typeof(AudioManager), nameof(AudioManager.MixingMatrix), new float[,] { { 1f, 0f }, { 0f, 1f } });
            _mixer = BassMix.CreateMixerStream(BassTestSupport.SampleRate, 2, BassFlags.MixerNonStop | BassFlags.Decode | BassFlags.Float);
            Assert.That(_mixer, Is.Not.Zero, Bass.LastError.ToString());
        }

        /// <summary>Frees the mixer and restores the settings.</summary>
        [TearDown]
        public void TearDown()
        {
            Bass.StreamFree(_mixer);
            PrivateMember.SetStaticProperty(typeof(AudioManager), nameof(AudioManager.MixingMatrix), _savedMatrix);
            _settings.Dispose();
            _temporary.Dispose();
        }

        /// <summary>Exercises two float WAV decodes with over-range peaks, a sub-PCM16 value and a seek.</summary>
        [Test]
        public void PreRoll_FloatRoundTripPreservesPeaksAndLowBits()
        {
            var data = BassTestSupport.CreateSquareWave(2, 4096, 0.25f);
            using var reader = BassPcmReader.TryCreate(data);
            Assert.That(reader, Is.Not.Null);
            Assert.That(reader!.FrameBytes, Is.EqualTo(8));
            using var initial = new PreRollTrackWav(reader, 5);
            var wav = new AnswerTrackWav(initial);
            var buffer = new byte[(int)wav.Length];
            Assert.That(wav.Read(0, buffer), Is.EqualTo(buffer.Length));
            var body = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer.AsSpan(AnswerTrackWav.FloatHeaderSize));
            body[10] = 1.125f;
            body[11] = -0.000001f;
            using var decoded = BassPcmReader.TryCreate(buffer);
            Assert.That(decoded, Is.Not.Null);
            Assert.That(decoded!.FrameCount, Is.EqualTo(4101));
            var pair = new byte[8];
            Assert.That(decoded.ReadFrames(5, pair), Is.EqualTo(8));
            Assert.That(BitConverter.ToSingle(pair, 0), Is.EqualTo(1.125f));
            Assert.That(BitConverter.ToSingle(pair, 4), Is.EqualTo(-0.000001f));
            Assert.That(decoded.ReadFrames(0, pair), Is.EqualTo(8));
            Assert.That(pair, Is.All.Zero);
            Assert.That(decoded.ReadFrames(4100, pair), Is.EqualTo(8));
            Assert.That(decoded.ReadFrames(4101, pair), Is.Zero);
        }

        /// <summary>Checks the length, seeking and looping of a simple sample.</summary>
        [Test]
        public void Simple_ReportsLengthSeekAndLoop()
        {
            using var sample = BassSimpleAudioSample.Create(WriteWave("simple.wav", 22050, 0.5f), normalize: false);

            Assert.That(sample.IsEmpty, Is.False);
            Assert.That(sample.CanSeek, Is.True);
            Assert.That(sample.Length.TotalSeconds, Is.EqualTo(0.5).Within(0.01));
            Assert.That(sample.IsPlaying, Is.False);

            sample.CurrentSec = 0.25;
            Assert.That(sample.CurrentSec, Is.EqualTo(0.25).Within(0.01));

            sample.IsLoop = true;
            Assert.That(sample.IsLoop, Is.True);
            sample.IsLoop = false;
            Assert.That(sample.IsLoop, Is.False);
        }

        /// <summary>Checks the transport controls of a simple sample on the silent device.</summary>
        [Test]
        public void Simple_PlayPauseStop()
        {
            using var sample = BassSimpleAudioSample.Create(WriteWave("transport.wav", 44100, 0.5f), normalize: false);

            sample.Play();
            Assert.That(sample.IsPlaying, Is.True);
            sample.Pause();
            Assert.That(sample.IsPlaying, Is.False);
            sample.CurrentSec = 0.5;
            sample.PlayOneShot();
            Assert.That(sample.IsPlaying, Is.True);
            sample.Stop();
            Assert.That(sample.IsPlaying, Is.False);
            Assert.That(sample.CurrentSec, Is.EqualTo(0).Within(0.01));
        }

        /// <summary>Checks that volume is clamped and scaled by the gain and the global volume.</summary>
        [Test]
        public void Simple_VolumeUsesGainAndGlobalVolume()
        {
            using var plain = BassSimpleAudioSample.Create(WriteWave("plain.wav", 4410, 0.5f), normalize: false);
            using var normalized = BassSimpleAudioSample.Create(WriteWave("normalized.wav", 4410, 0.5f), normalize: true);

            plain.Volume = 0.8f;
            Assert.That(plain.Volume, Is.EqualTo(0.4f).Within(1e-4f));
            plain.SetVolume(5f);
            Assert.That(plain.Volume, Is.EqualTo(1f).Within(1e-4f), "clamped to two, then halved");
            normalized.SetVolume(1f);
            Assert.That(normalized.Volume, Is.EqualTo(1f).Within(0.05f), "a half amplitude source doubles its gain");
        }

        /// <summary>Checks that muted playback leaves relative music and effect gains intact for capture.</summary>
        [Test]
        public void OutputGain_KeepsSourceVolumesIndependentOfMaster()
        {
            using var output = new BassOutputGain(_mixer, 0f);
            var previous = PrivateMember.GetStaticField<BassOutputGain?>(typeof(AudioManager), "s_bassOutputGain");
            PrivateMember.SetStaticField(typeof(AudioManager), "s_bassOutputGain", output);
            try
            {
                _settings.UserSettings.Volume.Global = 0f;
                using var simple = BassSimpleAudioSample.Create(WriteWave("simple.wav", 4410, 0.5f), normalize: false);
                using var mixed = BassAudioSample.Create(WriteWave("mixed.wav", 4410, 0.5f), _mixer, normalize: false);
                simple.SetVolume(0.8f);
                mixed.SetVolume(0.6f);
                Assert.That(simple.Volume, Is.EqualTo(0.8f).Within(1e-4f));
                Assert.That(mixed.Volume, Is.EqualTo(0.6f).Within(1e-4f));
                _settings.UserSettings.Volume.Global = 0.5f;
                simple.SetVolume(0.8f);
                mixed.SetVolume(0.6f);
                Assert.That(simple.Volume, Is.EqualTo(0.8f).Within(1e-4f));
                Assert.That(mixed.Volume, Is.EqualTo(0.6f).Within(1e-4f));
            }
            finally
            {
                PrivateMember.SetStaticField(typeof(AudioManager), "s_bassOutputGain", previous);
            }
        }

        /// <summary>Checks that a mixed sample keeps its stereo sides apart unless mono output is forced.</summary>
        /// <param name="isForceMono">Whether mono output is forced.</param>
        /// <param name="left">The expected left level.</param>
        /// <param name="right">The expected right level.</param>
        [TestCase(false, 0.5f, -0.25f)]
        [TestCase(true, 0.125f, 0.125f)]
        public void Mixed_ForceMono_AveragesBothSides(bool isForceMono, float left, float right)
        {
            _settings.SystemSettings.Audio.ForceMono = isForceMono;
            _settings.UserSettings.Volume.Global = 1f;
            var samples = new short[BassTestSupport.SampleRate * 2];
            for (var i = 0; i < samples.Length; i += 2)
            {
                samples[i] = 16384;
                samples[i + 1] = -8192;
            }
            var file = _temporary.Directory.CreateFile("sides.wav");
            file.WriteAllBytes(BassTestSupport.CreateWav(2, samples));
            using var sample = BassAudioSample.Create(file.Location, _mixer, normalize: false);
            sample.CurrentSec = 0;
            sample.Play();

            var mixed = new float[BassTestSupport.SampleRate / 2];
            var bytes = Bass.ChannelGetData(_mixer, mixed, mixed.Length * sizeof(float));

            Assert.That(bytes, Is.EqualTo(mixed.Length * sizeof(float)));
            Assert.That(mixed[mixed.Length - 2], Is.EqualTo(left).Within(0.001f));
            Assert.That(mixed[mixed.Length - 1], Is.EqualTo(right).Within(0.001f));
        }

        /// <summary>Checks that speed changes only apply to samples created for them.</summary>
        [Test]
        public void Simple_SpeedChangeNeedsTempoSupport()
        {
            using var fixedSpeed = BassSimpleAudioSample.Create(WriteWave("fixed.wav", 4410, 0.5f), false, false);
            using var variable = BassSimpleAudioSample.Create(WriteWave("variable.wav", 4410, 0.5f), false, true);

            fixedSpeed.Speed = 2f;
            variable.Speed = 1.5f;

            Assert.That(fixedSpeed.Speed, Is.EqualTo(1f));
            Assert.That(variable.Speed, Is.EqualTo(1.5f).Within(1e-3f));
        }

        /// <summary>Checks that a disposed simple sample rejects further use and tolerates repeated disposal.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Simple_DisposedSample_ThrowsAndDisposesOnce()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var sample = await BassSimpleAudioSample.CreateAsync(WriteWave("async.wav", 4410, 0.5f), normalize: false);

                sample.Dispose();
                await sample.DisposeAsync();

                Assert.Throws<ObjectDisposedException>(() => _ = sample.IsPlaying);
                Assert.Throws<ObjectDisposedException>(() => sample.Play());
                Assert.Throws<ObjectDisposedException>(() => sample.Pause());
                Assert.Throws<ObjectDisposedException>(() => sample.Stop());
                Assert.Throws<ObjectDisposedException>(() => sample.PlayOneShot());
                Assert.Throws<ObjectDisposedException>(() => _ = sample.Volume);
                Assert.Throws<ObjectDisposedException>(() => sample.Speed = 1f);
                Assert.Throws<ObjectDisposedException>(() => _ = sample.Speed);
                Assert.Throws<ObjectDisposedException>(() => sample.IsLoop = true);
                Assert.Throws<ObjectDisposedException>(() => _ = sample.IsLoop);
                Assert.Throws<ObjectDisposedException>(() => _ = sample.CurrentSec);
                Assert.Throws<ObjectDisposedException>(() => sample.CurrentSec = 1);
                Assert.Throws<ObjectDisposedException>(() => sample.Volume = 1);
            });
        }

        /// <summary>Checks that an undecodable file and an invalid handle are rejected.</summary>
        [Test]
        public void Simple_InvalidInput_Throws()
        {
            var garbage = _temporary.Directory.CreateFile("garbage.wav");
            garbage.WriteAllBytes(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 });

            Assert.That(() => BassSimpleAudioSample.Create(garbage.Location),
                Throws.InstanceOf<ArgumentOutOfRangeException>().Or.InstanceOf<BassException>());
            Assert.Throws<ArgumentException>(() => new BassSimpleAudioSample(0, AudioLevel.Unmeasured));
        }

        /// <summary>Checks that a simple sample can wrap a stream created elsewhere.</summary>
        [Test]
        public void Simple_PublicConstructor_WrapsAStream()
        {
            var wav = BassTestSupport.CreateSquareWave(2, 22050, 0.5f);
            var stream = Bass.CreateStream(wav, 0, wav.Length, BassFlags.Default);

            using var sample = new BassSimpleAudioSample(stream, AudioLevel.Unmeasured);

            Assert.That(sample.Length.TotalSeconds, Is.EqualTo(0.5).Within(0.01));
            Assert.That(sample.CanSeek, Is.False);
            Assert.Throws<NotSupportedException>(() => _ = sample.CurrentSec);
        }

        /// <summary>Checks the length, seeking, looping and volume of a mixer sample.</summary>
        [Test]
        public void Mixer_ReportsLengthSeekLoopAndVolume()
        {
            using var sample = BassAudioSample.Create(WriteWave("mixer.wav", 22050, 0.5f), _mixer, normalize: false);

            Assert.That(sample.IsEmpty, Is.False);
            Assert.That(sample.Length.TotalSeconds, Is.EqualTo(0.5).Within(0.01));
            sample.CurrentSec = 0.2;
            Assert.That(sample.CurrentSec, Is.EqualTo(0.2).Within(0.02));
            sample.IsLoop = true;
            sample.IsLoop = true;
            Assert.That(sample.IsLoop, Is.True);
            sample.IsLoop = false;
            sample.IsLoop = false;
            Assert.That(sample.IsLoop, Is.False);
            sample.SetVolume(0.6f);
            Assert.That(sample.Volume, Is.EqualTo(0.3f).Within(1e-3f));
        }

        /// <summary>Checks that the mixer pause flag drives the playing state of a mixer sample.</summary>
        [Test]
        public void Mixer_PlayPauseStop()
        {
            using var sample = BassAudioSample.Create(WriteWave("mixer-transport.wav", 22050, 0.5f), _mixer, normalize: true);

            var decode = PrivateMember.GetField<int>(sample, "_decode");
            Assert.That(sample.IsPlaying, Is.False);
            sample.Play();
            Assert.That(BassMix.ChannelHasFlag(decode, BassFlags.MixerChanPause), Is.False);
            sample.Pause();
            Assert.That(BassMix.ChannelHasFlag(decode, BassFlags.MixerChanPause), Is.True);
            Assert.That(sample.IsPlaying, Is.False);
            sample.CurrentSec = 0.2;
            sample.PlayOneShot();
            Assert.That(BassMix.ChannelHasFlag(decode, BassFlags.MixerChanPause), Is.False);
            Assert.That(sample.CurrentSec, Is.EqualTo(0).Within(0.02));
            sample.Stop();
            Assert.That(BassMix.ChannelHasFlag(decode, BassFlags.MixerChanPause), Is.True);
            Assert.That(sample.IsPlaying, Is.False);
        }

        /// <summary>Checks the speed control and disposal of mixer samples.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Mixer_SpeedAndDisposal()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var variable = await BassAudioSample.CreateAsync(WriteWave("mixer-speed.wav", 4410, 0.5f), _mixer, false, true);
                using var fixedSpeed = BassAudioSample.Create(WriteWave("mixer-fixed.wav", 4410, 0.5f), _mixer, false, false);

                variable.Speed = 0.75f;
                fixedSpeed.Speed = 3f;
                Assert.That(variable.Speed, Is.EqualTo(0.75f).Within(1e-3f));
                Assert.That(fixedSpeed.Speed, Is.EqualTo(1f));

                await variable.DisposeAsync();
                variable.Dispose();
                Assert.Throws<ObjectDisposedException>(() => _ = variable.IsPlaying);
                Assert.Throws<ObjectDisposedException>(() => variable.Play());
                Assert.Throws<ObjectDisposedException>(() => _ = variable.Speed);
            });
        }

        /// <summary>Checks that a mixer sample rejects missing streams and mixers.</summary>
        [Test]
        public void Mixer_InvalidHandles_Throw()
        {
            Assert.Throws<ArgumentException>(() => new BassAudioSample(0, _mixer, AudioLevel.Unmeasured));
            Assert.Throws<ArgumentException>(() => new BassAudioSample(1, 0, AudioLevel.Unmeasured));
        }

        /// <summary>Checks the measured level of reference sines decoded by BASS.</summary>
        /// <remarks>Mono plays on both speakers, so it measures the same as two identical channels.</remarks>
        /// <param name="channels">The channel count.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="expectedLoudness">The expected loudness in LUFS.</param>
        [TestCase(2, 44100, -20.0)]
        [TestCase(2, 48000, -20.0)]
        [TestCase(1, 44100, -20.0)]
        public void LevelScanner_MeasuresReferenceSine(int channels, int sampleRate, double expectedLoudness)
        {
            var level = Measure(BassTestSupport.CreateSineWave(channels, 3 * sampleRate, 0.1f, sampleRate));

            Assert.That(level.HasLoudness, Is.True);
            Assert.That(level.Loudness, Is.EqualTo(expectedLoudness).Within(0.2));
            Assert.That(level.Peak, Is.EqualTo(0.1f).Within(1e-3f));
        }

        /// <summary>Checks that silence and undecodable data are measured as levels without a gain.</summary>
        [Test]
        public void LevelScanner_SilentOrInvalidTrack_HasNoGain()
        {
            var silent = Measure(BassTestSupport.CreateSineWave(2, BassTestSupport.SampleRate, 0f));
            var invalid = Measure(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 });

            Assert.That(silent.Gain(true), Is.EqualTo(1f));
            Assert.That(silent.Gain(false), Is.EqualTo(1f));
            Assert.That(invalid.HasLoudness, Is.False);
            Assert.That(invalid.Gain(true), Is.EqualTo(1f));
            Assert.That(invalid.Gain(false), Is.EqualTo(1f));
        }

        /// <summary>Checks that a loud track is turned down to the target, and that the switch applies to a created sample.</summary>
        /// <param name="mixed">Whether to test the mixer sample instead of the simple one.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Normalization_LoudTrack_FollowsTheSwitch(bool mixed)
        {
            var wav = BassTestSupport.CreateSineWave(2, 2 * BassTestSupport.SampleRate, 0.9f);
            using var sample = CreateSample("loud.wav", wav, mixed, normalize: true);
            var level = GetLevel(sample);
            Assert.That(level.Loudness, Is.EqualTo(-0.92).Within(0.3));
            Assert.That(level.Peak, Is.EqualTo(0.9f).Within(1e-3f));
            var balanced = 0.5 * Math.Pow(10, (-10 - level.Loudness) / 20);
            var peakOnly = 0.5 / level.Peak;

            _settings.UserSettings.Volume.LoudnessNormalization = true;
            sample.SetVolume(1f);
            Assert.That(sample.Volume, Is.EqualTo(balanced).Within(1e-3));

            _settings.UserSettings.Volume.LoudnessNormalization = false;
            sample.SetVolume(1f);
            Assert.That(sample.Volume, Is.EqualTo(peakOnly).Within(1e-3));

            _settings.UserSettings.Volume.LoudnessNormalization = true;
            sample.SetVolume(1f);
            Assert.That(sample.Volume, Is.EqualTo(balanced).Within(1e-3));
        }

        /// <summary>Checks that chart offsets scale the mixed signal on a track with a measured loudness.</summary>
        /// <param name="normalize">Whether the backend uses loudness or peak normalization.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void Mixer_ChartVolumeOffsetScalesNormalizedOutput(bool normalize)
        {
            var volume = _settings.UserSettings.Volume;
            volume.LoudnessNormalization = normalize;
            volume.Track = 0.75f;
            var chart = new ChartSetting();
            var wav = BassTestSupport.CreateSineWave(2, 2 * BassTestSupport.SampleRate, 0.9f);
            using var music = CreateSample("volume.wav", wav, mixed: true, normalize: true, speedChange: true);
            var level = GetLevel(music);
            var buffer = new float[16384];
            music.CurrentSec = 0;
            music.Play();

            foreach (var (offset, expectedVolume) in new[] { (0f, 0.75f), (-0.25f, 0.5f), (0.5f, 1.25f), (-1f, 0f) })
            {
                chart.TrackVolumeOffset = offset;
                music.SetVolume(volume.GetChartVolume(chart));
                var bytes = Bass.ChannelGetData(_mixer, buffer, buffer.Length * sizeof(float));
                Assert.That(bytes, Is.EqualTo(buffer.Length * sizeof(float)));

                // Skip the mixer's volume ramp at the start of the block.
                var peak = 0f;
                for (var i = buffer.Length / 2; i < buffer.Length; i++)
                {
                    peak = Math.Max(peak, Math.Abs(buffer[i]));
                }
                var expected = level.Peak * level.Gain(normalize) * volume.Global * expectedVolume;
                Assert.That(peak, Is.EqualTo(expected).Within(0.002f), $"offset {offset}");
            }
        }

        /// <summary>Checks that a quiet track is raised no further than its peak allows.</summary>
        /// <param name="mixed">Whether to test the mixer sample instead of the simple one.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Normalization_QuietTrackWithHighPeak_IsCappedAtThePeakGain(bool mixed)
        {
            const int BurstFrames = 220;
            var samples = BassTestSupport.CreateSineSamples(2, 3 * BassTestSupport.SampleRate, 0.02f);
            var burst = BassTestSupport.CreateSineSamples(2, BurstFrames, 0.95f);
            burst.CopyTo(samples, samples.Length / 2);
            using var sample = CreateSample("quiet.wav", BassTestSupport.CreateWav(2, samples), mixed, normalize: true);
            var level = GetLevel(sample);
            Assert.That(level.Loudness, Is.LessThan(-20), "the target gain alone would clip the burst");
            Assert.That(level.Peak, Is.EqualTo(0.95f).Within(0.01f));

            _settings.UserSettings.Volume.LoudnessNormalization = true;
            sample.SetVolume(1f);

            Assert.That(sample.Volume, Is.EqualTo(0.5 / level.Peak).Within(1e-3));
        }

        /// <summary>Checks that the switch changes neither samples without normalization nor audio too short for a loudness.</summary>
        /// <param name="mixed">Whether to test the mixer sample instead of the simple one.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Normalization_PlainOrShortAudio_IgnoresTheSwitch(bool mixed)
        {
            var loud = BassTestSupport.CreateSineWave(2, BassTestSupport.SampleRate, 0.9f);
            using var plain = CreateSample("plain-loud.wav", loud, mixed, normalize: false);
            using var brief = CreateSample("brief.wav", BassTestSupport.CreateSquareWave(2, 4410, 0.5f), mixed, normalize: true);

            foreach (var enabled in new[] { true, false })
            {
                _settings.UserSettings.Volume.LoudnessNormalization = enabled;
                plain.SetVolume(1f);
                brief.SetVolume(1f);
                Assert.That(plain.Volume, Is.EqualTo(0.5f).Within(1e-4f), $"plain, switch {enabled}");
                Assert.That(brief.Volume, Is.EqualTo(1f).Within(1e-3f), $"brief, switch {enabled}");
            }
        }

        /// <summary>Checks that measuring a track leaves its playback channels at the start.</summary>
        /// <param name="mixed">Whether to test the mixer sample instead of the simple one.</param>
        /// <param name="speedChange">Whether the sample plays through a tempo stream.</param>
        [Test]
        public void Normalization_StartsAtTheBeginning([Values] bool mixed, [Values] bool speedChange)
        {
            var wav = BassTestSupport.CreateSineWave(2, BassTestSupport.SampleRate, 0.5f);
            using var sample = CreateSample("start.wav", wav, mixed, normalize: true, speedChange);

            Assert.That(sample.CurrentSec, Is.Zero);
            Assert.That(sample.Length.TotalSeconds, Is.EqualTo(1).Within(0.01));
            if (!mixed)
            {
                var decode = PrivateMember.GetField<int>(sample, "_decode");
                Assert.That(Bass.ChannelGetPosition(decode, PositionFlags.Decode | PositionFlags.Bytes), Is.Zero);
            }
        }

        /// <summary>Checks that the pre-roll track resolves the same gain as the music sample it wraps.</summary>
        /// <param name="mixed">Whether to test the mixer backend instead of the simple one.</param>
        /// <param name="speedChange">Whether the samples play through a tempo stream.</param>
        [Test]
        public void PreRollMusic_AppliesTheGainOfItsSource([Values] bool mixed, [Values] bool speedChange)
        {
            var savedMixer = PrivateMember.GetStaticField<int>(typeof(AudioManager), "BassGlobalMixer");
            PrivateMember.SetStaticField(typeof(AudioManager), "BassGlobalMixer", _mixer);
            try
            {
                _settings.SystemSettings.Audio.Backend = mixed ? SoundBackendOption.Wasapi : SoundBackendOption.BassSimple;
                var wav = BassTestSupport.CreateSineWave(2, BassTestSupport.SampleRate, 0.9f);
                using var music = CreateSample("music.wav", wav, mixed, normalize: true, speedChange);
                using var wrapped = AudioManager.TryCreatePreRollMusic(music, 0.5);
                Assert.That(wrapped, Is.Not.Null);
                var level = GetLevel(music);
                var volume = _settings.UserSettings.Volume;
                volume.Track = 1f;
                var chart = new ChartSetting { TrackVolumeOffset = -0.2f };

                foreach (var enabled in new[] { true, false })
                {
                    volume.LoudnessNormalization = enabled;
                    var trackVolume = volume.GetChartVolume(chart);
                    music.SetVolume(trackVolume);
                    wrapped!.SetVolume(trackVolume);
                    Assert.That(wrapped.Volume, Is.EqualTo(0.4f * level.Gain(enabled)).Within(1e-4f), $"switch {enabled}");
                    Assert.That(wrapped.Volume, Is.EqualTo(music.Volume).Within(1e-5f), $"switch {enabled}");
                }
                Assert.That(level.Gain(true), Is.LessThan(level.Gain(false)), "the switch must matter for this track");
            }
            finally
            {
                PrivateMember.SetStaticField(typeof(AudioManager), "BassGlobalMixer", savedMixer);
            }
        }

        /// <summary>Checks that the empty sample is inert.</summary>
        [Test]
        public void EmptySample_IsInert()
        {
            var empty = AudioSampleWrap.Empty;

            empty.Play();
            empty.Pause();
            empty.Stop();
            empty.PlayOneShot();
            empty.SetVolume(0.1f);
            empty.Volume = 0.2f;
            empty.Speed = 2f;
            empty.CurrentSec = 3;
            empty.IsLoop = true;
            empty.Dispose();

            Assert.That(empty.IsEmpty, Is.True);
            Assert.That(empty.IsPlaying, Is.True);
            Assert.That(empty.Volume, Is.EqualTo(1f));
            Assert.That(empty.Speed, Is.EqualTo(1f));
            Assert.That(empty.CurrentSec, Is.EqualTo(0));
            Assert.That(empty.IsLoop, Is.False);
            Assert.That(empty.Length, Is.EqualTo(TimeSpan.Zero));
            Assert.That(empty.CanSeek, Is.True);
            Assert.That(empty.DisposeAsync().IsCompletedSuccessfully, Is.True);
        }

        /// <summary>Measures encoded audio held in memory.</summary>
        /// <param name="data">The encoded file bytes.</param>
        /// <returns>The measured level.</returns>
        private static AudioLevel Measure(byte[] data)
        {
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                return BassAudioLevelScanner.Measure(handle.AddrOfPinnedObject(), data.LongLength);
            }
            finally
            {
                handle.Free();
            }
        }

        /// <summary>Gets the level a BASS sample measured when it was created.</summary>
        /// <param name="sample">The simple or mixer sample.</param>
        /// <returns>The level of the sample.</returns>
        private static AudioLevel GetLevel(AudioSampleWrap sample)
        {
            return sample is BassAudioSample mixer ? mixer.Level : ((BassSimpleAudioSample)sample).Level;
        }

        /// <summary>Writes an audio file and loads it as a BASS sample.</summary>
        /// <param name="name">The file name.</param>
        /// <param name="data">The encoded file bytes.</param>
        /// <param name="mixed">Whether to create the mixer sample instead of the simple one.</param>
        /// <param name="normalize">Whether the sample measures its level.</param>
        /// <param name="speedChange">Whether the sample plays through a tempo stream.</param>
        /// <returns>The sample, owned by the caller.</returns>
        private AudioSampleWrap CreateSample(string name, byte[] data, bool mixed, bool normalize, bool speedChange = false)
        {
            var file = _temporary.Directory.CreateFile(name);
            file.WriteAllBytes(data);
            if (mixed)
            {
                return BassAudioSample.Create(file.Location, _mixer, normalize, speedChange);
            }
            return BassSimpleAudioSample.Create(file.Location, normalize, speedChange);
        }

        /// <summary>Writes a square wave WAV file into the temporary directory.</summary>
        /// <param name="name">The file name.</param>
        /// <param name="frames">The number of stereo frames.</param>
        /// <param name="amplitude">The peak amplitude.</param>
        /// <returns>The file location.</returns>
        private string WriteWave(string name, int frames, float amplitude)
        {
            var file = _temporary.Directory.CreateFile(name);
            file.WriteAllBytes(BassTestSupport.CreateSquareWave(2, frames, amplitude));
            return file.Location;
        }
    }
}
