#nullable enable
using Godot;
using MajdataPlay.IO.Storage;
using MajdataPlay.ResourceUpdate;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FileSystem = MajdataPlay.IO.Storage.FileSystem;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Materializes the mobile resource pack for the original path-based media loaders.</summary>
    internal static class MobileAssets
    {
        /// <summary>Archive of allowlisted resources placed in the PCK by the mobile exporter.</summary>
        private const string ArchivePath = "res://Majdata.mobile";

        /// <summary>The directory below the application data root that holds the installed pack.</summary>
        private const string CachePath = "/Cache/Mobile";

        /// <summary>Gets the asset root that <see cref="InstallAsync"/> fills.</summary>
        /// <param name="storage">The application data directory outside the read-only resource pack.</param>
        /// <returns>The native path of the source asset root, which may not exist yet.</returns>
        internal static string GetAssetsPath(string storage)
        {
            return FileSystem.Directory.Open(storage + CachePath).Location + "/Assets";
        }

        /// <summary>Verifies and repairs the installed pack on the thread pool while the loading screen keeps rendering.</summary>
        /// <param name="storage">The application data directory outside the read-only resource pack.</param>
        /// <param name="progress">Receives the number of verified files on a worker thread.</param>
        /// <param name="token">Cancels the check between files.</param>
        /// <returns>An operation that completes once every packaged file is intact.</returns>
        /// <exception cref="InvalidOperationException">The mobile archive cannot be read or has invalid names.</exception>
        /// <exception cref="InvalidDataException">A bundled entry is invalid or truncated.</exception>
        /// <exception cref="IOException">The application cannot write to its private cache.</exception>
        /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
        internal static Task InstallAsync(string storage, IProgress<ProgressReport> progress, CancellationToken token)
        {
            return Task.Run(() => Install(storage, progress, token), token);
        }

        /// <summary>Installs missing or updated source resources in the app's private cache.</summary>
        /// <param name="storage">The application data directory outside the read-only resource pack.</param>
        /// <param name="progress">Receives the number of verified files.</param>
        /// <param name="token">Cancels the check between files.</param>
        /// <exception cref="InvalidOperationException">The mobile archive cannot be read or has invalid names.</exception>
        /// <exception cref="InvalidDataException">A bundled entry is invalid or truncated.</exception>
        /// <exception cref="IOException">The application cannot write to its private cache.</exception>
        /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
        private static void Install(string storage, IProgress<ProgressReport> progress, CancellationToken token)
        {
            progress.Report(new ProgressReport(MobileResourceChecker.CheckingMessage));
            // APK entries are deflated by the Android exporter. Seeking the nested
            // ZIP via ZipReader would inflate the whole pack again for each asset.
            using var bytes = new MemoryStream(Godot.FileAccess.GetFileAsBytes(ArchivePath), writable: false);
            using var archive = new ZipArchive(bytes, ZipArchiveMode.Read);
            var entries = archive.Entries.ToDictionary(entry => entry.FullName, StringComparer.Ordinal);
            using var index = new ArchiveDirectoryReader(archive, entries, string.Empty, ArchivePath);
            using var reader = new PackagedResourceReader(index);
            if (!ResourceManifestLoader.TryReadPackagedHashes(reader, out var hashes))
            {
                throw new InvalidDataException("Invalid mobile resource manifest.");
            }
            var version = index.ReadAllBytes("version");
            if (version.Length != 64)
            {
                throw new InvalidDataException("Invalid mobile resource version.");
            }
            var root = FileSystem.Directory.Create(storage + CachePath);
            var installedFiles = 0;
            var checkedFiles = 0;
            foreach (var (name, expected) in hashes)
            {
                token.ThrowIfCancellationRequested();
                progress.Report(new ProgressReport(MobileResourceChecker.CheckingMessage, ++checkedFiles, hashes.Count));
                if (!name.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Unexpected path in the mobile resource pack.");
                }
                var existing = root.FindFileAt(name);
                if (existing != null && ResourceFiles.TryComputeSha256(existing, out var actual) &&
                    string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!ResourceFiles.TryReadVerified(name, expected, "Mobile install", out var data, reader))
                {
                    throw new InvalidDataException($"Invalid mobile resource {name}.");
                }
                ResourceFiles.WriteAllBytesAtomically(root, name, data);
                installedFiles++;
            }
            var marker = root.FindFile("version");
            if (marker == null || marker.ReadAllText() != Encoding.ASCII.GetString(version))
            {
                ResourceFiles.WriteAllBytesAtomically(root, "version", version);
            }
            GD.Print($"[MobileAssets] Installed {installedFiles} resources.");
        }
    }
}
