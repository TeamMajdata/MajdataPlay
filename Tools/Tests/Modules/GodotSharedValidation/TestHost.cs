#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.Recording;
using NUnit.Framework.Api;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using System;
using System.Collections.Generic;
using System.Runtime.Loader;
using System.Threading;
using FileSystem = MajdataPlay.IO.Storage.FileSystem;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Executes original managed tests against the development player inside a real Godot runtime.</summary>
    public sealed partial class TestHost : RefCounted
    {
        /// <summary>Registers the source loggers and runs NUnit on the engine thread.</summary>
        /// <returns>Zero only when the runner completed and all selected tests passed.</returns>
        public int Run()
        {
            var original = SynchronizationContext.Current;
            var session = new GodotPlayer.PlayerSession();
            var previous = GodotPlayer.PlayerSession.Instance;
            try
            {
                var assets = UnityEngine.Application.dataPath;
                GodotPlayer.CurlLibrary.Initialize(assets);
                GodotPlayer.TrackDecoder.Initialize(assets + "/Plugins/Un4seen.Bass");
                PrivateMember.SetStaticProperty(typeof(GodotPlayer.PlayerSession), nameof(GodotPlayer.PlayerSession.Instance), session);
                Threading.TaskTracker.ReadActiveScene = GodotPlayer.PlayerSession.GetScenePath;
                Threading.TaskTracker.InitializeRuntime();
                MajDebug.Init();
                using var client = MajEnv.SharedHttpClient;
                using var sessions = MajEnv.Online;
                SQLitePCL.Batteries_V2.Init();
                MajDebugFFmpegLogSink.Install();
                MajDebugSimaiLogger.Install();
                FileSystemFFmpegOutputFileOpener.Install();
                var resources = assets + "/Resources";
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.ResourcesDirectory), FileSystem.Directory.Open(resources));
                var settings = new Dictionary<string, object>
                {
                    [NUnit.FrameworkPackageSettings.NumberOfTestWorkers] = 0,
                    [NUnit.FrameworkPackageSettings.RunOnMainThread] = true
                };
                // Standalone Task tests cannot queue continuations onto the scene loop currently running this call.
                SynchronizationContext.SetSynchronizationContext(null);
                var runner = new NUnitTestAssemblyRunner(new DefaultTestAssemblyBuilder());
                // Godot loads its C# assembly from a stream, so Assembly.Location is empty.
                var assembly = typeof(TestHost).Assembly;
                using var scope = AssemblyLoadContext.EnterContextualReflection(assembly);
                runner.Load(assembly.GetName().Name!, settings);
                var filter = TestFilter.Empty;
                var arguments = OS.GetCmdlineUserArgs();
                if (arguments is ["--namespace", var scopeName])
                {
                    var value = System.Security.SecurityElement.Escape(scopeName);
                    filter = TestFilter.FromXml($"<filter><namespace>{value}</namespace></filter>");
                }
                var result = runner.Run(TestListener.NULL, filter);
                var directory = FileSystem.Directory.Create(ProjectSettings.GlobalizePath("res://.godot/validation"));
                var filename = filter == TestFilter.Empty ? "results.xml" : "selected.xml";
                var report = directory.FindFile(filename) ?? directory.CreateFile(filename);
                report.WriteAllText(result.ToXml(true).OuterXml);
                GD.Print($"Shared tests passed {result.PassCount}, failed {result.FailCount}, skipped {result.SkipCount}, inconclusive {result.InconclusiveCount}");
                if (result.PassCount == 0 || result.ResultState.Status != TestStatus.Passed)
                {
                    return 1;
                }
                GD.Print("GODOT_SHARED_VALIDATION_PASSED");
                return 0;
            }
            catch (Exception error)
            {
                GD.PushError(error.ToString());
                return 1;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(original);
                PrivateMember.SetStaticProperty(typeof(GodotPlayer.PlayerSession), nameof(GodotPlayer.PlayerSession.Instance), previous);
                session.Free();
                MajDebug.Shutdown();
            }
        }
    }
}
