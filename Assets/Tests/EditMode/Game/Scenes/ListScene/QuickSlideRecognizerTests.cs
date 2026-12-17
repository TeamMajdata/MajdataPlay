using System;
using MajdataPlay.IO;
using MajdataPlay.Scenes.List;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes.ListScene
{
    /// <summary>Checks the supported list swipe paths with synthetic edge masks and a deterministic clock.</summary>
    public class QuickSlideRecognizerTests
    {
        /// <summary>Checks every distinct cabinet path and its direction.</summary>
        /// <param name="direction">Expected signed selection direction.</param>
        /// <param name="steps">Ordered logical contacts.</param>
        [TestCase(1, new[] { SensorArea.C, SensorArea.B7, SensorArea.E7 })]
        [TestCase(1, new[] { SensorArea.C, SensorArea.B6, SensorArea.E7 })]
        [TestCase(1, new[] { SensorArea.B2, SensorArea.C, SensorArea.B7 })]
        [TestCase(1, new[] { SensorArea.B2, SensorArea.C, SensorArea.B6 })]
        [TestCase(1, new[] { SensorArea.B3, SensorArea.C, SensorArea.B7 })]
        [TestCase(1, new[] { SensorArea.B3, SensorArea.C, SensorArea.B6 })]
        [TestCase(1, new[] { SensorArea.E3, SensorArea.B2, SensorArea.C })]
        [TestCase(1, new[] { SensorArea.E3, SensorArea.B3, SensorArea.C })]
        [TestCase(1, new[] { SensorArea.D3, SensorArea.E3, SensorArea.B2, SensorArea.C })]
        [TestCase(1, new[] { SensorArea.D3, SensorArea.E3, SensorArea.B3, SensorArea.C })]
        [TestCase(-1, new[] { SensorArea.C, SensorArea.B2, SensorArea.E3 })]
        [TestCase(-1, new[] { SensorArea.C, SensorArea.B3, SensorArea.E3 })]
        [TestCase(-1, new[] { SensorArea.B7, SensorArea.C, SensorArea.B2 })]
        [TestCase(-1, new[] { SensorArea.B7, SensorArea.C, SensorArea.B3 })]
        [TestCase(-1, new[] { SensorArea.B6, SensorArea.C, SensorArea.B2 })]
        [TestCase(-1, new[] { SensorArea.B6, SensorArea.C, SensorArea.B3 })]
        [TestCase(-1, new[] { SensorArea.D7, SensorArea.E7, SensorArea.B7, SensorArea.C })]
        [TestCase(-1, new[] { SensorArea.D7, SensorArea.E7, SensorArea.B6, SensorArea.C })]
        public void Update_MatchesExactlyOnceAtTheFinalStep(int direction, SensorArea[] steps)
        {
            var recognizer = new QuickSlideRecognizer();
            for (var i = 0; i < steps.Length; i++)
            {
                var result = recognizer.Update(Bit(steps[i]), TimeSpan.FromMilliseconds(i * 60));
                Assert.That(result, Is.EqualTo(i == steps.Length - 1 ? direction : 0));
            }
            Assert.That(recognizer.Update(0, TimeSpan.FromMilliseconds(250)), Is.Zero);
        }

        /// <summary>Checks the inclusive deadline and expiry with no partial match carried forward.</summary>
        /// <param name="milliseconds">Elapsed time to the last edge.</param>
        /// <param name="expected">Expected direction, zero for a timeout.</param>
        [TestCase(300, 1)]
        [TestCase(301, 0)]
        public void Update_UsesOneWindowForTheEntirePath(int milliseconds, int expected)
        {
            var recognizer = new QuickSlideRecognizer();
            recognizer.Update(Bit(SensorArea.B2), TimeSpan.Zero);
            Assert.That(recognizer.IsReserved(SensorArea.B2), Is.False);
            recognizer.Update(Bit(SensorArea.C), TimeSpan.FromMilliseconds(250));
            Assert.That(recognizer.IsReserved(SensorArea.B2), Is.True);
            Assert.That(recognizer.IsReserved(SensorArea.C), Is.True);
            Assert.That(recognizer.IsReserved(SensorArea.B3), Is.False);
            Assert.That(recognizer.Update(Bit(SensorArea.B6), TimeSpan.FromMilliseconds(milliseconds)), Is.EqualTo(expected));
            Assert.That(recognizer.IsReserved(SensorArea.B2), Is.EqualTo(expected != 0));
        }

        /// <summary>Checks tied directions, multi-step samples and reset of candidates evaluated before the winner.</summary>
        [Test]
        public void Update_ResolvesTiesAndClearsEveryPrefix()
        {
            var recognizer = new QuickSlideRecognizer();
            var both = Bit(SensorArea.B2) | Bit(SensorArea.C) | Bit(SensorArea.B7);
            Assert.That(recognizer.Update(both, TimeSpan.Zero), Is.EqualTo(1));
            Assert.That(recognizer.Update(Bit(SensorArea.E7), TimeSpan.FromMilliseconds(10)), Is.Zero);
            Assert.That(recognizer.Update(Bit(SensorArea.E3), TimeSpan.FromMilliseconds(20)), Is.Zero);
        }

        /// <summary>Checks cancellation, reversed timestamps and out-of-order edges.</summary>
        [Test]
        public void Update_CannotCompleteAfterResetOrClockReversal()
        {
            var recognizer = new QuickSlideRecognizer();
            var prefix = Bit(SensorArea.C) | Bit(SensorArea.B6);
            recognizer.Update(prefix, TimeSpan.Zero);
            recognizer.Reset();
            Assert.That(recognizer.IsReserved(SensorArea.C), Is.False);
            Assert.That(recognizer.Update(Bit(SensorArea.E7), TimeSpan.Zero), Is.Zero);
            recognizer.Update(prefix, TimeSpan.FromMilliseconds(100));
            Assert.That(recognizer.Update(Bit(SensorArea.E7), TimeSpan.FromMilliseconds(90)), Is.Zero);
            Assert.That(recognizer.Update(Bit(SensorArea.B6), TimeSpan.FromMilliseconds(120)), Is.Zero);
        }

        /// <summary>Checks that an expired candidate can start again on the very next observed press.</summary>
        [Test]
        public void Update_RestartsAtTheFirstEdgeAfterTimeout()
        {
            var recognizer = new QuickSlideRecognizer();
            recognizer.Update(Bit(SensorArea.C), TimeSpan.Zero);
            recognizer.Update(Bit(SensorArea.C), TimeSpan.FromMilliseconds(350));
            recognizer.Update(Bit(SensorArea.B3), TimeSpan.FromMilliseconds(400));
            Assert.That(recognizer.Update(Bit(SensorArea.E3), TimeSpan.FromMilliseconds(450)), Is.EqualTo(-1));
        }

        /// <summary>Builds a press mask for a single area.</summary>
        /// <param name="area">The logical sensor.</param>
        /// <returns>The corresponding all-sensor bit.</returns>
        private static ulong Bit(SensorArea area)
        {
            return 1UL << (int)area;
        }
    }
}
