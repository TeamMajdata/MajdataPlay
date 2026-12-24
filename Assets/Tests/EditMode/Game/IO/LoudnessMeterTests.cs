using System;
using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Verifies the BS.1770 loudness and sample peak measured by <see cref="LoudnessMeter"/>.</summary>
    public class LoudnessMeterTests
    {
        /// <summary>Checks that a sample rate or channel count that is not positive is rejected.</summary>
        /// <param name="sampleRate">The sample rate passed to the constructor.</param>
        /// <param name="channels">The channel count passed to the constructor.</param>
        /// <param name="parameterName">The parameter the exception must name.</param>
        [TestCase(0, 2, "sampleRate")]
        [TestCase(-1, 2, "sampleRate")]
        [TestCase(48000, 0, "channels")]
        [TestCase(48000, -1, "channels")]
        public void Constructor_InvalidArguments_Throw(int sampleRate, int channels, string parameterName)
        {
            var exception = Assert.Throws<ArgumentOutOfRangeException>(() => new LoudnessMeter(sampleRate, channels));

            Assert.That(exception!.ParamName, Is.EqualTo(parameterName));
        }

        /// <summary>
        /// Checks the reference of BS.1770 at several rates: a 0 dBFS sine near 1 kHz on one channel reads -3.01 LUFS, so a
        /// -20 dBFS sine on both channels reads -20 LUFS.
        /// </summary>
        /// <param name="sampleRate">The sample rate of the sine in Hz.</param>
        [TestCase(48000)]
        [TestCase(44100)]
        [TestCase(32000)]
        public void GetIntegratedLoudness_StereoSine_ReadsReferenceAtAnyRate(int sampleRate)
        {
            var samples = CreateSine(sampleRate, 2, 5, 0.1f);

            Assert.That(Measure(samples, sampleRate, 2), Is.EqualTo(-20.0).Within(0.1));
        }

        /// <summary>Checks that mono is measured as both speakers playing it.</summary>
        [Test]
        public void GetIntegratedLoudness_Mono_CountsAsBothSpeakers()
        {
            var samples = CreateSine(48000, 1, 5, 0.1f);

            Assert.That(Measure(samples, 48000, 1), Is.EqualTo(-20.0).Within(0.1));
        }

        /// <summary>Checks that the size of the added chunks does not change the result.</summary>
        [Test]
        public void GetIntegratedLoudness_ChunkSize_DoesNotMatter()
        {
            var samples = CreateSine(44100, 2, 3, 0.3f);
            var small = Measure(samples, 44100, 2, 2);
            var large = Measure(samples, 44100, 2, 16384);

            Assert.That(small, Is.EqualTo(large).Within(1e-9));
        }

        /// <summary>
        /// Checks that silence before the music is gated out. Without the gates, 20 s of silence before 4 s of music would
        /// read about 8 LU lower; only the blocks that straddle the start may still shift the result.
        /// </summary>
        [Test]
        public void GetIntegratedLoudness_LeadingSilence_IsGatedOut()
        {
            var music = Measure(CreateSine(48000, 2, 4, 0.1f), 48000, 2);
            var withSilence = Measure(CreateSine(48000, 2, 4, 0.1f, 20), 48000, 2);

            Assert.That(withSilence, Is.EqualTo(music).Within(0.3));
        }

        /// <summary>Checks that silent audio has no loudness and no peak.</summary>
        [Test]
        public void GetIntegratedLoudness_Silence_IsNaN()
        {
            var meter = new LoudnessMeter(48000, 2);

            meter.Add(new float[48000 * 2 * 3]);

            Assert.That(meter.GetIntegratedLoudness(), Is.NaN);
            Assert.That(meter.Peak, Is.EqualTo(0f));
        }

        /// <summary>Checks that audio shorter than one 400 ms block, including none at all, has no loudness.</summary>
        /// <param name="seconds">The length of the audio in seconds.</param>
        [TestCase(0.0)]
        [TestCase(0.3)]
        public void GetIntegratedLoudness_ShorterThanOneBlock_IsNaN(double seconds)
        {
            var samples = CreateSine(48000, 2, seconds, 0.5f);

            Assert.That(Measure(samples, 48000, 2), Is.NaN);
        }

        /// <summary>Checks that the peak is the largest sample magnitude, whatever its sign.</summary>
        [Test]
        public void Peak_IsLargestSampleMagnitude()
        {
            var meter = new LoudnessMeter(44100, 2);
            var samples = CreateSine(44100, 2, 1, 0.25f);
            samples[100] = -0.75f;

            meter.Add(samples);

            Assert.That(meter.Peak, Is.EqualTo(0.75f));
        }

        /// <summary>Checks that a trailing partial frame changes neither the peak nor the loudness.</summary>
        [Test]
        public void Add_TrailingPartialFrame_IsIgnored()
        {
            var samples = CreateSine(48000, 2, 1, 0.25f);
            var withPartialFrame = new float[samples.Length + 1];
            samples.CopyTo(withPartialFrame, 0);
            withPartialFrame[^1] = 1f;
            var expected = new LoudnessMeter(48000, 2);
            var actual = new LoudnessMeter(48000, 2);

            // A second round shows that the dropped sample does not shift the channels of later samples.
            for (var i = 0; i < 2; i++)
            {
                expected.Add(samples);
                actual.Add(withPartialFrame);
            }

            Assert.That(actual.Peak, Is.EqualTo(expected.Peak));
            Assert.That(actual.GetIntegratedLoudness(), Is.EqualTo(expected.GetIntegratedLoudness()));
        }

        /// <summary>Creates a 997 Hz sine that is the same on every channel.</summary>
        /// <param name="sampleRate">The sample rate in Hz.</param>
        /// <param name="channels">The number of interleaved channels.</param>
        /// <param name="seconds">The length of the sine in seconds.</param>
        /// <param name="amplitude">The amplitude, where 1 is full scale.</param>
        /// <param name="silenceSeconds">The length of the silence before the sine in seconds.</param>
        /// <returns>The interleaved samples.</returns>
        private static float[] CreateSine(int sampleRate, int channels, double seconds, float amplitude,
            double silenceSeconds = 0)
        {
            var frames = (int)(sampleRate * seconds);
            var silentFrames = (int)(sampleRate * silenceSeconds);
            var samples = new float[(silentFrames + frames) * channels];
            for (var i = 0; i < frames; i++)
            {
                var sample = amplitude * (float)Math.Sin(2 * Math.PI * 997 * i / sampleRate);
                for (var channel = 0; channel < channels; channel++)
                {
                    samples[((silentFrames + i) * channels) + channel] = sample;
                }
            }

            return samples;
        }

        /// <summary>Measures the integrated loudness of samples that are added in chunks.</summary>
        /// <param name="samples">The interleaved samples.</param>
        /// <param name="sampleRate">The sample rate in Hz.</param>
        /// <param name="channels">The number of interleaved channels.</param>
        /// <param name="chunkSize">The number of samples in each chunk; a multiple of <paramref name="channels"/>.</param>
        /// <returns>The integrated loudness in LUFS.</returns>
        private static double Measure(float[] samples, int sampleRate, int channels, int chunkSize = 4096)
        {
            var meter = new LoudnessMeter(sampleRate, channels);
            for (var start = 0; start < samples.Length; start += chunkSize)
            {
                var count = Math.Min(chunkSize, samples.Length - start);
                meter.Add(samples.AsSpan(start, count));
            }

            return meter.GetIntegratedLoudness();
        }
    }
}
