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

        /// <summary>Checks that a delayed first audio position establishes the chart clock without the output latency.</summary>
        [Test]
        public void TickFromPlaybackStart_WaitsForAudibleProgressAndLocksAtThatPosition()
        {
            var clock = new AudioLockedGameClock();
            Assert.That(clock.TickFromPlaybackStart(-0.020, -0.020, 0, null, null), Is.EqualTo(-0.020));
            Assert.That(clock.TickFromPlaybackStart(0.016, 0.016, 0, null, null), Is.Zero);
            Assert.That(clock.TickFromPlaybackStart(0.100, 0.100, 0, 0, 0), Is.Zero);
            Assert.That(clock.IsInitialized, Is.False);

            Assert.That(clock.TickFromPlaybackStart(0.200, 0.200, 0, 0, 0.100), Is.EqualTo(0.100));
            Assert.That(clock.TickFromPlaybackStart(0.600, 0.600, 0, 0, 0.500), Is.EqualTo(0.500).Within(1e-9));
            Assert.That(clock.PhaseError, Is.EqualTo(0).Within(1e-9));
        }

        /// <summary>Checks that a missing reference falls back continuously from the requested seek position.</summary>
        [Test]
        public void TickFromPlaybackStart_TimesOutAtTheSeekPosition()
        {
            var clock = new AudioLockedGameClock();
            Assert.That(clock.TickFromPlaybackStart(10.100, 20.100, 20, 10, 5), Is.EqualTo(20));
            Assert.That(clock.TickFromPlaybackStart(10.200, 20.200, 20, 10, 35), Is.EqualTo(20));
            Assert.That(clock.IsInitialized, Is.False);

            Assert.That(clock.TickFromPlaybackStart(10.500, 20.500, 20, 10, null), Is.EqualTo(20));
            Assert.That(clock.IsInitialized, Is.True);
            Assert.That(clock.TickFromPlaybackStart(10.550, 20.550, 20, 10, null), Is.EqualTo(20.050).Within(1e-9));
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

        /// <summary>Checks that the temporary rate remains bounded and has enough time to correct either sign.</summary>
        /// <param name="phaseError">The initial audio lead or lag in output seconds.</param>
        [TestCase(-0.15)]
        [TestCase(0.15)]
        public void Reset_ExtendsCatchUpForLargerTrustedPhaseErrors(double phaseError)
        {
            var clock = new AudioLockedGameClock();
            var initialRate = 1 + Math.Sign(phaseError) * 0.05;
            clock.Reset(0, 1, 1 + phaseError, 2);
            Assert.That(clock.Rate, Is.EqualTo(initialRate).Within(1e-9));

            for (var i = 1; i <= 4; i++)
            {
                var wall = i * 0.5;
                clock.Tick(wall, 1 + phaseError + wall, true);
            }
            Assert.That(clock.Rate, Is.EqualTo(initialRate).Within(1e-9));
            Assert.That(clock.PhaseError, Is.EqualTo(phaseError / 3).Within(1e-9));

            clock.Tick(2.5, 3.5 + phaseError, true);
            clock.Tick(3, 4 + phaseError, true);
            Assert.That(clock.PhaseError, Is.Zero.Within(1e-9));

            clock.Tick(3.1, 4.1 + phaseError, true);
            Assert.That(clock.Rate, Is.EqualTo(1).Within(0.001));
        }

        /// <summary>Checks that only an initial error above 0.2 ms starts the temporary catch-up rate.</summary>
        /// <param name="phaseError">The initial audio lead or lag in output seconds.</param>
        /// <param name="expectedRate">The clock rate right after the reset.</param>
        [TestCase(-0.0002, 1)]
        [TestCase(0.0002, 1)]
        [TestCase(-0.0003, 0.99985)]
        [TestCase(0.0003, 1.00015)]
        public void Reset_CatchesUpOnlyAboveTheMinimumPhaseError(double phaseError, double expectedRate)
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0, phaseError, 2);
            Assert.That(clock.Rate, Is.EqualTo(expectedRate).Within(1e-9));
        }

        /// <summary>Checks that the trust limit and larger errors use ordinary phase locking.</summary>
        /// <param name="phaseError">An initial error at or beyond the trust limit, in output seconds.</param>
        [TestCase(-0.25)]
        [TestCase(0.25)]
        [TestCase(0.4)]
        public void Reset_WithUntrustedPhaseErrorUsesNormalLock(double phaseError)
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 1, 1 + phaseError, 2);
            Assert.That(clock.Rate, Is.EqualTo(1));

            Assert.That(clock.Tick(0.5, 1.5 + phaseError, true), Is.EqualTo(1.5));
            Assert.That(clock.Rate, Is.EqualTo(1 + Math.Sign(phaseError) * 0.0015).Within(1e-9));
        }

        /// <summary>Checks that a single long frame uses the temporary rate only until the deadline.</summary>
        [Test]
        public void Tick_SplitsFrameAtCatchUpDeadline()
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0.15, 0.10, 2);
            clock.Tick(0.9, 1.0, true);
            Assert.That(clock.Tick(1.8, 1.9, true), Is.EqualTo(1.905).Within(1e-9));

            Assert.That(clock.Tick(2.6, 2.7, true), Is.EqualTo(2.7).Within(1e-9));
            Assert.That(clock.PhaseError, Is.Zero.Within(1e-9));
        }

        /// <summary>Checks that temporary correction pauses during an outage and resumes after expected audio advancement.</summary>
        [Test]
        public void Tick_WithReferenceGapPausesAndResumesCatchUp()
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0.15, 0.10, 2);
            Assert.That(clock.Tick(0.5, 0.6, true), Is.EqualTo(0.6375).Within(1e-9));

            Assert.That(clock.Tick(1, 0, false), Is.EqualTo(1.1375).Within(1e-9));
            Assert.That(clock.Rate, Is.EqualTo(1));
            Assert.That(clock.Tick(2.5, 0, false), Is.EqualTo(2.6375).Within(1e-9));
            Assert.That(clock.Tick(3, 3.1, true), Is.EqualTo(3.1375).Within(1e-9));
            Assert.That(clock.Rate, Is.EqualTo(0.975).Within(1e-9));
            Assert.That(clock.Tick(4.5, 4.6, true), Is.EqualTo(4.6).Within(1e-9));
        }

        /// <summary>Checks that a discontinuity on return discards the old correction and preserves game time.</summary>
        /// <param name="restoredHeard">The new audio position on the first tick after the outage.</param>
        /// <param name="expectedRate">The ordinary correction rate one tick after the discontinuity.</param>
        [TestCase(5.1, 1.0015)]
        [TestCase(0.6, 0.9985)]
        public void Tick_WithReferenceJumpAfterGapDropsCatchUp(double restoredHeard, double expectedRate)
        {
            var clock = new AudioLockedGameClock();
            clock.Reset(0, 0.15, 0.10, 2);
            clock.Tick(0.5, 0.6, true);
            clock.Tick(2, 0, false);

            Assert.That(clock.Tick(3, restoredHeard, true), Is.EqualTo(3.1375).Within(1e-9));
            Assert.That(clock.SampleCount, Is.Zero);
            Assert.That(clock.Rate, Is.EqualTo(1));
            Assert.That(clock.Tick(3.5, restoredHeard + 0.5, true), Is.EqualTo(3.6375).Within(1e-9));
            Assert.That(clock.Rate, Is.EqualTo(expectedRate).Within(1e-9));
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
