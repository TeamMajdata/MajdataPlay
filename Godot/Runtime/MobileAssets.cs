#nullable enable
using Godot;
using MajdataPlay.IO.Storage;
using MajdataPlay.ResourceUpdate;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using FileSystem = MajdataPlay.IO.Storage.FileSystem;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Materializes the mobile resource pack for the original path-based media loaders.</summary>
    internal static class MobileAssets
    {
        /// <summary>Archive of allowlisted resources placed in the PCK by the mobile exporter.</summary>
        private const string ArchivePath = "res://Majdata.mobile";

        /// <summary>Installs missing or updated source resources in the app's private cache.</summary>
        /// <param name="storage">The application data directory outside the read-only resource pack.</param>
        /// <returns>The native path of the source asset root.</returns>
        /// <exception cref="InvalidOperationException">The mobile archive cannot be read or has invalid names.</exception>
        /// <exception cref="InvalidDataException">A bundled entry is invalid or truncated.</exception>
        /// <exception cref="IOException">The application cannot write to its private cache.</exception>
        internal static string Install(string storage)
        {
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
            var root = FileSystem.Directory.Create(storage + "/Cache/Mobile");
            var installedFiles = 0;
            foreach (var (name, expected) in hashes)
            {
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
            return root.Location + "/Assets";
        }
    }
}
