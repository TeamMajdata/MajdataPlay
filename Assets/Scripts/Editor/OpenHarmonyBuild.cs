#if UNITY_OPENHARMONY // Only the Tuanjie editor with OpenHarmony as the active build target defines this
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.OpenHarmony;
using UnityEngine;
using UnityEngine.Rendering;

#nullable enable
namespace MajdataPlay.Editor
{
    /// <summary>
    /// Builds the OpenHarmony player from the command line:
    /// <c>-buildTarget OpenHarmony -executeMethod MajdataPlay.Editor.OpenHarmonyBuild.Build</c>.
    /// Run it in a project copy made by <c>Tools/Tuanjie/prepare_project.py</c>, whose README lists the arguments.
    /// </summary>
    public static class OpenHarmonyBuild
    {
        private const int ExitSucceeded = 0;
        private const int ExitException = 100;
        private const int ExitFailed = 101;
        private const int ExitCancelled = 102;
        private const int ExitUnknown = 103;
        private const int ExitInvalidArgument = 110;

        private const string DefaultPackagePath = "Builds/OpenHarmony/MajdataPlay.hap";
        private const string DefaultProjectPath = "Builds/OpenHarmony/Project";
        private const string DefaultGraphicsApis = "vulkan,gles3";
        private const string DefaultCompatibleSdkVersion = "5.0.1(13)";

        /// <summary>Gets whether the editor runs on Windows, where DevEco Studio has another directory layout.</summary>
        private static bool IsWindows => Application.platform == RuntimePlatform.WindowsEditor;

        /// <summary>Builds the player and exits the editor with a non-zero code on failure.</summary>
        public static void Build()
        {
            var exitCode = ExitException;
            try
            {
                var arguments = ParseArguments(Environment.GetCommandLineArgs());
                exitCode = Build(arguments);
            }
            catch (ArgumentException e)
            {
                Debug.LogError($"[{nameof(OpenHarmonyBuild)}]{e.Message}");
                exitCode = ExitInvalidArgument;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>Applies the settings and builds the enabled scenes.</summary>
        /// <param name="arguments">The parsed command line.</param>
        /// <returns>The exit code of the editor.</returns>
        /// <exception cref="ArgumentException">An argument has an invalid value.</exception>
        private static int Build(IReadOnlyDictionary<string, string> arguments)
        {
            var exportsProject = arguments.ContainsKey("exportProject");
            var isDevelopment = arguments.ContainsKey("development");
            var defaultOutputPath = exportsProject ? DefaultProjectPath : DefaultPackagePath;
            var outputPath = Path.GetFullPath(GetValue(arguments, "outputPath", "OHOS_OUTPUT_PATH") ?? defaultOutputPath);
            if (!exportsProject && Path.GetExtension(outputPath) != ".hap")
            {
                throw new ArgumentException($"-outputPath must end in .hap unless -exportProject is given: {outputPath}");
            }

            ConfigureTools(arguments);
            ConfigurePlayer(arguments);
            ConfigureSigning();

            EditorUserBuildSettings.exportAsOpenHarmonyProject = exportsProject;
            var options = BuildOptions.None;
            if (isDevelopment)
            {
                options |= BuildOptions.Development;
                EditorUserBuildSettings.openHarmonyBuildType = OpenHarmonyBuildType.Development;
            }
            else
            {
                EditorUserBuildSettings.openHarmonyBuildType = OpenHarmonyBuildType.Release;
            }

            var outputDirectory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }
            var buildPlayerOptions = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                target = BuildTarget.OpenHarmony,
                targetGroup = BuildTargetGroup.OpenHarmony,
                locationPathName = outputPath,
                options = options
            };
            var summary = BuildPipeline.BuildPlayer(buildPlayerOptions).summary;
            Debug.Log($"[{nameof(OpenHarmonyBuild)}]{summary.result} after {summary.totalTime}: {summary.totalErrors} errors, {summary.totalWarnings} warnings, {summary.totalSize} bytes, {outputPath}");
            return summary.result switch
            {
                BuildResult.Succeeded => ExitSucceeded,
                BuildResult.Failed => ExitFailed,
                BuildResult.Cancelled => ExitCancelled,
                _ => ExitUnknown
            };
        }

