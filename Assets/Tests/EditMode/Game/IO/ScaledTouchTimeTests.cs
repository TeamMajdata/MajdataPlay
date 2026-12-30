using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Tests <see cref="ScaledTouchTime"/>.</summary>
    public sealed class ScaledTouchTimeTests
    {
        /// <summary>The monotonic system time at which the game started, as measured on a phone.</summary>
        private const double StartSeconds = 168672.1;

        /// <summary>Checks that an event in milliseconds gets its age back with a precision far below a millisecond.</summary>
        /// <param name="runtimeSeconds">The time since the start of the game.</param>
        /// <param name="ageSeconds">The age of the event.</param>
        [TestCase(21.6, 0.0076)]
        [TestCase(21.6, 0)]
        [TestCase(7200, 0.0313)]
        public void Correct_MillisecondEvent_RestoresAge(double runtimeSeconds, double ageSeconds)
        {
            var monotonicSeconds = StartSeconds + runtimeSeconds;
            var reported = ((monotonicSeconds - ageSeconds) * 1000) - StartSeconds;

            var corrected = ScaledTouchTime.Correct(reported, runtimeSeconds, monotonicSeconds);

            Assert.That(runtimeSeconds - corrected, Is.EqualTo(ageSeconds).Within(1e-6));
        }

        /// <summary>Checks that an engine that reports seconds is left alone.</summary>
        [Test]
        public void Correct_EventInSeconds_IsUnchanged()
        {
            Assert.That(ScaledTouchTime.Correct(21.59, 21.6, StartSeconds + 21.6), Is.EqualTo(21.59));
        }
    }
}
