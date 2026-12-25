using System;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Timer
{
    /// <summary>Checks chart clock mapping against both current and late-delivered input.</summary>
    public class MusicTimeMapTests
    {
        /// <summary>Checks that an input timestamp needs two continuous chart clock samples.</summary>
        [Test]
        public void TryMap_BeforeAContinuousInterval_ReturnsFalse()
        {
            var map = new MusicTimeMap();
            Assert.That(map.TryMap(Ticks(1), 1, out _), Is.False);

            map.Update(Ticks(1), 5f, 1, Ticks(1.005));
            Assert.That(map.TryMap(Ticks(1.003), 1, out var seconds), Is.False);
            Assert.That(seconds, Is.EqualTo(5f));
        }

        /// <summary>Checks that input processing time does not shift the chart clock anchor.</summary>
        [Test]
        public void TryMap_UsesPairedSamples_WhenInputProcessingFinishesLater()
        {
            var map = new MusicTimeMap();
            map.Update(Ticks(10), 100f, 10, Ticks(10.005));
            map.Update(Ticks(10.016), 100.016f, 11, Ticks(10.021));

            Assert.That(map.TryMap(Ticks(10.012), 11, out var beforeAnchor), Is.True);
            Assert.That(beforeAnchor, Is.EqualTo(100.012f).Within(1e-4f));
            Assert.That(map.TryMap(Ticks(10.019), 11, out var beforeInputCutoff), Is.True);
            Assert.That(beforeInputCutoff, Is.EqualTo(100.019f).Within(1e-4f));
            Assert.That(map.TryMap(Ticks(10.022), 11, out _), Is.False);
        }

        /// <summary>Checks that delayed input uses the interval and rate in which the press occurred.</summary>
        [Test]
        public void TryMap_DelayedPressesRemainDistinct_AndUseTheirOwnInterval()
        {
            var map = new MusicTimeMap();
            map.Update(Ticks(10), 100f, 10, Ticks(10.004));
            map.Update(Ticks(10.020), 100.020f, 11, Ticks(10.024));
            map.Update(Ticks(10.040), 100.060f, 12, Ticks(10.044));

            Assert.That(map.TryMap(Ticks(10.017), 12, out var first), Is.True);
            Assert.That(map.TryMap(Ticks(10.018), 12, out var second), Is.True);
            Assert.That(first, Is.EqualTo(100.017f).Within(1e-4f));
            Assert.That(second, Is.EqualTo(100.018f).Within(1e-4f));
            Assert.That(map.TryMap(Ticks(10.030), 12, out var current), Is.True);
            Assert.That(current, Is.EqualTo(100.040f).Within(1e-4f));
            Assert.That(map.TryMap(Ticks(9.999), 12, out _), Is.False);
            Assert.That(map.TryMap(Ticks(10.030), 11, out _), Is.False);
            Assert.That(map.TryMap(0, 12, out _), Is.False);
        }

        /// <summary>Checks that charts which stop or jump start a fresh clock mapping chain.</summary>
        /// <param name="musicSeconds">The chart time reported at the third sample.</param>
        [TestCase(100.020f)]
        [TestCase(101f)]
        [TestCase(50f)]
        [TestCase(100.120f)]
        public void Update_DiscontinuityDropsHistory(float musicSeconds)
        {
            var map = new MusicTimeMap();
            map.Update(Ticks(10), 100f, 10, Ticks(10.005));
            map.Update(Ticks(10.020), 100.020f, 11, Ticks(10.025));
            map.Update(Ticks(10.040), musicSeconds, 12, Ticks(10.045));

            Assert.That(map.TryMap(Ticks(10.038), 12, out var seconds), Is.False);
            Assert.That(seconds, Is.EqualTo(musicSeconds));
        }

        /// <summary>Checks that a gap or an unpaired clock sample cannot bridge the old and new frame.</summary>
        /// <param name="skipFrame">Whether to simulate a frame ID gap or an unavailable sample.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void Update_MissingSampleDropsHistory(bool skipFrame)
        {
            var map = new MusicTimeMap();
            map.Update(Ticks(10), 100f, 10, Ticks(10.005));
            map.Update(Ticks(10.020), 100.020f, 11, Ticks(10.025));
            var nextFrame = skipFrame ? 13UL : 12UL;
            map.Update(skipFrame ? Ticks(10.040) : 0, 100.040f, nextFrame, Ticks(10.045));

            Assert.That(map.TryMap(Ticks(10.038), nextFrame, out _), Is.False);
        }

        /// <summary>Checks that reset prevents mapping across the old anchors and permits a fresh chain.</summary>
        [Test]
        public void Clear_ThenUpdateStartsASeparateChain()
        {
            var map = new MusicTimeMap();
            map.Update(Ticks(10), 100f, 10, Ticks(10.005));
            map.Update(Ticks(10.020), 100.020f, 11, Ticks(10.025));
            map.Clear();

            Assert.That(map.TryMap(Ticks(10.012), 11, out _), Is.False);
            map.Update(Ticks(10.040), 5f, 12, Ticks(10.045));
            map.Update(Ticks(10.060), 5.020f, 13, Ticks(10.065));
            Assert.That(map.TryMap(Ticks(10.050), 13, out var seconds), Is.True);
            Assert.That(seconds, Is.EqualTo(5.010f).Within(1e-5f));
            Assert.That(map.TryMap(Ticks(10.019), 13, out _), Is.False);
        }

        /// <summary>Converts synthetic seconds into the input clock's timestamp units.</summary>
        /// <param name="seconds">The time to convert.</param>
        /// <returns>The corresponding input-clock ticks.</returns>
        private static long Ticks(double seconds)
        {
            return (long)Math.Round(seconds * InputClock.Frequency);
        }
    }
}
