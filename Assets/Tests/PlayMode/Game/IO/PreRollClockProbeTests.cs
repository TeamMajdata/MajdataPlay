using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using MajdataPlay.IO;
using MajdataPlay.IO.Storage;
using MajdataPlay.Settings;
using MajdataPlay.Timer;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.IO.PlayMode
{
    /// <summary>
    /// Plays a real pre-roll track on the BASS backend and probes the audio-locked clock the way the game does, including
    /// the convergence skip, so the settle time, the phase error and the rate can be measured on a real device.
    /// </summary>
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
        [UnityTest]
        [Category("AudioDevice")]
        public IEnumerator PreRollStream_KeepsTheClockWithinThreeMilliseconds()
        {
            var path = Path.Combine(Path.GetTempPath(), "majdataplay-probe-" + Guid.NewGuid().ToString("N") + ".wav");
            WriteToneWav(path, ProbeSeconds, ProbeSampleRate, 2);
            var temporary = new TemporaryDirectory();
            temporary.Directory.CreateDirectory("SFX");
            temporary.Directory.CreateDirectory("Voice");
            var savedAssets = MajEnv.AssetsDirectory;
            var savedSystem = MajEnv.SystemSettings;
            var savedUser = MajEnv.UserSettings;
            var root = new GameObject("AudioManagerProbe");
            AudioSampleWrap? wrapped = null;
            try
            {
                var system = new SystemSetting();
                system.Audio.Backend = SoundBackendOption.Wasapi;
                var user = new UserSetting();
                user.Volume.Global = 0f;
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SystemSettings), system);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.UserSettings), user);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.AssetsDirectory), temporary.Directory);
                PrivateMember.SetStaticField(typeof(AudioManager), "_isInited", false);
                root.SetActive(false);
                var manager = root.AddComponent<AudioManager>();
                root.SetActive(true);
                manager.Init();
                if (!Majdata<AudioManager>.IsSingleton)
                {
                    Assert.Ignore("no audio device: BASS was not initialized");
                }

                var music = manager.LoadMusic(path, normalize: false, speedChange: false);
                Assert.That(music.IsEmpty, Is.False, "the generated track must load");
                TestContext.Out.WriteLine($"sample={music.GetType().Name} backend={MajEnv.SystemSettings.Audio.Backend} canSeek={music.CanSeek}");
                wrapped = AudioManager.TryCreatePreRollMusic(music, PreRollSeconds);
                Assert.That(wrapped, Is.Not.Null,
                    $"a pinned track must be able to become a pre-roll track (sample={music.GetType().Name}, backend={MajEnv.SystemSettings.Audio.Backend})");

                wrapped!.CurrentSec = -PreRollSeconds;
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
                wrapped?.Dispose();
                root.SetActive(false);
                UnityEngine.Object.Destroy(root);
                PrivateMember.SetStaticField(typeof(AudioManager), "_isInited", false);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.AssetsDirectory), savedAssets);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.SystemSettings), savedSystem);
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.UserSettings), savedUser);
                temporary.Dispose();
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        /// <summary>Writes a stereo 16-bit PCM WAV tone.</summary>
        /// <param name="path">The file to write.</param>
        /// <param name="seconds">The length in seconds.</param>
        /// <param name="sampleRate">The sample rate in hertz.</param>
        /// <param name="channels">The channel count.</param>
        private static void WriteToneWav(string path, double seconds, int sampleRate, int channels)
        {
            var frames = (int)(seconds * sampleRate);
            var dataBytes = frames * channels * sizeof(short);
            using var stream = File.Create(path);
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
