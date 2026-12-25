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

        /// <summary>The latency that the simulated output reports, or null while it does not know it.</summary>
        private double? _latency;

        /// <summary>The simulated lead of the answer track, or null without one.</summary>
        private double? _answerLead;

        /// <summary>Starts every test with a clock that is locked to the music.</summary>
        [SetUp]
        public void SetUp()
        {
            _clock = new AudioLockedGameClock();
            _realigner = new MusicRealigner();
            _clock.Reset(0, 0, 0);
            _wall = 0;
            _seekCount = 0;
            _latency = LatencySeconds;
            _answerLead = 0;
        }

        /// <summary>Checks that nothing changes before the clock has started.</summary>
        [Test]
        public void TryUseReference_BeforeTheStart_PassesThePositionOn()
        {
            var clock = new AudioLockedGameClock();

            Assert.That(_realigner.TryUseReference(clock, 1, new MusicReference { HeardSeconds = 5 }, out var seekSeconds), Is.True);
            Assert.That(seekSeconds, Is.Null);
            Assert.That(_realigner.TryUseReference(clock, 1, default, out seekSeconds), Is.False);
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

        /// <summary>Checks that the music waits for the latency instead of being moved to a position that is late by all of it.</summary>
        [Test]
        public void TryUseReference_WhileTheLatencyIsUnknown_WaitsWithTheMove()
        {
            Run(5, wall => wall);
            Run(3, _ => null);
            _latency = null;
            Run(FrameSeconds * 3, _ => 5);
            Assert.That(_seekCount, Is.Zero);

            _latency = 0.25;
            Run(FrameSeconds, _ => 5);
            Assert.That(_seekCount, Is.EqualTo(1));
            Assert.That(_seekSeconds, Is.EqualTo(_clock.GameTime + 0.25).Within(1e-6));
        }

        /// <summary>Checks that the music is moved again when the output is lost before the first move was heard.</summary>
        [Test]
        public void TryUseReference_WhenTheOutputIsLostDuringTheMove_MovesTheMusicAgain()
        {
            Run(5, wall => wall);
            Run(3, _ => null);
            Run(FrameSeconds, _ => 5);
            Assert.That(_seekCount, Is.EqualTo(1));
            Run(1.5, _ => null);
            var firstSeek = _seekSeconds;
            Run(FrameSeconds, _ => firstSeek + FrameSeconds);
            Assert.That(_seekCount, Is.EqualTo(2));
            var heardFrom = _wall + LatencySeconds;
            Run(4, wall => _seekSeconds + Math.Max(0, wall - heardFrom));

            Assert.That(_seekCount, Is.EqualTo(2));
            Assert.That(_clock.GameTime, Is.EqualTo(_seekSeconds + _wall - heardFrom).Within(0.003));
        }

        /// <summary>Checks that music which cannot be brought to the chart is not moved forever.</summary>
        [Test]
        public void TryUseReference_WhenMovesDoNotHelp_GivesUp()
        {
            Run(5, wall => wall);
            Run(3, _ => null);
            var movedAt = 0.0;
            var seeks = 0;
            // Every move takes effect one second too late.
            Run(20, wall =>
            {
                if (_seekCount != seeks)
                {
                    seeks = _seekCount;
                    movedAt = wall;
                }
                return seeks == 0 ? 5 : _seekSeconds + Math.Max(0, wall - movedAt - 1);
            });

            Assert.That(_seekCount, Is.EqualTo(MusicRealigner.MaximumSeekCount));
        }

        /// <summary>Checks that music which is ahead of the chart is moved once, although its old position lies behind the request.</summary>
        [Test]
        public void TryUseReference_WhenTheMusicIsAhead_WaitsForTheMove()
        {
            Run(5, wall => wall);
            Run(1, _ => null);
            Run(0.2, wall => wall + 2);
            Assert.That(_seekCount, Is.EqualTo(1));
            var heardFrom = _wall;
            Run(4, wall => _seekSeconds + wall - heardFrom);

            Assert.That(_seekCount, Is.EqualTo(1));
            Assert.That(_clock.GameTime, Is.EqualTo(_seekSeconds + _wall - heardFrom).Within(0.003));
        }

        /// <summary>Checks that music which fell behind the answers is moved, although the clock could follow it.</summary>
        [Test]
        public void TryUseReference_WhenTheMusicFellBehindTheAnswers_MovesBoth()
        {
            Run(5, wall => wall);
            _answerLead = 0.1;
            Run(MusicRealigner.MinimumApartSeconds + FrameSeconds * 2, wall => wall - 0.1);
            Assert.That(_seekCount, Is.EqualTo(1));
            _answerLead = 0;
            var heardFrom = _wall + LatencySeconds;
            Run(4, wall => _seekSeconds + Math.Max(0, wall - heardFrom));

            Assert.That(_seekCount, Is.EqualTo(1));
            Assert.That(_clock.GameTime, Is.EqualTo(_seekSeconds + _wall - heardFrom).Within(0.003));
        }

        /// <summary>Checks that a difference that lasts for a moment or cannot be heard moves nothing.</summary>
        /// <param name="lead">The lead of the answers in seconds.</param>
        /// <param name="seconds">The time for which it lasts.</param>
        [TestCase(0.1, 0.1)]
        [TestCase(-0.1, 0.1)]
        [TestCase(0.01, 5)]
        public void TryUseReference_WhenTheAnswersAreHardlyApart_NeverMovesTheMusic(double lead, double seconds)
        {
            Run(5, wall => wall);
            _answerLead = lead;
            Run(seconds, wall => wall);
            _answerLead = 0;
            Run(2, wall => wall);

            Assert.That(_seekCount, Is.Zero);
        }

        /// <summary>Checks that a missing answer track never moves the music.</summary>
        [Test]
        public void TryUseReference_WithoutAnAnswerTrack_FollowsTheMusic()
        {
            _answerLead = null;
            Run(5, wall => wall - 0.1);

            Assert.That(_seekCount, Is.Zero);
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
                var reference = new MusicReference
                {
                    HeardSeconds = heard,
                    AnswerLeadSeconds = heard.HasValue ? _answerLead : null,
                    LatencySeconds = _latency,
                };
                var isUsable = _realigner.TryUseReference(_clock, _wall, reference, out var seekSeconds);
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
