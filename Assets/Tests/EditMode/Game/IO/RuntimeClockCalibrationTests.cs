using System;
using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Covers the pairing between the input-system runtime clock, which dates touch events, and <see cref="InputClock"/>.
    /// </summary>
    public class RuntimeClockCalibrationTests
    {
        /// <summary>The runtime time of the calibration.</summary>
        private const double RuntimeAtCalibration = 100.0;

        /// <summary>The input-clock timestamp of the calibration.</summary>
        private const long TicksAtCalibration = 1_000_000_000;

        /// <summary>Converts seconds into <see cref="InputClock"/> timestamps.</summary>
        /// <param name="seconds">The time to convert.</param>
        /// <returns>The timestamp.</returns>
        private static long Ticks(double seconds)
        {
            return (long)Math.Round(seconds * InputClock.Frequency);
        }

        /// <summary>Checks that an event cannot be mapped before a calibration exists.</summary>
        [Test]
        public void TryMap_BeforeCalibration_ReturnsFalse()
        {
            var map = new RuntimeClockCalibration();

            Assert.That(map.TryMap(RuntimeAtCalibration, 0, long.MaxValue, out var ticks), Is.False);
            Assert.That(ticks, Is.Zero);
        }

        /// <summary>Checks that an event of the current frame is placed backwards from the calibration.</summary>
        [Test]
        public void TryMap_MapsAnEarlierEvent()
        {
            var map = new RuntimeClockCalibration();
            map.Update(RuntimeAtCalibration, TicksAtCalibration);

            Assert.That(map.TryMap(RuntimeAtCalibration - 0.010, 0, long.MaxValue, out var ticks), Is.True);
            Assert.That(ticks, Is.EqualTo(TicksAtCalibration - Ticks(0.010)));
        }

        /// <summary>Checks that an event dated after the calibration is rejected instead of mapped into the future.</summary>
        [Test]
        public void TryMap_FutureEvent_ReturnsFalse()
        {
            var map = new RuntimeClockCalibration();
            map.Update(RuntimeAtCalibration, TicksAtCalibration);

            Assert.That(map.TryMap(RuntimeAtCalibration + 0.001, 0, long.MaxValue, out var ticks), Is.False);
            Assert.That(ticks, Is.Zero);
        }

        /// <summary>Checks that a touch that started before a pause is rejected instead of mapped.</summary>
        [Test]
        public void TryMap_StaleEvent_ReturnsFalse()
        {
            var map = new RuntimeClockCalibration();
            map.Update(RuntimeAtCalibration, TicksAtCalibration);

            Assert.That(map.TryMap(RuntimeAtCalibration - 1.001, 0, long.MaxValue, out _), Is.False);
        }

        /// <summary>Checks that the result is clamped into the interval the caller allows.</summary>
        [Test]
        public void TryMap_ClampsToTheGivenRange()
        {
            var map = new RuntimeClockCalibration();
            map.Update(RuntimeAtCalibration, TicksAtCalibration);
            var oldest = TicksAtCalibration - Ticks(0.010);
            var newest = TicksAtCalibration - Ticks(0.005);

            Assert.That(map.TryMap(RuntimeAtCalibration - 0.050, oldest, newest, out var low), Is.True);
            Assert.That(low, Is.EqualTo(oldest));

            Assert.That(map.TryMap(RuntimeAtCalibration - 0.001, oldest, newest, out var high), Is.True);
            Assert.That(high, Is.EqualTo(newest));
        }

        /// <summary>Checks that clearing drops the pairing.</summary>
        [Test]
        public void Clear_DropsThePairing()
        {
            var map = new RuntimeClockCalibration();
            map.Update(RuntimeAtCalibration, TicksAtCalibration);
            map.Clear();

            Assert.That(map.IsValid, Is.False);
            Assert.That(map.TryMap(RuntimeAtCalibration, 0, long.MaxValue, out _), Is.False);
        }
    }
}
