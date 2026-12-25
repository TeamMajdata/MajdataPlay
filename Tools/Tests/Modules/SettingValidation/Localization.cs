using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.i18n
{
    public static class Localization
    {
        public static Language Current = Language.English;
        public static event EventHandler<Language> OnLanguageChanged;
        public static int Subscribers => OnLanguageChanged?.GetInvocationList().Length ?? 0;
        public static void Change(Language language) { Current = language; OnLanguageChanged?.Invoke(null, language); }
        /// <summary>Uses real rendering translations while retaining the existing narrow general-label behavior.</summary>
        public static bool TryFindLocalizedText(string key, out string text)
        {
            if (Translations.IsRenderingKey(key) || key.Contains("_OPTION_", StringComparison.Ordinal))
            {
                return Translations.Tryi18n(key, out text);
            }
            text = Translations.i18n(key);
            return true;
        }

        /// <summary>Accepts missing-key diagnostics without introducing a production logging backend.</summary>
        public static void ReportMissingTranslation(string key, string fallbackKeys = null, bool isNumericValue = false)
        {
        }
    }
}
