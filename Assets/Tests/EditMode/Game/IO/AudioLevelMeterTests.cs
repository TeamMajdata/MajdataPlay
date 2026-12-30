using System;
using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Verifies the level measurement that the decoding backends share.</summary>
    public class AudioLevelMeterTests
    {
        /// <summary>The sample rate of the generated tracks.</summary>
        private const int SampleRate = 48000;

        /// <summary>Checks that a block never splits a frame.</summary>
        /// <param name="channels">The channel count.</param>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(6)]
        [TestCase(7)]
        public void ChunkLength_IsWholeFrames(int channels)
        {
            var meter = new AudioLevelMeter(new AudioTrackFormat(SampleRate, channels));

            Assert.That(meter.ChunkLength, Is.InRange(1, 16384));
            Assert.That(meter.ChunkLength % channels, Is.Zero);
        }

        /// <summary>Checks that the level equals that of a loudness meter fed with the same samples at once.</summary>
        [Test]
        public void GetLevel_MatchesLoudnessMeter()
        {
            var samples = CreateSine(0.5f);
            var expected = new LoudnessMeter(SampleRate, 2);
            expected.Add(samples);

            var level = Measure(samples);

            Assert.That(level.Loudness, Is.EqualTo(expected.GetIntegratedLoudness()).Within(1e-6));
            Assert.That(level.Peak, Is.EqualTo(expected.Peak));
        }

        /// <summary>Checks that samples beyond full scale count as full scale, like in a 16-bit playback stream.</summary>
        [Test]
        public void Add_ClampsToFullScale()
        {
            Assert.That(Measure(CreateSine(4f)).Peak, Is.EqualTo(1f));
        }

        /// <summary>Measures stereo samples block by block.</summary>
        /// <param name="samples">The interleaved samples.</param>
        /// <returns>The level.</returns>
        private static AudioLevel Measure(float[] samples)
        {
            var meter = new AudioLevelMeter(new AudioTrackFormat(SampleRate, 2));
            var remaining = samples.AsSpan();
            while (remaining.Length > 0)
            {
                var count = Math.Min(meter.ChunkLength, remaining.Length);
                meter.Add(remaining.Slice(0, count));
                remaining = remaining.Slice(count);
            }
            return meter.GetLevel();
        }

        /// <summary>Creates two seconds of a stereo sine.</summary>
        /// <param name="amplitude">The peak of the sine.</param>
        /// <returns>The interleaved samples.</returns>
        private static float[] CreateSine(float amplitude)
        {
            var samples = new float[SampleRate * 2 * 2];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = amplitude * MathF.Sin(2 * MathF.PI * 997 * (i / 2) / SampleRate);
            }
            return samples;
        }
    }
}
