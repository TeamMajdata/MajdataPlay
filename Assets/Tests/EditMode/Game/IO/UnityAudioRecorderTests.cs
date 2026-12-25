using System;
using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies the timeline, gain and lifecycle of <see cref="UnityAudioRecorder"/> with blocks appended by the test, so neither
    /// an audio device nor a listener is needed.
    /// </summary>
    public class UnityAudioRecorderTests
    {
        /// <summary>The sample rate of the simulated mix.</summary>
        private const int SampleRate = 1000;

        /// <summary>The frames of one simulated block, ten milliseconds.</summary>
        private const int BlockFrames = 10;

        /// <summary>The settings replaced for the test.</summary>
        private SettingsScope _settings = null!;

        /// <summary>Installs settings with full playback volume.</summary>
        [SetUp]
        public void SetUp()
        {
            _settings = new SettingsScope();
            _settings.UserSettings.Volume.Global = 1f;
        }

        /// <summary>Restores the settings.</summary>
        [TearDown]
        public void TearDown()
        {
            _settings.Dispose();
        }

        /// <summary>Checks that invalid layouts and a missing listener are rejected.</summary>
        [Test]
        public void Creation_ValidatesArguments()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnityAudioRecorder(0, 2, 1, 0, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnityAudioRecorder(SampleRate, 0, 1, 0, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnityAudioRecorder(SampleRate, 2, 0, 0, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnityAudioRecorder(SampleRate, 2, 1, -1, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnityAudioRecorder(SampleRate, 2, 1, double.NaN, null));
            Assert.Throws<ArgumentNullException>(() => UnityAudioRecorder.Create(null, 1));
        }

        /// <summary>Checks that only blocks between start and stop are kept and stay readable afterwards.</summary>
        [Test]
        public void Capture_KeepsBlocksOnlyWhileRecording()
        {
            using var recorder = new UnityAudioRecorder(SampleRate, 6, 1, 0, null);
            var block = CreateBlock(6, 0.5f);

            recorder.Append(block, 6, 0);
            Assert.That(recorder.Channels, Is.EqualTo(2), "the front pair");
            Assert.That(recorder.Read(new float[64]), Is.EqualTo(0));

            recorder.Start();
            recorder.Start();
            Assert.That(recorder.IsRecording, Is.True);
            recorder.Append(block, 6, 0);
            recorder.Stop();
            recorder.Stop();
            recorder.Append(block, 6, 0.01);

            Assert.That(recorder.IsRecording, Is.False);
            var samples = new float[64];
            Assert.That(recorder.Read(samples), Is.EqualTo(BlockFrames * 2));
            Assert.That(samples.AsSpan(0, BlockFrames * 2).ToArray(), Is.All.EqualTo(0.5f));

            recorder.Start();
            Assert.That(recorder.Read(samples), Is.EqualTo(0));
            Assert.That(recorder.PlaybackDelay, Is.EqualTo(TimeSpan.Zero), "a new recording has a new origin");
        }

        /// <summary>Checks that the delay adds the output queue to the wait for the first block.</summary>
        [Test]
        public void PlaybackDelay_IncludesTheOutputQueue()
        {
            using var recorder = new UnityAudioRecorder(SampleRate, 2, 1, 0.03, null);

            recorder.Start();
            recorder.Append(CreateBlock(2, 0f), 2, 0.02);
            recorder.Append(CreateBlock(2, 0f), 2, 0.05);

            Assert.That(recorder.PlaybackDelay.TotalSeconds, Is.EqualTo(0.05).Within(1e-6));
        }

        /// <summary>Checks that late blocks inside the jitter limit are joined, and that a longer stall becomes silence.</summary>
        [Test]
        public void Append_FillsOnlyRealGapsWithSilence()
        {
            using var recorder = new UnityAudioRecorder(SampleRate, 1, 1, 0.01, null);
            var block = CreateBlock(1, 1f);

            recorder.Start();
            recorder.Append(block, 1, 0);
            recorder.Append(block, 1, 0.04);
            recorder.Append(block, 1, 0.12);
            recorder.Append(block, 1, 0.13);

            var samples = new float[256];
            Assert.That(recorder.Read(samples), Is.EqualTo(140), "20 frames, 100 silent frames and 20 frames");
            Assert.That(samples.AsSpan(0, 20).ToArray(), Is.All.EqualTo(1f));
            Assert.That(samples.AsSpan(20, 100).ToArray(), Is.All.EqualTo(0f));
            Assert.That(samples.AsSpan(120, 20).ToArray(), Is.All.EqualTo(1f));
        }

        /// <summary>Checks that recordings do not depend on the playback volume and that a muted mix stays silent.</summary>
        /// <param name="volume">The global playback volume, already applied to the mix.</param>
        /// <param name="mix">The mixed sample.</param>
        /// <param name="expected">The recorded sample.</param>
        [TestCase(1f, 0.5f, 0.5f)]
        [TestCase(0.25f, 0.125f, 0.5f)]
        [TestCase(0f, 0f, 0f)]
        public void Read_UndoesTheGlobalVolume(float volume, float mix, float expected)
        {
            _settings.UserSettings.Volume.Global = volume;
            using var recorder = new UnityAudioRecorder(SampleRate, 1, 1, 0, null);

            recorder.Start();
            recorder.Append(CreateBlock(1, mix), 1, 0);

            var samples = new float[BlockFrames];
            Assert.That(recorder.Read(samples), Is.EqualTo(BlockFrames));
            Assert.That(samples, Is.All.EqualTo(expected).Within(1e-6f));
        }

        /// <summary>Checks that blocks with too few channels are skipped and that a full buffer counts lost frames.</summary>
        [Test]
        public void Append_SkipsNarrowBlocksAndCountsDroppedFrames()
        {
            using var recorder = new UnityAudioRecorder(SampleRate, 2, 1, 0, null);

            recorder.Start();
            recorder.Append(CreateBlock(1, 1f), 1, 0);
            Assert.That(recorder.Read(new float[64]), Is.EqualTo(0));

            recorder.Append(new float[(SampleRate + 5) * 2], 2, 0);
            Assert.That(recorder.DroppedFrames, Is.EqualTo(5));
        }

        /// <summary>Checks that a disposed recorder ignores blocks and rejects further use.</summary>
        [Test]
        public void Dispose_RejectsFurtherUse()
        {
            var recorder = new UnityAudioRecorder(SampleRate, 2, 1, 0, null);
            recorder.Start();

            recorder.Dispose();
            recorder.Dispose();

            Assert.That(recorder.IsRecording, Is.False);
            Assert.DoesNotThrow(() => recorder.Append(CreateBlock(2, 1f), 2, 0));
            Assert.Throws<ObjectDisposedException>(() => recorder.Start());
            Assert.Throws<ObjectDisposedException>(() => recorder.Stop());
            Assert.Throws<ObjectDisposedException>(() => recorder.Read(new float[2]));
        }

        /// <summary>Creates one block of a constant signal.</summary>
        /// <param name="channels">The interleaved channel count.</param>
        /// <param name="value">The value of every sample.</param>
        /// <returns>The interleaved samples.</returns>
        private static float[] CreateBlock(int channels, float value)
        {
            var samples = new float[BlockFrames * channels];
            Array.Fill(samples, value);
            return samples;
        }
    }
}
