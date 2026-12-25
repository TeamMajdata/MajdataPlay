using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using MajAudioValidation.Checks;
using MajAudioValidation.Support;
using MajdataPlay;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.OpenHarmony;

namespace MajAudioValidation
{
    /// <summary>Runs the game's OpenHarmony audio classes against the MajAudio library of this computer, without a device.</summary>
    internal static class Program
    {
        /// <summary>The file names of the library on Linux and macOS.</summary>
        private static readonly string[] s_libraryNames = { "libMajAudio.so", "libMajAudio.dylib" };

        /// <summary>Every check by its name.</summary>
        private static readonly (string Name, Action Run)[] s_checks =
        {
            ("structure sizes", InterfaceChecks.StructureSizes),
            ("invalid data", InterfaceChecks.InvalidData),
            ("status and log", InterfaceChecks.StatusAndLog),
            ("no allocation per frame", InterfaceChecks.NoAllocationPerFrame),
            ("sound effect", SampleChecks.SoundEffect),
            ("music", SampleChecks.Music),
            ("volume limits", SampleChecks.VolumeLimits),
            ("loop", SampleChecks.Loop),
            ("speed", SampleChecks.Speed),
            ("master volume and matrix", SampleChecks.MasterVolumeAndMatrix),
            ("heard position", SampleChecks.HeardPosition),
            ("heard position at the end", SampleChecks.HeardEnd),
            ("start position", SampleChecks.StartPosition),
            ("suspended output", SampleChecks.Suspended),
            ("full command queue", SampleChecks.FullQueue),
            ("loudness", TrackChecks.Loudness),
            ("decoded samples", TrackChecks.DecodedSamples),
            ("decoded lengths", TrackChecks.DecodedLengths),
            ("decode arguments", TrackChecks.DecodeArguments),
            ("answer track", AlignmentChecks.AnswerTrack),
            ("pre-roll alignment", AlignmentChecks.PreRoll),
            ("group start", AlignmentChecks.GroupStart),
            ("group stop", AlignmentChecks.GroupStop),
            ("recorder", RecorderChecks.Capture),
            ("recorder overflow", RecorderChecks.Overflow),
            ("recorder disposal", RecorderChecks.Disposal),
            ("http preview", DownloadChecks.Http),
            ("invalid download", DownloadChecks.InvalidBody),
            ("broken download", DownloadChecks.BrokenBeforeFormat),
            ("download ends early", DownloadChecks.BrokenAfterFormat),
            ("cancelled download", DownloadChecks.Cancelled),
            ("engine released during a download", DownloadChecks.EngineReleased),
            ("full feed", DownloadChecks.FullFeed),
            ("disposed download", DownloadChecks.DisposedWhileStalled),
            ("disposed sample", LifetimeChecks.DisposedSample),
            ("engine released first", LifetimeChecks.EngineReleasedFirst),
            ("disposal races", LifetimeChecks.DisposalRaces),
            ("download disposal races", LifetimeChecks.DownloadDisposalRaces),
            ("finalizers", LifetimeChecks.Finalizers),
        };

        /// <summary>Runs all checks, or those whose name contains one of the later arguments.</summary>
        /// <param name="arguments">The directory of the library, and optionally names.</param>
        /// <returns>Zero when every check passed.</returns>
        private static int Main(string[] arguments)
        {
            if (arguments.Length == 0)
            {
                Console.Error.WriteLine("Usage: MajAudioValidation LIBRARY_DIRECTORY [CHECK...]");
                return 2;
            }
            NativeLibrary.SetDllImportResolver(typeof(OHAudioNative).Assembly, (name, _, _) => Resolve(name, arguments[0]));

            var names = arguments.Skip(1).ToArray();
            var failures = 0;
            foreach (var (name, run) in s_checks)
            {
                if (names.Length == 0 || names.Any(name.Contains))
                {
                    failures += Run(name, run) ? 0 : 1;
                }
            }
            Console.WriteLine(failures == 0 ? "MAJAUDIO_VALIDATION_PASSED" : $"MAJAUDIO_VALIDATION_FAILED: {failures}");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>Loads the MajAudio library from the given directory instead of the system's search path.</summary>
        /// <param name="name">The requested library.</param>
        /// <param name="directory">The directory.</param>
        /// <returns>The library, or zero to search for any other one as usual.</returns>
        /// <exception cref="DllNotFoundException">The directory holds no MajAudio library.</exception>
        private static IntPtr Resolve(string name, string directory)
        {
            if (name != "MajAudio")
            {
                return IntPtr.Zero;
            }
            var path = s_libraryNames.Select(file => Path.GetFullPath(Path.Combine(directory, file))).FirstOrDefault(File.Exists);
            return NativeLibrary.Load(path ?? throw new DllNotFoundException($"There is no MajAudio library in {directory}."));
        }

        /// <summary>Runs one check from a clean state and prints its outcome.</summary>
        /// <param name="name">The name of the check.</param>
        /// <param name="run">The check.</param>
        /// <returns>True when it passed.</returns>
        private static bool Run(string name, Action run)
        {
            // The library keeps its messages until they are read, so those of the last check would count here.
            OHAudioLog.Drain();
            MajDebug.Clear();
            MajEnv.UserSettings.Volume.LoudnessNormalization = true;
            try
            {
                run();
                OHAudioLog.Drain();
                Expect.Equal(0, MajDebug.Count("Error "), "Logged errors");
                Console.WriteLine($"passed  {name}");
                return true;
            }
            catch (Exception exception)
            {
                Console.WriteLine($"FAILED  {name}: {(exception is CheckFailedException ? exception.Message : exception)}");
                foreach (var message in MajDebug.Messages.TakeLast(10))
                {
                    Console.WriteLine($"        {message}");
                }
                return false;
            }
        }
    }
}