        /// <summary>Points the editor to the OpenHarmony SDK, JDK and Node.js.</summary>
        /// <param name="arguments">The parsed command line.</param>
        /// <remarks>
        /// Tools that are neither given nor found inside DevEco Studio keep the value of the editor preferences.
        /// The setters of the editor validate the directories.
        /// </remarks>
        private static void ConfigureTools(IReadOnlyDictionary<string, string> arguments)
        {
            var devEcoContents = FindDevEcoContents(GetValue(arguments, "devEcoPath", "DEVECO_HOME"));
            var sdkPath = GetToolPath(GetValue(arguments, "sdkPath", "OHOS_SDK"), devEcoContents, "sdk/default/openharmony");
            var jdkPath = GetToolPath(GetValue(arguments, "jdkPath", "OHOS_JDK"), devEcoContents, IsWindows ? "jbr" : "jbr/Contents/Home");
            var nodePath = GetToolPath(GetValue(arguments, "nodePath", "OHOS_NODE"), devEcoContents, "tools/node");
            if (sdkPath is not null)
            {
                OpenHarmonyExternalToolsSettings.sdkRootPath = LinkSdkByVersion(sdkPath);
            }
            if (jdkPath is not null)
            {
                OpenHarmonyExternalToolsSettings.jdkRootPath = jdkPath;
            }
            if (nodePath is not null)
            {
                OpenHarmonyExternalToolsSettings.nodejsRootPath = nodePath;
            }
            Debug.Log($"[{nameof(OpenHarmonyBuild)}]SDK: {OpenHarmonyExternalToolsSettings.sdkRootPath}, JDK: {OpenHarmonyExternalToolsSettings.jdkRootPath}, Node.js: {OpenHarmonyExternalToolsSettings.nodejsRootPath}");
        }

        /// <summary>Links the SDK into a writable directory under the name of its version.</summary>
        /// <param name="sdkPath">The directory that contains <c>native</c> and <c>toolchains</c>.</param>
        /// <returns>The link, or <paramref name="sdkPath"/> when its name already is the version.</returns>
        /// <remarks>
        /// The engine gives hvigor the parent directory as <c>sdk.dir</c>. For an OpenHarmony package hvigor searches
        /// <c>sdk.dir/VERSION</c> there and requires write access, and DevEco Studio offers neither.
        /// </remarks>
        /// <exception cref="ArgumentException">The directory is not an OpenHarmony SDK.</exception>
        /// <exception cref="IOException">The link could not be created.</exception>
        private static string LinkSdkByVersion(string sdkPath)
        {
            var description = Path.Combine(sdkPath, "native/oh-uni-package.json");
            if (!File.Exists(description))
            {
                throw new ArgumentException($"{sdkPath} is not an OpenHarmony SDK: native/oh-uni-package.json is missing");
            }

            var match = Regex.Match(File.ReadAllText(description), "\"platformVersion\"\\s*:\\s*\"([0-9.]+)\"");
            if (!match.Success)
            {
                throw new ArgumentException($"{description} has no platformVersion");
            }

            var version = match.Groups[1].Value;
            var source = Path.GetFullPath(sdkPath).TrimEnd('/', '\\');
            if (Path.GetFileName(source) == version)
            {
                return source;
            }

            var directory = Path.GetFullPath("Library/OpenHarmonySdk");
            var link = Path.Combine(directory, version);
            Directory.CreateDirectory(directory);
            CreateDirectoryLink(source, link);
            return link;
        }

        /// <summary>Creates or replaces a link to a directory.</summary>
        /// <param name="source">The existing directory.</param>
        /// <param name="link">The path of the link.</param>
        /// <exception cref="IOException">The link could not be created.</exception>
        private static void CreateDirectoryLink(string source, string link)
        {
            var program = "/bin/ln";
            var programArguments = $"-sfn \"{source}\" \"{link}\"";
            if (IsWindows)
            {
                // Unlike a symbolic link, a junction needs no administrator rights. Without /s, rmdir removes only the link.
                program = "cmd.exe";
                programArguments = $"/d /s /c \"(if exist \"{link}\" rmdir \"{link}\") & mklink /J \"{link}\" \"{source}\"\"";
            }

            var startInfo = new System.Diagnostics.ProcessStartInfo(program, programArguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = System.Diagnostics.Process.Start(startInfo);
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new IOException($"Could not link {source} to {link}");
            }
        }

