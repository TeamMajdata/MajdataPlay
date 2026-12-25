using System;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.GamePlay.Parsing
{
    /// <summary>Checks the texts and the center title shared by both engine hosts.</summary>
    public class GameplayChartDisplayTests
    {
        /// <summary>Checks the percentage below the localized loading message.</summary>
        /// <param name="progress">Loaded fraction.</param>
        /// <param name="expected">Displayed percentage.</param>
        [TestCase(0, 0)]
        [TestCase(0.12345, 12.345)]
        [TestCase(1, 100)]
        public void GetLoadingText_ShowsTwoDecimals(double progress, double expected)
        {
            Assert.That(GameplayChart.GetLoadingText(progress), Is.EqualTo($"{"MAJTEXT_LOADING_CHART".i18n()}...\n{expected:F2}%"));
        }

        /// <summary>Checks the message of the note loader, whose percent sign belongs to the source format.</summary>
        [Test]
        public void GetLoadFailureText_KeepsSourceFormat()
        {
            var text = GameplayChart.GetLoadFailureText(new InvalidOperationException("Broken chain"));

            Assert.That(text, Is.EqualTo($"{"MAJTEXT_ERR_LOAD_CHART_FAILED".i18n()}\nBroken chain%"));
        }

        /// <summary>Checks which displays keep their title after the music has started.</summary>
        /// <param name="option">Value of the center display.</param>
        /// <param name="expected">Whether the title disappears.</param>
        [TestCase(BGInfoOption.Achievement_101, true)]
        [TestCase(BGInfoOption.Achievement_100, true)]
        [TestCase(BGInfoOption.Achievement, true)]
        [TestCase(BGInfoOption.AchievementClassical, true)]
        [TestCase(BGInfoOption.AchievementClassical_100, true)]
        [TestCase(BGInfoOption.S_Border, true)]
        [TestCase(BGInfoOption.SS_Border, true)]
        [TestCase(BGInfoOption.SSS_Border, true)]
        [TestCase(BGInfoOption.MyBest, true)]
        [TestCase(BGInfoOption.DXScore, true)]
        [TestCase(BGInfoOption.CPCombo, false)]
        [TestCase(BGInfoOption.PCombo, false)]
        [TestCase(BGInfoOption.Combo, false)]
        [TestCase(BGInfoOption.DXScoreRank, false)]
        [TestCase(BGInfoOption.Diff, false)]
        [TestCase(BGInfoOption.None, false)]
        public void HidesInfoHeader_AppliesToScores(BGInfoOption option, bool expected)
        {
            Assert.That(GameplayChart.HidesInfoHeader(option), Is.EqualTo(expected));
        }
    }
}
