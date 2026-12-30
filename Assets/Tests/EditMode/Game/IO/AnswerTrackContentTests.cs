using System;
using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Verifies the onset rounding that every backend uses for the answer track.</summary>
    public class AnswerTrackContentTests
    {
        /// <summary>The sample rate of the track.</summary>
        private const int SampleRate = 48000;

        /// <summary>The length of the track in frames.</summary>
        private const long FrameCount = SampleRate;

        /// <summary>Checks the rounding, the delay and the limits of the track.</summary>
        /// <param name="time">The time of the answer in seconds.</param>
        /// <param name="delaySeconds">The delay of the whole track in seconds.</param>
        /// <param name="expectedFrame">The expected onset.</param>
        /// <param name="isInside">Whether the onset lies on the track.</param>
        [TestCase(0.25, 0, 12000, true)]
        [TestCase(0.25 + 0.4 / SampleRate, 0, 12000, true)]
        [TestCase(0.25 + 0.6 / SampleRate, 0, 12001, true)]
        [TestCase(0.25, 0.01, 12480, true)]
        [TestCase(-0.5, 0, 0, true)]
        [TestCase(1.0 - 1.0 / SampleRate, 0, 47999, true)]
        [TestCase(1.0, 0, 48000, false)]
        public void TryGetOnsetFrame_RoundsAndLimits(double time, double delaySeconds, long expectedFrame, bool isInside)
        {
            var sound = new AnswerSoundPcm(new float[2], SampleRate, 2);
            var answer = new AnswerSoundEvent(time, AnswerSoundKind.Normal);
            var content = new AnswerTrackContent(SampleRate, 2, FrameCount, sound, sound, new[] { answer }, delaySeconds);

            Assert.That(content.TryGetOnsetFrame(answer, out var frame), Is.EqualTo(isInside));
            Assert.That(frame, Is.EqualTo(expectedFrame));
        }
    }
}
