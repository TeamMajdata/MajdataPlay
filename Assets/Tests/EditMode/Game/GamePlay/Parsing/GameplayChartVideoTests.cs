using MajdataPlay.Scenes.Game;
using MajSimai;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.GamePlay.Parsing
{
    /// <summary>Checks the background timing shared by both engine hosts.</summary>
    public class GameplayChartVideoTests
    {
        /// <summary>Checks that valid commands are returned in seconds.</summary>
        [Test]
        public void GetVideoTiming_ValidCommands_ReturnsBothValues()
        {
            var commands = new[] { new SimaiCommand("mv_seek", "2.5"), new SimaiCommand("mv_wait", "4") };

            Assert.That(GameplayChart.GetVideoTiming(commands), Is.EqualTo((2.5f, 4f)));
        }

        /// <summary>Checks that unusable values do not move the video.</summary>
        /// <param name="value">Value written in the chart file.</param>
        [TestCase("-1")]
        [TestCase("later")]
        public void GetVideoTiming_InvalidCommands_ReturnsZero(string value)
        {
            var commands = new[] { new SimaiCommand("mv_seek", value), new SimaiCommand("mv_wait", value) };

            Assert.That(GameplayChart.GetVideoTiming(commands), Is.EqualTo((0f, 0f)));
        }

        /// <summary>Checks that only the requested seek is scaled by the playback speed.</summary>
        [Test]
        public void GetVideoStart_ScalesSeekOnly()
        {
            Assert.That(GameplayChart.GetVideoStart(10, 2, 1.5f), Is.EqualTo(13f));
        }

        /// <summary>Checks the fade before the music and its clamped ends.</summary>
        [Test]
        public void GetBackgroundFade_RisesOnceDuringLeadIn()
        {
            Assert.That(GameplayChart.GetBackgroundFade(-5, 0), Is.EqualTo(0f));
            Assert.That(GameplayChart.GetBackgroundFade(-0.5f, -2), Is.EqualTo(1f));
            Assert.That(GameplayChart.GetBackgroundFade(0, 1), Is.EqualTo(1f));
            Assert.That(GameplayChart.GetBackgroundFade(-1.9f, -2), Is.GreaterThan(0f).And.LessThan(1f));
        }
    }
}
