using System;
using MajdataPlay.Timer;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Timer
{
    /// <summary>Covers the continuity and drift behavior of <see cref="AudioLockedGameClock"/>.</summary>
    public class AudioLockedGameClockTests
    {
        /// <summary>Checks that the clock only advances forwards and never jumps between frames.</summary>
        [Test]
        public void Tick_KeepsTimeContinuous()
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0, 0);
            var previous = 0.0;
            for (var frame = 1; frame <= 600; frame++)
            {
                var wall = frame / 60.0;
                var game = clock.Tick(wall, wall, true);
                Assert.That(game, Is.GreaterThanOrEqualTo(previous));
                Assert.That(game - previous, Is.LessThan(1.0 / 60.0 * 1.01));
                previous = game;
            }

            Assert.That(Math.Abs(clock.PhaseError), Is.LessThan(0.001));
        }

        /// <summary>Checks that normal-rate frames accumulate regression samples instead of never crossing the interval.</summary>
        [Test]
        public void Tick_SamplesAtNormalFrameRate()
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0, 0);
            for (var frame = 1; frame <= 60 * 10; frame++)
            {
                var wall = frame / 60.0;
                clock.Tick(wall, wall, true);
            }

            Assert.That(clock.SampleCount, Is.GreaterThanOrEqualTo(32));
            Assert.That(clock.EstimatedSlope, Is.EqualTo(1).Within(1e-6));
        }

        /// <summary>Checks that the rate follows a slightly faster audio clock without leaving a phase error behind.</summary>
        [Test]
        public void Tick_FollowsAudioRateWithoutDrift()
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0, 0);
            const double audioRate = 1.0001;
            for (var frame = 1; frame <= 60 * 30; frame++)
            {
                var wall = frame / 60.0;
                clock.Tick(wall, wall * audioRate, true);
            }

            Assert.That(clock.SampleCount, Is.GreaterThanOrEqualTo(32));
            Assert.That(clock.EstimatedSlope, Is.EqualTo(audioRate).Within(1e-6));
            Assert.That(clock.Rate, Is.EqualTo(audioRate).Within(0.00005));
            Assert.That(Math.Abs(clock.PhaseError), Is.LessThan(0.001));
        }

        /// <summary>Checks that an initial phase error is removed with a temporary rate without moving time backwards.</summary>
        [Test]
        public void Reset_WithCatchUpKeepsTimeMonotonic()
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0, -0.05, 2);
            var previous = 0.0;
            for (var frame = 1; frame <= 60 * 4; frame++)
            {
                var wall = frame / 60.0;
                var game = clock.Tick(wall, wall - 0.05, true);
                Assert.That(game, Is.GreaterThanOrEqualTo(previous));
                previous = game;
            }

            Assert.That(Math.Abs(clock.PhaseError), Is.LessThan(0.005));
        }

        /// <summary>Checks that a missing audio reference falls back to the system clock without changing the rate.</summary>
        [Test]
        public void Tick_WithoutReferenceKeepsTheSystemRate()
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0, 0);
            for (var frame = 1; frame <= 60; frame++)
            {
                clock.Tick(frame / 60.0, 0, false);
            }

            Assert.That(clock.Rate, Is.EqualTo(1).Within(1e-6));
            Assert.That(clock.GameTime, Is.EqualTo(1).Within(1e-3));
        }

        /// <summary>Checks that a large phase error is corrected by the rate instead of jumping the time.</summary>
        [Test]
        public void Tick_DoesNotJumpOnALargePhaseError()
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0, 0);
            var game = clock.Tick(1.0 / 60.0, 0.1, true);

            Assert.That(game, Is.LessThan(0.02));
            Assert.That(clock.Rate, Is.GreaterThan(0.99));
        }
    }
}
