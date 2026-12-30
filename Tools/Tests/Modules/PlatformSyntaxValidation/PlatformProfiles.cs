#nullable enable
using Microsoft.CodeAnalysis.CSharp;
using System.Collections.Generic;

namespace MajdataPlay.Tests.PlatformSyntaxValidation
{
    /// <summary>Builds the symbol sets used by the Unity and Tuanjie source branches.</summary>
    internal static class PlatformProfiles
    {
        /// <summary>Defines shared runtime, input, project and minimum engine version symbols.</summary>
        private static readonly string[] s_common =
        [
            "NET_4_6", "NET_UNITY_4_8", "ENABLE_INPUT_SYSTEM", "dUI_TextMeshPro",
            "UNITY_5_3_OR_NEWER", "UNITY_5_4_OR_NEWER", "UNITY_5_5_OR_NEWER", "UNITY_5_6_OR_NEWER",
            "UNITY_2017_1_OR_NEWER", "UNITY_2017_2_OR_NEWER", "UNITY_2017_3_OR_NEWER", "UNITY_2017_4_OR_NEWER",
            "UNITY_2018_1_OR_NEWER", "UNITY_2018_2_OR_NEWER", "UNITY_2018_3_OR_NEWER", "UNITY_2018_4_OR_NEWER",
            "UNITY_2019_1_OR_NEWER", "UNITY_2019_2_OR_NEWER", "UNITY_2019_3_OR_NEWER", "UNITY_2019_4_OR_NEWER",
            "UNITY_2020_1_OR_NEWER", "UNITY_2020_2_OR_NEWER", "UNITY_2020_3_OR_NEWER",
            "UNITY_2021_1_OR_NEWER", "UNITY_2021_2_OR_NEWER", "UNITY_2021_3_OR_NEWER",
            "UNITY_2022_1_OR_NEWER", "UNITY_2022_2_OR_NEWER", "UNITY_2022_3_OR_NEWER"
        ];

        /// <summary>Defines Unity 6 symbols that must stay off for Tuanjie 2022.3.</summary>
        private static readonly string[] s_unity =
        [
            "UNITY_2023_1_OR_NEWER", "UNITY_2023_2_OR_NEWER", "UNITY_2023_3_OR_NEWER",
            "UNITY_6000", "UNITY_6000_3", "UNITY_6000_3_17", "UNITY_6000_0_OR_NEWER",
            "UNITY_6000_1_OR_NEWER", "UNITY_6000_2_OR_NEWER", "UNITY_6000_3_OR_NEWER"
        ];

        /// <summary>Lists target symbols and the available player variants for this project.</summary>
        private static readonly (string Name, string[] Symbols, bool Has32Bit, bool HasMono)[] s_targets =
        [
            ("Windows", ["UNITY_STANDALONE", "UNITY_STANDALONE_WIN"], true, true),
            ("Linux", ["UNITY_STANDALONE", "UNITY_STANDALONE_LINUX"], false, true),
            ("macOS", ["UNITY_STANDALONE", "UNITY_STANDALONE_OSX"], false, true),
            ("Android", ["UNITY_ANDROID"], true, true),
            ("iOS", ["UNITY_IOS", "__STATIC_LINKING__", "__IOS__", "__UNIFIED__"], false, false),
            ("OpenHarmony", ["UNITY_OPENHARMONY"], false, false)
        ];

        /// <summary>Enumerates player variants and editor hosts with each active build target.</summary>
        /// <returns>Named Roslyn options for each combination of scripting symbols.</returns>
        public static IEnumerable<(string Name, CSharpParseOptions Options)> Create()
        {
            string[] checks = ["DEBUG", "UNITY_ASSERTIONS", "ENABLE_UNITY_COLLECTIONS_CHECKS"];
            foreach (var target in s_targets)
            {
                string[] engine = target.Name == "OpenHarmony" ? ["UNITY_2022", "UNITY_2022_3"] : s_unity;
                string[] symbols = [.. s_common, .. engine, .. target.Symbols];
                foreach (var host in new[] { "WIN", "LINUX", "OSX" })
                {
                    string[] editor = [.. symbols, .. checks, "UNITY_EDITOR", "UNITY_EDITOR_" + host,
                        "UNITY_64", "UNITY_EDITOR_64", "ENABLE_MONO", "UNITY_INCLUDE_TESTS"];
                    yield return ($"{target.Name} Editor {host}", Options(editor));
                }
                foreach (var backend in new[] { "IL2CPP", "MONO" })
                {
                    if (backend == "MONO" && !target.HasMono)
                    {
                        continue;
                    }
                    foreach (var bits in new[] { 32, 64 })
                    {
                        if (bits == 32 && !target.Has32Bit)
                        {
                            continue;
                        }
                        var name = $"{target.Name} {bits}-bit {backend}";
                        string[] player = [.. symbols, "ENABLE_" + backend];
                        if (bits == 64)
                        {
                            player = [.. player, "UNITY_64"];
                        }
                        yield return (name, Options(player));
                        yield return (name + " Development", Options([.. player, .. checks, "DEVELOPMENT_BUILD"]));
                    }
                }
            }
        }

        /// <summary>Uses the language mode requested in Assets/csc.rsp.</summary>
        /// <param name="symbols">The active preprocessor symbols.</param>
        /// <returns>Syntax-only parser options for one configuration.</returns>
        private static CSharpParseOptions Options(string[] symbols)
        {
            return new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: symbols);
        }
    }
}
