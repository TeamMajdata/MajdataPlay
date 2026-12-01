using System;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Timer
{
    /// <summary>
    /// Covers the frame anchoring, the measured rate and the clamping of <see cref="MusicTimeMap"/>.
    /// </summary>
    public class MusicTimeMapTests
    {
        /// <summary>Converts seconds into <see cref="InputClock"/> timestamps.</summary>
        /// <param name="seconds">The time to convert.</param>
        /// <returns>The timestamp.</returns>
        private static long Ticks(double seconds)
        {
            return (long)Math.Round(seconds * InputClock.Frequency);
        }

        /// <summary>Checks that a press cannot be mapped before any frame anchor exists.</summary>
        [Test]
        public void TryMap_BeforeAnyAnchor_ReturnsFalse()
        {
            var map = new MusicTimeMap();

            Assert.That(map.TryMap(Ticks(1), 1, out var seconds), Is.False);
            Assert.That(seconds, Is.Zero);
        }

        /// <summary>Checks that a press of the current frame is placed backwards at the measured rate.</summary>
        [Test]
        public void TryMap_MapsBackwardsAtTheMeasuredRate()
        {
            var map = new MusicTimeMap();
            var first = Ticks(10);
            var second = Ticks(10.0166666);
            map.Update(first, 100f, 10);
            map.Update(second, 100.0166666f, 11);

            Assert.That(map.TryMap(second - Ticks(0.010), 11, out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(100.0066666f).Within(1e-4f));
        }

        /// <summary>Checks that the measured rate follows a chart played at a higher speed.</summary>
        [Test]
        public void TryMap_UsesTheMeasuredRateForSpeedChanges()
        {
            var map = new MusicTimeMap();
            var first = Ticks(10);
            var second = Ticks(10.0166666);
            map.Update(first, 100f, 10);
            map.Update(second, 100.0333333f, 11);

            Assert.That(map.TryMap(second - Ticks(0.010), 11, out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(100.0133333f).Within(1e-4f));
        }

        /// <summary>Checks that a press older than the previous frame is clamped to that frame.</summary>
        [Test]
        public void TryMap_PressBeforeThePreviousFrame_IsClamped()
        {
            var map = new MusicTimeMap();
            var first = Ticks(10);
            var second = Ticks(10.0166666);
            map.Update(first, 100f, 10);
            map.Update(second, 100.0166666f, 11);

            Assert.That(map.TryMap(first - Ticks(0.050), 11, out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(100f).Within(1e-4f));
        }

        /// <summary>Checks that a press recorded after the frame anchor is rejected.</summary>
        [Test]
        public void TryMap_PressAfterTheAnchor_ReturnsFalse()
        {
            var map = new MusicTimeMap();
            var anchor = Ticks(10);
            map.Update(anchor, 100f, 10);

            Assert.That(map.TryMap(anchor + 1, 10, out var mapped), Is.False);
            Assert.That(mapped, Is.EqualTo(100f));
        }

        /// <summary>Checks that a press from an older frame is rejected so it falls back to the frame time.</summary>
        [Test]
        public void TryMap_FrameIdMismatch_ReturnsFalse()
        {
            var map = new MusicTimeMap();
            var anchor = Ticks(10);
            map.Update(anchor, 100f, 10);

            Assert.That(map.TryMap(anchor - Ticks(0.005), 9, out var mapped), Is.False);
            Assert.That(mapped, Is.EqualTo(100f));
        }

        /// <summary>Checks that a seek starts a new chain instead of mapping the old press onto the new position.</summary>
        [Test]
        public void Update_Seek_StartsANewChain()
        {
            var map = new MusicTimeMap();
            map.Update(Ticks(10), 100f, 10);
            map.Update(Ticks(10.0166666), 100.0166666f, 11);

            var seekAnchor = Ticks(10.0333333);
            map.Update(seekAnchor, 50f, 12);

            Assert.That(map.TryMap(seekAnchor - Ticks(0.010), 12, out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(50f).Within(1e-4f), "a seek leaves no interval to map into");
        }

        /// <summary>Checks that a missing frame between two anchors starts a new chain.</summary>
        [Test]
        public void Update_FrameGap_StartsANewChain()
        {
            var map = new MusicTimeMap();
            map.Update(Ticks(10), 100f, 10);
            var anchor = Ticks(10.0166666);
            map.Update(anchor, 200f, 20);

            Assert.That(map.TryMap(anchor - Ticks(0.010), 20, out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(200f).Within(1e-4f));
        }

        /// <summary>Checks that clearing and re-anchoring keeps the map usable.</summary>
        [Test]
        public void Clear_ThenUpdate_StartsOver()
        {
            var map = new MusicTimeMap();
            map.Update(Ticks(10), 100f, 10);
            map.Clear();

            Assert.That(map.TryMap(Ticks(10), 10, out _), Is.False);

            var anchor = Ticks(20);
            map.Update(anchor, 5f, 40);
            Assert.That(map.TryMap(anchor - Ticks(0.001), 40, out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(5f).Within(1e-4f));
        }
    }
}
