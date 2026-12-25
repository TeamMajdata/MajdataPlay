#nullable enable
using MajdataPlay.GodotPlayer;
using MajdataPlay.i18n;
using NUnit.Framework;
using UnityEngine;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Checks that Godot locale names reach the same entries of the original locale table as Unity's system language.</summary>
    public class SystemLocaleTests
    {
        /// <summary>Checks the script, region and platform spellings of the supported languages.</summary>
        /// <param name="locale">The locale name reported by the operating system.</param>
        /// <param name="expected">The locale of the language file.</param>
        [TestCase("zh_CN", "zh-CN")]
        [TestCase("zh", "zh-CN")]
        [TestCase("zh_TW", "zh-TW")]
        [TestCase("zh_HK", "zh-TW")]
        [TestCase("zh_MO.UTF-8", "zh-TW")]
        [TestCase("zh-Hant", "zh-TW")]
        [TestCase("zh_Hant_HK", "zh-TW")]
        [TestCase("zh_TW_#Hant", "zh-TW")]
        [TestCase("zh_Hans_HK", "zh-CN")]
        [TestCase("ja_JP.UTF-8", "ja-JP")]
        [TestCase("en_GB", "en-US")]
        [TestCase("nb_NO", "nb-NO")]
        [TestCase("de_DE", "de-DE")]
        [TestCase("C", "en-US")]
        [TestCase("", "en-US")]
        public void GetLanguage_MapsLocale(string locale, string expected)
        {
            Assert.That(SystemLocale.GetLanguage(locale).ToLocale(), Is.EqualTo(expected));
        }

        /// <summary>Checks that an unlisted language is unknown rather than the first entry with a default code.</summary>
        [Test]
        public void GetLanguage_UnlistedLanguage_IsUnknown()
        {
            Assert.That(SystemLocale.GetLanguage("cy_GB"), Is.EqualTo(SystemLanguage.Unknown));
        }
    }
}
