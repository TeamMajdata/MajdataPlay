#nullable enable
using MajdataPlay.i18n;
using System;
using UnityEngine;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Classifies the locale reported by Godot as the system language Unity reports on the same device.</summary>
    internal static class SystemLocale
    {
        /// <summary>The characters separating the subtags of BCP 47, POSIX and Java locale names.</summary>
        private static readonly char[] Separators = { '-', '_', '.', '@', '#' };

        /// <summary>Finds the system language of a locale.</summary>
        /// <param name="locale">The operating system's locale, such as "zh_Hant_HK" or "ja_JP.UTF-8".</param>
        /// <returns>The system language, or <see cref="SystemLanguage.Unknown"/> when Unity does not distinguish it.</returns>
        internal static SystemLanguage GetLanguage(string locale)
        {
            var tags = locale.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            if (tags.Length == 0)
            {
                return SystemLanguage.Unknown;
            }
            var code = tags[0].ToLowerInvariant();
            if (code == "zh")
            {
                return IsTraditional(tags) ? SystemLanguage.ChineseTraditional : SystemLanguage.ChineseSimplified;
            }
            if (code is "nb" or "nn")
            {
                return SystemLanguage.Norwegian;
            }
            foreach (var language in Enum.GetValues<SystemLanguage>())
            {
                if (language.ToLanguageCode() == code)
                {
                    return language;
                }
            }
            return SystemLanguage.Unknown;
        }

        /// <summary>Reads the script of a Chinese locale, or derives it from the region when the script is absent.</summary>
        /// <param name="tags">The subtags of the locale.</param>
        /// <returns>Whether the locale is written in Traditional Chinese.</returns>
        private static bool IsTraditional(string[] tags)
        {
            var isTraditionalRegion = false;
            foreach (var tag in tags)
            {
                switch (tag.ToUpperInvariant())
                {
                    case "HANT":
                        return true;
                    case "HANS":
                        return false;
                    case "HK":
                    case "MO":
                    case "TW":
                        isTraditionalRegion = true;
                        break;
                }
            }
            return isTraditionalRegion;
        }
    }
}
