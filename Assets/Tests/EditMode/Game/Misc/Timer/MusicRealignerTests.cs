using System;
using MajdataPlay.Timer;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Timer
{
    /// <summary>Covers how <see cref="MusicRealigner"/> joins music and chart after the output was interrupted.</summary>
    public class MusicRealignerTests
    {
        /// <summary>The length of a simulated frame.</summary>
        private const double FrameSeconds = 1.0 / 60;

        /// <summary>The output latency that the simulated backend reports.</summary>
        private const double LatencySeconds = 0.03;

        /// <summary>The clock under test.</summary>
        private AudioLockedGameClock _clock = new();

        /// <summary>The realigner under test.</summary>
        private MusicRealigner _realigner = new();

        /// <summary>The current wall clock time.</summary>
        private double _wall;

        /// <summary>The number of times the music was moved.</summary>
        private int _seekCount;

        /// <summary>The position that the music was moved to last.</summary>
        private double _seekSeconds;

        /// <summary>Starts every test with a clock that is locked to the music.</summary>
        [SetUp]
        public void SetUp()
        {
            _clock = new AudioLockedGameClock();
            _realigner = new MusicRealigner();
            _clock.Reset(0, 0, 0);
            _wall = 0;
            _seekCount = 0;
        }

        /// <summary>Checks that nothing changes before the clock has started.</summary>
        [Test]
        public void TryUseReference_BeforeTheStart_PassesThePositionOn()
        {
            var clock = new AudioLockedGameClock();

            Assert.That(_realigner.TryUseReference(clock, 1, 5, LatencySeconds, out var seekSeconds), Is.True);
            Assert.That(seekSeconds, Is.Null);
            Assert.That(_realigner.TryUseReference(clock, 1, null, LatencySeconds, out seekSeconds), Is.False);
            Assert.That(seekSeconds, Is.Null);
            Assert.That(clock.IsInitialized, Is.False);
        }

        /// <summary>Checks that a difference without an interruption is left to the clock.</summary>
        [Test]
        public void TryUseReference_WithoutAnInterruption_NeverMovesTheMusic()
        {
            Run(5, wall => wall - 0.5);

            Assert.That(_seekCount, Is.Zero);
        }

        /// <summary>Checks that a short gap is caught up without moving the music or stepping the chart.</summary>
        [Test]
        public void TryUseReference_AfterAShortGap_CatchesUpSmoothly()
        {
            Run(5, wall => wall);
            Run(0.12, _ => null);
            Run(4, wall => wall - 0.12);

            Assert.That(_seekCount, Is.Zero);
            Assert.That(_clock.GameTime, Is.EqualTo(_wall - 0.12).Within(0.003));
        }

        /// <summary>Checks that the music jumps to the chart after a long pause, whatever the restart still costs.</summary>
        /// <param name="restartSeconds">The time from the seek until the moved music is heard.</param>
        [TestCase(0.03)]
        [TestCase(0.15)]
        public void TryUseReference_AfterALongPause_MovesTheMusicOnce(double restartSeconds)
        {
            Run(5, wall => wall);
            Run(10, _ => null);
            var chart = _clock.GameTime;
            // The old position is heard until the moved music starts.
            Run(FrameSeconds, _ => 5);
            Assert.That(_seekCount, Is.EqualTo(1));
            Assert.That(_seekSeconds, Is.EqualTo(chart + FrameSeconds + LatencySeconds).Within(1e-6));
            var heardFrom = _wall + restartSeconds;
            Run(5, wall => _seekSeconds + Math.Max(0, wall - heardFrom));

            Assert.That(_seekCount, Is.EqualTo(1));
            Assert.That(_clock.GameTime, Is.EqualTo(_seekSeconds + _wall - heardFrom).Within(0.003));
        }

        /// <summary>Checks that a second interruption is handled like the first.</summary>
        [Test]
        public void TryUseReference_AfterASecondPause_MovesTheMusicAgain()
        {
            for (var pause = 1; pause <= 2; pause++)
            {
                var start = _wall;
                var music = _clock.GameTime;
                Run(3, wall => music + wall - start);
                Run(2, _ => null);
                Run(FrameSeconds, _ => music + 3);
                var heardFrom = _wall + LatencySeconds;
                Run(3, wall => _seekSeconds + Math.Max(0, wall - heardFrom));

                Assert.That(_seekCount, Is.EqualTo(pause));
                Assert.That(_clock.GameTime, Is.EqualTo(_seekSeconds + _wall - heardFrom).Within(0.003));
            }
        }

        /// <summary>Runs frames like the gameplay loop and checks that the chart never steps.</summary>
        /// <param name="seconds">The time to run for.</param>
        /// <param name="heardAt">Gets the heard position for a wall clock time.</param>
        private void Run(double seconds, Func<double, double?> heardAt)
        {
            var frames = (int)Math.Round(seconds / FrameSeconds);
            for (var frame = 0; frame < frames; frame++)
            {
                _wall += FrameSeconds;
                var heard = heardAt(_wall);
                var previous = _clock.GameTime;
                var isUsable = _realigner.TryUseReference(_clock, _wall, heard, LatencySeconds, out var seekSeconds);
                if (seekSeconds is double requested)
                {
                    _seekCount++;
                    _seekSeconds = requested;
                    Assert.That(isUsable, Is.False);
                }
                var game = _clock.Tick(_wall, heard.GetValueOrDefault(), isUsable);
                Assert.That(game - previous, Is.InRange(FrameSeconds * 0.85, FrameSeconds * 1.15));
            }
        }
    }
}
