using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.IO.Storage;
using MajdataPlay.Settings;
using MajdataPlay.Tests.Game.Notes.PlayMode.Support;
using MajdataPlay.Timer;
using NUnit.Framework;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.IO.PlayMode
{
    /// <summary>Measures the audio-locked clock against a real BASS pre-roll stream.</summary>
    public class PreRollClockProbeTests
    {
        /// <summary>The sample rate of the generated track.</summary>
        private const int ProbeSampleRate = 44100;

        /// <summary>The length of the generated track in seconds.</summary>
        private const double ProbeSeconds = 12;

        /// <summary>The pre-roll length in seconds.</summary>
        private const double PreRollSeconds = 2;

        /// <summary>Plays a pre-roll track and checks the clock stays under three milliseconds.</summary>
        /// <returns>The test coroutine.</returns>
        /// <exception cref="IOException">The temporary WAV fixture could not be created.</exception>
        [UnityTest]
        [Category("AudioDevice")]
        public IEnumerator PreRollStream_KeepsTheClockWithinThreeMilliseconds()
        {
            var managerType = typeof(AudioManager);
            var savedIsInited = PrivateMember.GetStaticField<bool>(managerType, "_isInited");
            if (Majdata<AudioManager>.Instance != null || savedIsInited)
            {
                Assert.Ignore("An AudioManager already owns the process audio state.");
            }

            using var temporary = new TemporaryDirectory();
            temporary.Directory.CreateDirectory("SFX");
            temporary.Directory.CreateDirectory("Voice");
            var tone = temporary.Directory.CreateFile("probe.wav");
            WriteToneWav(tone, ProbeSeconds, ProbeSampleRate, 2);

            var savedAssets = MajEnv.AssetsDirectory;
            var savedSystem = MajEnv.SystemSettings;
            var savedUser = MajEnv.UserSettings;
            var savedMixer = PrivateMember.GetStaticField<int>(managerType, "BassGlobalMixer");
            var savedOutputMixer = PrivateMember.GetStaticField<int>(managerType, "s_bassOutputMixer");
            var savedOutputStream = PrivateMember.GetStaticField<int>(managerType, "s_bassDeviceOutputStream");
            var savedMixingMatrix = AudioManager.MixingMatrix;
            var singleton = SingletonSlot.Capture<AudioManager>();
            try
            {
                var system = new SystemSetting();
#if UNITY_STANDALONE_WIN
                system.Audio.Backend = SoundBackendOption.Wasapi;
#else
                system.Audio.Backend = SoundBackendOption.BassSimple;
#endif
                var user = new UserSetting();
                user.Volume.Global = 1f;
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SystemSettings), system);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.UserSettings), user);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.AssetsDirectory), temporary.Directory);
                PrivateMember.SetStaticField(managerType, "BassGlobalMixer", 0);
                PrivateMember.SetStaticField(managerType, "s_bassOutputMixer", 0);
                PrivateMember.SetStaticField(managerType, "s_bassDeviceOutputStream", 0);

                // TestObjects destroys the manager synchronously while the test backend is still selected.
                using var objects = new TestObjects();
                var root = objects.Create("AudioManagerProbe");
                root.SetActive(false);
                var manager = root.AddComponent<AudioManager>();
                root.SetActive(true);
                if (!TryStartOutput(manager))
                {
                    Assert.Ignore($"No usable BASS output for {system.Audio.Backend}.");
                }

                using var music = manager.LoadMusic(tone.Location, normalize: true, speedChange: false);
                Assert.That(music.IsEmpty, Is.False, "the generated track must load");
                TestContext.Out.WriteLine($"sample={music.GetType().Name} backend={system.Audio.Backend} canSeek={music.CanSeek}");
                using var wrapped = AudioManager.TryCreatePreRollMusic(music, PreRollSeconds);
                Assert.That(wrapped, Is.Not.Null,
                    $"a pinned track must be able to become a pre-roll track (sample={music.GetType().Name}, backend={system.Audio.Backend})");

                music.SetVolume(0.1f);
                wrapped!.SetVolume(0.1f);
                Assert.That(music.Volume, Is.GreaterThan(0.1f), "the low-level tone gets normalized");
                Assert.That(wrapped.Volume, Is.EqualTo(music.Volume).Within(1e-5f));
                wrapped.SetVolume(0f);
                wrapped.CurrentSec = -PreRollSeconds;
                wrapped.Play();

                var clock = new AudioLockedGameClock();
                clock.Clear();
                var watch = Stopwatch.StartNew();
                var samples = new List<double>();
                var convergedAt = -1.0;
                // Wait on real time: Play Mode test frames can run much faster than the audio device advances.
                for (var frame = 0; watch.Elapsed.TotalSeconds < 3.0; frame++)
                {
                    yield return null;
                    var elapsed = watch.Elapsed.TotalSeconds;
                    if (!wrapped.TryGetHeardPosition(out var heard))
                    {
                        continue;
                    }
                    if (!clock.IsInitialized)
                    {
                        // Wait until the reported position is sane: the first reports can still be at zero while the
                        // device buffer is filling, and locking to those would leave a huge phase error.
                        if (Math.Abs(heard - wrapped.CurrentSec) > 0.5)
                        {
                            continue;
                        }
                        clock.Reset(elapsed, heard, heard, 0);
                    }
                    clock.SetPreRollAcquisition(heard < 0);
                    clock.Tick(elapsed, heard, true);
                    if (convergedAt < 0 && clock.IsConverged)
                    {
                        convergedAt = elapsed;
                    }
                    if (elapsed > 1.5)
                    {
                        samples.Add((heard - clock.GameTime) * 1000);
                    }
                }

                var worst = 0.0;
                var sum = 0.0;
                foreach (var sample in samples)
                {
                    worst = Math.Max(worst, Math.Abs(sample));
                    sum += Math.Abs(sample);
                }
                var mean = samples.Count > 0 ? sum / samples.Count : double.NaN;
                var ppm = (clock.Rate - 1) * 1_000_000;
                TestContext.Out.WriteLine($"convergedAt={convergedAt:F3}s samples={samples.Count}");
                TestContext.Out.WriteLine($"phaseMs mean={mean:F3} worst={worst:F3} ratePpm={ppm:F0} converged={clock.IsConverged}");

                Assert.That(convergedAt, Is.GreaterThanOrEqualTo(0.0), "the clock must lock during the pre-roll");
                Assert.That(samples.Count, Is.GreaterThan(30), "the probe must observe the clock for a while");
                Assert.That(worst, Is.LessThan(3.0), $"the phase must stay under 3 ms, worst {worst:F3} ms");
                Assert.That(Math.Abs(ppm), Is.LessThan(1000), $"the rate must stay under 1000 ppm, was {ppm:F0}");
            }
            finally
            {
                singleton.Restore();
                PrivateMember.SetStaticField(managerType, "_isInited", savedIsInited);
                PrivateMember.SetStaticField(managerType, "BassGlobalMixer", savedMixer);
                PrivateMember.SetStaticField(managerType, "s_bassOutputMixer", savedOutputMixer);
                PrivateMember.SetStaticField(managerType, "s_bassDeviceOutputStream", savedOutputStream);
                PrivateMember.SetStaticProperty(managerType, nameof(AudioManager.MixingMatrix), savedMixingMatrix);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.AssetsDirectory), savedAssets);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SystemSettings), savedSystem);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.UserSettings), savedUser);
            }
        }

        /// <summary>Initializes the probe's audio manager and checks whether it opened a usable BASS output.</summary>
        /// <param name="manager">The audio manager owned by this probe.</param>
        /// <returns>Whether the selected BASS backend has an output ready for playback.</returns>
        private static bool TryStartOutput(AudioManager manager)
        {
            // Initialization logs an error for unavailable devices. Drain those logs before restoring the test log policy.
            MajDebug.FlushLog();
            var savedIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                manager.Init();
                return AudioManager.IsBassOutputReady();
            }
            finally
            {
                try
                {
                    MajDebug.FlushLog();
                }
                finally
                {
                    LogAssert.ignoreFailingMessages = savedIgnore;
                }
            }
        }

        /// <summary>Writes a 16-bit PCM WAV tone.</summary>
        /// <param name="file">The existing, empty fixture file.</param>
        /// <param name="seconds">The length in seconds.</param>
        /// <param name="sampleRate">The sample rate in hertz.</param>
        /// <param name="channels">The channel count.</param>
        /// <exception cref="IOException">The WAV fixture could not be written.</exception>
        private static void WriteToneWav(StorageFile file, double seconds, int sampleRate, int channels)
        {
            var frames = (int)(seconds * sampleRate);
            var dataBytes = frames * channels * sizeof(short);
            using var stream = file.OpenWrite();
            using var writer = new BinaryWriter(stream);
            writer.Write(new[] { 'R', 'I', 'F', 'F' });
            writer.Write(36 + dataBytes);
            writer.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * channels * sizeof(short));
            writer.Write((short)(channels * sizeof(short)));
            writer.Write((short)16);
            writer.Write(new[] { 'd', 'a', 't', 'a' });
            writer.Write(dataBytes);
            for (var frame = 0; frame < frames; frame++)
            {
                var value = (short)(Math.Sin(2 * Math.PI * 440 * frame / sampleRate) * 8000);
                for (var channel = 0; channel < channels; channel++)
                {
                    writer.Write(value);
                }
            }
        }
    }
}
