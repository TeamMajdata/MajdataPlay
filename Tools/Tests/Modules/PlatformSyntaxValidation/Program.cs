#nullable enable
using MajdataPlay.IO.Storage;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System;
using System.Diagnostics;
using System.Linq;

namespace MajdataPlay.Tests.PlatformSyntaxValidation
{
    /// <summary>Parses tracked Unity C# sources without compiling or resolving Unity references.</summary>
    internal static class Program
    {
        /// <summary>Checks platform branches and reports source locations for syntax errors.</summary>
        /// <returns>Zero on success or one for an invalid checkout or syntax error.</returns>
        public static int Main()
        {
            var files = GetSourceFiles();
            var profiles = PlatformProfiles.Create().ToArray();
            var symbols = profiles.SelectMany(profile => profile.Options.PreprocessorSymbolNames).Distinct().ToArray();
            var errors = 0;
            var parses = 0;
            foreach (var path in files)
            {
                var source = FileSystem.File.Open(path).ReadAllText();
                // Identical values for every symbol mentioned in this file select the same branches.
                var used = symbols.Where(symbol => source.Contains(symbol, StringComparison.Ordinal)).ToHashSet();
                var groups = profiles.GroupBy(profile => string.Join(" ", profile.Options.PreprocessorSymbolNames.Where(used.Contains)));
                foreach (var group in groups)
                {
                    var tree = CSharpSyntaxTree.ParseText(source, group.First().Options, path);
                    parses++;
                    foreach (var diagnostic in tree.GetDiagnostics())
                    {
                        if (diagnostic.Severity != DiagnosticSeverity.Error)
                        {
                            continue;
                        }
                        var targets = group.Count() == profiles.Length ? "all platforms" : string.Join(", ", group.Select(p => p.Name));
                        Console.Error.WriteLine($"{diagnostic} [{targets}]");
                        errors++;
                    }
                }
            }
            Console.WriteLine($"Checked {files.Length} C# files across {profiles.Length} configurations ({parses} parses, {errors} errors).");
            return errors == 0 ? 0 : 1;
        }

        /// <summary>Uses the Git index to exclude submodule contents and include every tracked script in a sparse checkout.</summary>
        /// <returns>Repository-relative C# paths, including editor code and Unity tests.</returns>
        /// <exception cref="InvalidOperationException">The Git command failed or returned no sources.</exception>
        private static string[] GetSourceFiles()
        {
            var start = new ProcessStartInfo("git", "ls-files -z -- Assets/*.cs")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false
            };
            using var git = Process.Start(start) ?? throw new InvalidOperationException("Could not start Git.");
            var files = git.StandardOutput.ReadToEnd().Split('\0', StringSplitOptions.RemoveEmptyEntries);
            git.WaitForExit();
            if (git.ExitCode != 0 || files.Length == 0)
            {
                throw new InvalidOperationException("Run the syntax check from the repository root with Git installed.");
            }
            return files;
        }
    }
}