        /// <summary>Finds the contents of DevEco Studio.</summary>
        /// <param name="devEcoPath">The application given by the caller, or null to search the usual directories.</param>
        /// <returns>The directory that contains <c>sdk</c>, <c>jbr</c> and <c>tools</c>, or null when it is not installed.</returns>
        /// <exception cref="ArgumentException">The given application does not exist.</exception>
        private static string? FindDevEcoContents(string? devEcoPath)
        {
            if (devEcoPath is not null)
            {
                var contents = IsWindows ? devEcoPath : Path.Combine(devEcoPath, "Contents");
                if (!Directory.Exists(contents))
                {
                    throw new ArgumentException($"DevEco Studio was not found at {devEcoPath}");
                }
                return contents;
            }

            if (IsWindows)
            {
                var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                var installation = Path.Combine(programs, "Huawei", "DevEco Studio");
                return Directory.Exists(installation) ? installation : null;
            }

            const string applicationContents = "Applications/DevEco-Studio.app/Contents";
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var candidates = new[] { "/" + applicationContents, Path.Combine(home, applicationContents) };
            return candidates.FirstOrDefault(Directory.Exists);
        }

        /// <summary>Selects an explicit tool directory or the one inside DevEco Studio.</summary>
        /// <param name="explicitPath">The directory given by the caller, or null.</param>
        /// <param name="devEcoContents">The contents of DevEco Studio, or null.</param>
        /// <param name="relativePath">The tool directory relative to the contents of DevEco Studio.</param>
        /// <returns>The tool directory, or null when neither exists.</returns>
        private static string? GetToolPath(string? explicitPath, string? devEcoContents, string relativePath)
        {
            if (explicitPath is not null)
            {
                return explicitPath;
            }
            if (devEcoContents is null)
            {
                return null;
            }

            var path = Path.GetFullPath(Path.Combine(devEcoContents, relativePath));
            return Directory.Exists(path) ? path : null;
        }

        /// <summary>Applies the player settings that the Unity 6 project cannot store.</summary>
        /// <param name="arguments">The parsed command line.</param>
        /// <exception cref="ArgumentException">An argument has an invalid value.</exception>
        private static void ConfigurePlayer(IReadOnlyDictionary<string, string> arguments)
        {
            if (GetValue(arguments, "buildVersion", "OHOS_BUILD_VERSION") is string buildVersion)
            {
                PlayerSettings.bundleVersion = buildVersion;
            }
            // The Android number is the one that releases increase.
            PlayerSettings.OpenHarmony.bundleVersionCode = PlayerSettings.Android.bundleVersionCode;
            if (GetValue(arguments, "versionCode", "OHOS_VERSION_CODE") is string versionCode)
            {
                if (!int.TryParse(versionCode, out var parsedVersionCode) || parsedVersionCode <= 0)
                {
                    throw new ArgumentException($"-versionCode must be a positive integer: {versionCode}");
                }
                PlayerSettings.OpenHarmony.bundleVersionCode = parsedVersionCode;
            }

            PlayerSettings.SetScriptingBackend(NamedBuildTarget.OpenHarmony, ScriptingImplementation.IL2CPP);
            // The SkiaSharp and SQLite libraries exist for ARM64 only.
            PlayerSettings.OpenHarmony.targetArchitectures = OpenHarmonyArchitecture.ARM64;
            PlayerSettings.OpenHarmony.compatibleSdkVersion =
                GetValue(arguments, "compatibleSdkVersion", "OHOS_COMPATIBLE_SDK_VERSION") ?? DefaultCompatibleSdkVersion;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.OpenHarmony, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.OpenHarmony,
                ParseGraphicsApis(GetValue(arguments, "graphicsApi", "OHOS_GRAPHICS_API") ?? DefaultGraphicsApis));

            PlayerSettings.OpenHarmony.deviceTypes = OpenHarmonyDeviceTypes.Phone | OpenHarmonyDeviceTypes.Tablet | OpenHarmonyDeviceTypes.TwoInOne;
            // The engine replaces the window size of module.json5 with these values.
            PlayerSettings.OpenHarmony.defaultWindowWidth = 1080;
            PlayerSettings.OpenHarmony.defaultWindowHeight = 1920;
            PlayerSettings.OpenHarmony.autoRotationBehavior = OpenHarmonyAutoRotationBehavior.Sensor;
            PlayerSettings.OpenHarmony.startInFullscreen = true;
            PlayerSettings.OpenHarmony.openHarmonyEnableLowLatencyAudio = true;
            PlayerSettings.OpenHarmony.forceInternetPermission = true;
            // This requests the media permissions, which only approved applications may use.
            PlayerSettings.OpenHarmony.forceSDCardPermission = false;
        }

