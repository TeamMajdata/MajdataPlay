using System;
using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Verifies the measurements held by <see cref="AudioLevel"/> and the gain that follows from them.</summary>
    public class AudioLevelTests
    {
        /// <summary>Checks that the zero-initialized level and the unmeasured level leave the volume alone.</summary>
        /// <param name="normalizeLoudness">Whether loudness normalization is on.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Unmeasured_IsDefaultAndPlaysAtUnityGain(bool normalizeLoudness)
        {
            Assert.That(AudioLevel.Unmeasured, Is.EqualTo(default(AudioLevel)));
            foreach (var level in new[] { default, AudioLevel.Unmeasured })
            {
                Assert.That(level.Peak, Is.EqualTo(0f));
                Assert.That(level.HasLoudness, Is.False);
                Assert.That(level.Loudness, Is.NaN);
                Assert.That(level.Gain(normalizeLoudness), Is.EqualTo(1f));
            }
        }

        /// <summary>Checks that valid measurements are kept, including a loudness of 0 LUFS.</summary>
        /// <param name="loudness">The measured loudness in LUFS.</param>
        [TestCase(-12.25)]
        [TestCase(0.0)]
        public void Constructor_ValidMeasurements_AreKept(double loudness)
        {
            var level = new AudioLevel(0.5f, loudness);

            Assert.That(level.Peak, Is.EqualTo(0.5f));
            Assert.That(level.HasLoudness, Is.True);
            Assert.That(level.Loudness, Is.EqualTo(loudness));
        }

        /// <summary>Checks that an unknown peak becomes 0 and other peaks are clamped to full scale.</summary>
        /// <param name="peak">The peak passed to the constructor.</param>
        /// <param name="expected">The peak the level reports.</param>
        [TestCase(float.NaN, 0f)]
        [TestCase(-0.5f, 0f)]
        [TestCase(1.5f, 1f)]
        [TestCase(float.PositiveInfinity, 1f)]
        public void Constructor_InvalidPeak_IsSanitized(float peak, float expected)
        {
            var level = new AudioLevel(peak, double.NaN);

            Assert.That(level.Peak, Is.EqualTo(expected));
            Assert.That(level.Gain(false), Is.EqualTo(1f));
        }

        /// <summary>Checks that a loudness that is not finite counts as not measured and falls back to the peak.</summary>
        /// <param name="loudness">The loudness passed to the constructor.</param>
        [TestCase(double.NaN)]
        [TestCase(double.NegativeInfinity)]
        [TestCase(double.PositiveInfinity)]
        public void Constructor_NonFiniteLoudness_IsNotMeasured(double loudness)
        {
            var level = new AudioLevel(0.5f, loudness);

            Assert.That(level.HasLoudness, Is.False);
            Assert.That(level.Loudness, Is.NaN);
            Assert.That(level.Gain(true), Is.EqualTo(2f));
        }

        /// <summary>Checks that the loudest sample reaches full scale when normalization is off.</summary>
        [Test]
        public void Gain_WithoutNormalization_BringsPeakToFullScale()
        {
            Assert.That(new AudioLevel(0.5f, -6).Gain(false), Is.EqualTo(2f));
        }

        /// <summary>Checks that a silent track, which has neither a peak nor a loudness, stays as it is.</summary>
        [Test]
        public void Gain_SilentTrack_IsUnity()
        {
            Assert.That(new AudioLevel(0, double.NaN).Gain(true), Is.EqualTo(1f));
        }

        /// <summary>Checks that loud tracks are turned down, and quiet tracks with headroom up, to the target.</summary>
        /// <param name="peak">The sample peak of the track.</param>
        /// <param name="loudness">The integrated loudness of the track in LUFS.</param>
        [TestCase(1f, -4.0)]
        [TestCase(0.25f, -14.0)]
        public void Gain_WithNormalization_ReachesTarget(float peak, double loudness)
        {
            var expected = Math.Pow(10, (AudioLevel.TargetLufs - loudness) / 20);

            Assert.That(new AudioLevel(peak, loudness).Gain(true), Is.EqualTo(expected).Within(1e-6));
        }

        /// <summary>Checks that a quiet track with a high peak stops at full scale, short of the target.</summary>
        [Test]
        public void Gain_WithNormalization_NeverLiftsPeakPastFullScale()
        {
            Assert.That(new AudioLevel(0.8f, -16).Gain(true), Is.EqualTo(1.25f).Within(1e-6));
        }
    }
}
