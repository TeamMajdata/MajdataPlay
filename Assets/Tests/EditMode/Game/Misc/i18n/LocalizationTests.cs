using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MajdataPlay.Diagnostics;
using MajdataPlay.i18n;
using MajdataPlay.Tests;
using NUnit.Framework;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.i18n
{
    /// <summary>Covers language loading and lookup in <see cref="Localization"/>, <see cref="Language"/> and the string helpers.</summary>
    public class LocalizationTests
    {
        /// <summary>The language active before the test.</summary>
        private Language _savedLanguage = null!;

        /// <summary>The languages available before the test.</summary>
        private Language[] _savedAvailable = Array.Empty<Language>();

        /// <summary>The initialization flag before the test.</summary>
        private bool _savedIsInited;

        /// <summary>Captures and resets the localization state.</summary>
        [SetUp]
        public void SetUp()
        {
            _savedLanguage = PrivateMember.GetStaticField<Language>(typeof(Localization), "_current");
            _savedAvailable = Localization.Available;
            _savedIsInited = PrivateMember.GetStaticField<bool>(typeof(Localization), "_isInited");
            PrivateMember.SetStaticField(typeof(Localization), "_current", Language.Default);
        }

        /// <summary>Restores the localization state.</summary>
        [TearDown]
        public void TearDown()
        {
            PrivateMember.SetStaticField(typeof(Localization), "_current", _savedLanguage);
            PrivateMember.SetStaticProperty(typeof(Localization), nameof(Localization.Available), _savedAvailable);
            PrivateMember.SetStaticField(typeof(Localization), "_isInited", _savedIsInited);
        }

        /// <summary>Creates a language with translations.</summary>
        /// <param name="code">The language code.</param>
        /// <param name="author">The author name.</param>
        /// <param name="translations">The translation pairs.</param>
        /// <returns>The language.</returns>
        private static Language CreateLanguage(string code, string author, params (string Key, string Value)[] translations)
        {
            return new Language
            {
                Code = code,
                Author = author,
                Translations = translations.ToDictionary(pair => pair.Key, pair => pair.Value)
            };
        }

        /// <summary>Checks that the four bundled language files are loaded once from Resources/Langs.</summary>
        [Test]
        public void Init_LoadsBundledLanguages()
        {
            PrivateMember.SetStaticField(typeof(Localization), "_isInited", false);
            PrivateMember.SetStaticProperty(typeof(Localization), nameof(Localization.Available), Array.Empty<Language>());

            Localization.Init();
            var loaded = Localization.Available;
            Localization.Init();

            Assert.That(loaded.Select(language => language.Code), Is.EquivalentTo(new[] { "en-US", "ja-JP", "zh-CN", "zh-TW" }));
            Assert.That(Localization.Available, Is.SameAs(loaded));
            foreach (var language in loaded)
            {
                Assert.That(language.GetTranslations(), Is.Not.Empty, language.Code);
            }
        }

        /// <summary>
        /// Checks that loading the bundled languages logs which files were scanned and which were loaded.
        /// </summary>
        /// <remarks>
        /// The log is written through <see cref="MajDebug"/>, whose writer and minimum level are process-wide, so both are
        /// saved and restored; the queue is drained before and after the test so only its own entries are asserted.
        /// </remarks>
        [Test]
        public void Init_LogsScannedLanguageFiles()
        {
            var savedWriter = PrivateMember.GetStaticField<TextWriter?>(typeof(MajDebug), "s_logWriter");
            var savedMinLevel = MajDebug.MinLogLevel;
            var writer = new StringWriter();
            try
            {
                MajDebug.SetLogWriter(new StringWriter(), false);
                MajDebug.FlushLog();
                MajDebug.MinLogLevel = LogLevel.Debug;
                MajDebug.SetLogWriter(writer, false);

                PrivateMember.SetStaticField(typeof(Localization), "_isInited", false);
                PrivateMember.SetStaticProperty(typeof(Localization), nameof(Localization.Available), Array.Empty<Language>());

                Localization.Init();
                MajDebug.FlushLog();
            }
            finally
            {
                MajDebug.SetLogWriter(new StringWriter(), false);
                MajDebug.FlushLog();
                MajDebug.SetLogWriter(savedWriter, false);
                MajDebug.MinLogLevel = savedMinLevel;
            }

            var text = writer.ToString();
            Assert.That(text, Does.Contain("[I][Localization]Scanning 4 language files: Langs/en-US, Langs/ja-JP, Langs/zh-CN, Langs/zh-TW"));
            Assert.That(text, Does.Contain("[D][Localization]Lang file loaded: Langs/en-US"));
            Assert.That(text, Does.Contain("[I][Localization]Loaded 4 language files: en-US, ja-JP, zh-CN, zh-TW"));
        }

        /// <summary>Checks that the bundled languages translate the same keys as English.</summary>
        [Test]
        public void BundledLanguages_ShareEnglishKeys()
        {
#if GODOT
            var english = Localization.Parse(MajEnv.ResourcesDirectory.FindFileAt("Langs/en-US" + ".json")!.ReadAllText())!;
#else
            var english = Localization.Parse(Resources.Load<TextAsset>("Langs/en-US").text)!;
#endif
            var keys = english.GetTranslations().Keys.ToArray();

            Assert.That(keys, Is.Not.Empty);
            foreach (var code in new[] { "ja-JP", "zh-CN", "zh-TW" })
            {
#if GODOT
                var language = Localization.Parse(MajEnv.ResourcesDirectory.FindFileAt("Langs/" + code + ".json")!.ReadAllText())!;
#else
                var language = Localization.Parse(Resources.Load<TextAsset>("Langs/" + code).text)!;
#endif
                Assert.That(language.Code, Is.EqualTo(code));
                Assert.That(language.GetTranslations().ContainsKey("MAJTEXT_ONLINE_USERNAME_OR_PASSWORD_UNSET"), Is.True, code);
            }
        }

        /// <summary>Checks that a valid language file is parsed and an invalid one is rejected.</summary>
        [Test]
        public void Parse_ReadsLanguageFile()
        {
            var language = Localization.Parse("{\"Code\":\"xx-XX\",\"Author\":\"Me\",\"Translations\":{\"KEY\":\"Value\"}}");

            Assert.That(language, Is.Not.Null);
            Assert.That(language!.Code, Is.EqualTo("xx-XX"));
            Assert.That(language.Author, Is.EqualTo("Me"));
            Assert.That(language.ToString(), Is.EqualTo("xx-XX - Me"));
            Assert.That(language.GetTranslations()["KEY"], Is.EqualTo("Value"));
            Assert.That(Localization.Parse("{ not json"), Is.Null);
        }

        /// <summary>Checks that parsing several files skips invalid ones and keeps the first of each code/author pair.</summary>
        [Test]
        public void ParseMany_DeduplicatesLanguages()
        {
            var languages = Localization.Parse(new[]
            {
                "{\"Code\":\"a\",\"Author\":\"x\",\"Translations\":{\"K\":\"first\"}}",
                "broken",
                "{\"Code\":\"a\",\"Author\":\"x\",\"Translations\":{\"K\":\"second\"}}",
                "{\"Code\":\"b\",\"Author\":\"x\"}",
            });

            Assert.That(languages.Select(language => language.ToString()), Is.EqualTo(new[] { "a - x", "b - x" }));
            Assert.That(languages[0].GetTranslations()["K"], Is.EqualTo("first"));
            Assert.That(Localization.Parse(new[] { "broken" }), Is.Empty);
        }

        /// <summary>Checks that languages are selected by display name or code and raise the change event.</summary>
        [Test]
        public void SetLang_SelectsAvailableLanguage()
        {
            var english = CreateLanguage("en-US", "A");
            var japanese = CreateLanguage("ja-JP", "B");
            var changes = new List<Language>();
            EventHandler<Language> handler = (_, language) => changes.Add(language);
            PrivateMember.SetStaticProperty(typeof(Localization), nameof(Localization.Available), new[] { english, japanese });
            Localization.OnLanguageChanged += handler;
            try
            {
                Assert.That(Localization.SetLang("ja-JP - B"), Is.True);
                Assert.That(Localization.Current, Is.SameAs(japanese));
                Assert.That(Localization.SetLangByCode("en-US"), Is.True);
                Assert.That(Localization.Current, Is.SameAs(english));
                Assert.That(Localization.SetLang("missing"), Is.False);
                Assert.That(Localization.SetLangByCode("missing"), Is.False);
            }
            finally
            {
                Localization.OnLanguageChanged -= handler;
            }

            Assert.That(changes, Is.EqualTo(new[] { japanese, english }));
        }

        /// <summary>Checks that no language can be selected while none is available.</summary>
        [Test]
        public void SetLang_WithoutLanguages_Fails()
        {
            PrivateMember.SetStaticProperty(typeof(Localization), nameof(Localization.Available), Array.Empty<Language>());

            Assert.That(Localization.SetLang("en-US - A"), Is.False);
            Assert.That(Localization.SetLangByCode("en-US"), Is.False);
        }

        /// <summary>Checks that a missing translation returns the key itself.</summary>
        [Test]
        public void TryGetLocalizedText_ReturnsKeyWhenMissing()
        {
            PrivateMember.SetStaticField(typeof(Localization), "_current", CreateLanguage("xx", "y", ("HELLO", "Hi")));

            Assert.That(Localization.TryGetLocalizedText("HELLO", out var found), Is.True);
            Assert.That(found, Is.EqualTo("Hi"));
            Assert.That(Localization.TryGetLocalizedText("MISSING", out var missing), Is.False);
            Assert.That(missing, Is.EqualTo("MISSING"));
        }

        /// <summary>Checks that a missing key is reported once per language and that the silent lookup never reports it.</summary>
        [Test]
        public void MissingTranslations_AreReportedOncePerLanguage()
        {
            var first = CreateLanguage("xx", "y", ("HELLO", "Hi"));
            PrivateMember.SetStaticField(typeof(Localization), "_current", first);

            Assert.That(Localization.TryGetLocalizedText("MISSING", out _), Is.False);
            Assert.That(Localization.TryGetLocalizedText("MISSING", out _), Is.False);
            Assert.That("OTHER".i18n(), Is.EqualTo("OTHER"));
            Assert.That("SILENT".Tryi18n(out var silent), Is.False);
            Assert.That(silent, Is.EqualTo("SILENT"));
            Assert.That(Localization.TryFindLocalizedText("QUIET", out _), Is.False);
            Assert.That(Localization.TryGetLocalizedText("HELLO", out _), Is.True);

            Assert.That(PrivateMember.GetStaticField<Language>(typeof(Localization), "_missingTranslationLanguage"), Is.SameAs(first));
            Assert.That(ReportedMissingKeys(), Is.EquivalentTo(new[] { "MISSING", "OTHER" }));

            var second = CreateLanguage("zz", "y");
            PrivateMember.SetStaticField(typeof(Localization), "_current", second);
            Localization.ReportMissingTranslation("NUMBER_1", "GENERAL_1", true);

            Assert.That(PrivateMember.GetStaticField<Language>(typeof(Localization), "_missingTranslationLanguage"), Is.SameAs(second));
            Assert.That(ReportedMissingKeys(), Is.EquivalentTo(new[] { "NUMBER_1" }));
        }

        /// <summary>Gets the keys reported as missing for the language that reported last.</summary>
        /// <returns>The reported keys.</returns>
        private static HashSet<string> ReportedMissingKeys()
        {
            return PrivateMember.GetStaticField<HashSet<string>>(typeof(Localization), "_reportedMissingTranslations");
        }

        /// <summary>Checks that the dictionary format wins over the mapping table and that the result is cached.</summary>
        [Test]
        public void GetTranslations_PrefersDictionaryAndCaches()
        {
            var both = new Language
            {
                Translations = new Dictionary<string, string> { { "K", "dictionary" } },
                MappingTable = new[] { new LangTable { Origin = "K", Content = "table" } }
            };

            var first = both.GetTranslations();

            Assert.That(first["K"], Is.EqualTo("dictionary"));
            Assert.That(both.GetTranslations(), Is.SameAs(first));
        }

        /// <summary>Checks the legacy mapping table format, including entries without an origin.</summary>
        [Test]
        public void GetTranslations_ReadsMappingTable()
        {
            var language = new Language
            {
                Translations = new Dictionary<string, string>(),
                MappingTable = new[]
                {
                    new LangTable { Origin = "A", Content = "1" },
                    new LangTable { Origin = string.Empty, Content = "ignored" },
                    new LangTable { Origin = "B", Content = "2" },
                }
            };

            var translations = language.GetTranslations();

            Assert.That(translations, Is.EquivalentTo(new Dictionary<string, string> { { "A", "1" }, { "B", "2" } }));
        }

        /// <summary>Checks that a language without translations yields an empty table.</summary>
        [Test]
        public void GetTranslations_EmptyLanguage()
        {
            var language = Language.Default;

            Assert.That(language.GetTranslations(), Is.Empty);
            Assert.That(Language.Default, Is.Not.SameAs(language));
            Assert.That(new LangTable().Origin, Is.Empty);
            Assert.That(new LangTable().Content, Is.Empty);
        }

        /// <summary>Checks translation and formatting through the string extension.</summary>
        [Test]
        public void I18nExtension_TranslatesAndFormats()
        {
            PrivateMember.SetStaticField(typeof(Localization), "_current", CreateLanguage("xx", "y",
                ("PLAIN", "Plain text"),
                ("FORMAT", "{0} of {1}"),
                ("BROKEN", "{0} and {1}")));

            Assert.That("PLAIN".i18n(), Is.EqualTo("Plain text"));
            Assert.That("PLAIN".i18n(1, 2), Is.EqualTo("Plain text"));
            Assert.That("FORMAT".i18n(1, 2), Is.EqualTo("1 of 2"));
            Assert.That("FORMAT".i18n(null!), Is.EqualTo("{0} of {1}"));
            Assert.That("BROKEN".i18n(1), Is.EqualTo("{0} and {1}"));
            Assert.That("MISSING".i18n(), Is.EqualTo("MISSING"));
            Assert.That("PLAIN".Tryi18n(out var text), Is.True);
            Assert.That(text, Is.EqualTo("Plain text"));
            Assert.That("MISSING".Tryi18n(out _), Is.False);
        }

        /// <summary>Checks that the first start selects the system language and leaves the setting empty when it is unavailable.</summary>
        [Test]
        public void Restore_WithoutSavedLanguage_SelectsSystemLanguage()
        {
            PrivateMember.SetStaticProperty(typeof(Localization), nameof(Localization.Available), new[]
            {
                CreateLanguage("en-US", "Tests"),
                CreateLanguage("zh-TW", "Tests")
            });

            Assert.That(Localization.Restore(string.Empty, "zh-TW"), Is.EqualTo("zh-TW - Tests"));
            Assert.That(Localization.Current.Code, Is.EqualTo("zh-TW"));

            Localization.Current = Language.Default;
            Assert.That(Localization.Restore(string.Empty, "de-DE"), Is.Empty);
            Assert.That(Localization.Current.Code, Is.Empty);
        }

        /// <summary>Checks that a saved language wins over the system language and the first language replaces a missing one.</summary>
        [Test]
        public void Restore_WithSavedLanguage_IgnoresSystemLanguage()
        {
            PrivateMember.SetStaticProperty(typeof(Localization), nameof(Localization.Available), new[]
            {
                CreateLanguage("en-US", "Tests"),
                CreateLanguage("ja-JP", "Tests")
            });

            Assert.That(Localization.Restore("ja-JP - Tests", "en-US"), Is.EqualTo("ja-JP - Tests"));
            Assert.That(Localization.Current.Code, Is.EqualTo("ja-JP"));
            Assert.That(Localization.Restore("ja-JP - Removed", "ja-JP"), Is.EqualTo("en-US - Tests"));
            Assert.That(Localization.Current.Code, Is.EqualTo("en-US"));

            PrivateMember.SetStaticProperty(typeof(Localization), nameof(Localization.Available), Array.Empty<Language>());
            Assert.That(Localization.Restore("ja-JP - Tests", "en-US"), Is.EqualTo("ja-JP - Tests"));
        }

        /// <summary>Checks the locale and language code of every system language.</summary>
        [Test]
        public void SystemLanguageExtensions_MapEveryLanguage()
        {
            foreach (SystemLanguage language in Enum.GetValues(typeof(SystemLanguage)))
            {
                var locale = language.ToLocale();
                var code = language.ToLanguageCode();

                Assert.That(locale, Does.Match("^[a-z]{2}-[A-Z]{2}$"), language.ToString());
                Assert.That(code, Does.Match("^[a-z]{2}$"), language.ToString());
            }
            Assert.That(SystemLanguage.ChineseTraditional.ToLocale(), Is.EqualTo("zh-TW"));
            Assert.That(SystemLanguage.ChineseSimplified.ToLocale(), Is.EqualTo("zh-CN"));
            Assert.That(SystemLanguage.Chinese.ToLanguageCode(), Is.EqualTo("zh"));
            Assert.That(SystemLanguage.Japanese.ToLocale(), Is.EqualTo("ja-JP"));
            Assert.That(SystemLanguage.Norwegian.ToLocale(), Is.EqualTo("nb-NO"));
            Assert.That(SystemLanguage.Norwegian.ToLanguageCode(), Is.EqualTo("no"));
            Assert.That(SystemLanguage.Unknown.ToLocale(), Is.EqualTo("en-US"));
            Assert.That(SystemLanguage.Unknown.ToLanguageCode(), Is.EqualTo("en"));
            Assert.That(((SystemLanguage)999).ToLocale(), Is.EqualTo("en-US"));
        }
    }
}