        /// <summary>Selects the signing files, or the engine's development signature when no keystore is given.</summary>
        /// <remarks>The values come from the environment only, because the editor logs its command line.</remarks>
        /// <exception cref="ArgumentException">A keystore is given without its other values.</exception>
        private static void ConfigureSigning()
        {
            var keystorePath = GetEnvironmentValue("OHOS_KEYSTORE");
            PlayerSettings.OpenHarmony.useCustomKeystore = keystorePath is not null;
            if (keystorePath is null)
            {
                Debug.LogWarning($"[{nameof(OpenHarmonyBuild)}]OHOS_KEYSTORE is not set, using the development signature of the engine. Devices may refuse to install the package.");
                return;
            }

            PlayerSettings.OpenHarmony.keystoreName = keystorePath;
            PlayerSettings.OpenHarmony.keystorePass = GetRequiredEnvironmentValue("OHOS_KEYSTORE_PASSWORD");
            PlayerSettings.OpenHarmony.keyaliasName = GetRequiredEnvironmentValue("OHOS_KEY_ALIAS");
            PlayerSettings.OpenHarmony.keyaliasPass = GetRequiredEnvironmentValue("OHOS_KEY_PASSWORD");
            PlayerSettings.OpenHarmony.openHarmonyProfile = GetRequiredEnvironmentValue("OHOS_PROFILE");
            PlayerSettings.OpenHarmony.openHarmonyCertificate = GetRequiredEnvironmentValue("OHOS_CERTIFICATE");
        }

        /// <summary>Parses a comma-separated list of graphics APIs in order of preference.</summary>
        /// <param name="value">The list, such as <c>vulkan,gles3</c>.</param>
        /// <returns>The graphics APIs.</returns>
        /// <exception cref="ArgumentException">The list names an unsupported graphics API.</exception>
        private static GraphicsDeviceType[] ParseGraphicsApis(string value)
        {
            return value.Split(',').Select(name => name.Trim().ToLowerInvariant() switch
            {
                "gles3" => GraphicsDeviceType.OpenGLES3,
                "vulkan" => GraphicsDeviceType.Vulkan,
                _ => throw new ArgumentException($"-graphicsApi accepts gles3 and vulkan, not {name}")
            }).Distinct().ToArray();
        }

        /// <summary>Collects the <c>-name value</c> and <c>-flag</c> arguments of the editor.</summary>
        /// <param name="commandLine">The command line.</param>
        /// <returns>The values by name; flags have an empty value.</returns>
        private static Dictionary<string, string> ParseArguments(IReadOnlyList<string> commandLine)
        {
            var arguments = new Dictionary<string, string>();
            for (var i = 0; i < commandLine.Count; i++)
            {
                if (!Regex.IsMatch(commandLine[i], "^-[A-Za-z]"))
                {
                    continue;
                }
                var hasValue = i + 1 < commandLine.Count && !commandLine[i + 1].StartsWith("-", StringComparison.Ordinal);
                arguments[commandLine[i].Substring(1)] = hasValue ? commandLine[i + 1] : string.Empty;
            }
            return arguments;
        }

        /// <summary>Reads a setting from the command line or the environment.</summary>
        /// <param name="arguments">The parsed command line.</param>
        /// <param name="argument">The argument name, which takes precedence.</param>
        /// <param name="variable">The environment variable name.</param>
        /// <returns>The value, or null when it is not given.</returns>
        /// <exception cref="ArgumentException">The argument has no value.</exception>
        private static string? GetValue(IReadOnlyDictionary<string, string> arguments, string argument, string variable)
        {
            if (!arguments.TryGetValue(argument, out var value))
            {
                return GetEnvironmentValue(variable);
            }
            if (string.IsNullOrEmpty(value))
            {
                throw new ArgumentException($"-{argument} needs a value");
            }
            return value;
        }

        /// <summary>Reads an environment variable.</summary>
        /// <param name="variable">The variable name.</param>
        /// <returns>The value, or null when the variable is missing or empty.</returns>
        private static string? GetEnvironmentValue(string variable)
        {
            var value = Environment.GetEnvironmentVariable(variable);
            return string.IsNullOrEmpty(value) ? null : value;
        }

        /// <summary>Reads an environment variable that must be set.</summary>
        /// <param name="variable">The variable name.</param>
        /// <returns>The value.</returns>
        /// <exception cref="ArgumentException">The variable is missing or empty.</exception>
        private static string GetRequiredEnvironmentValue(string variable)
        {
            return GetEnvironmentValue(variable) ?? throw new ArgumentException($"{variable} must be set when OHOS_KEYSTORE is set");
        }
    }
}
#endif
