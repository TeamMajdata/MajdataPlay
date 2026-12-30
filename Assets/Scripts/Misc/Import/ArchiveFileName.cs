using System;
using System.IO;

#nullable enable
namespace MajdataPlay.Import
{
    /// <summary>Derives safe local archive names from names reported by other apps.</summary>
    internal static class ArchiveFileName
    {
        /// <summary>The archive name used when the reported name has no usable part.</summary>
        private const string FallbackName = "Import";

        /// <summary>Converts a reported display name into a single file name with a supported archive extension.</summary>
        /// <param name="displayName">The name reported by the source app, or null when it reported none.</param>
        /// <returns>A file name without path separators that ends with <c>.zip</c> or <c>.adx</c>.</returns>
        public static string FromDisplayName(string? displayName)
        {
            var name = (displayName ?? string.Empty).Replace("\0", string.Empty);
            name = name.Substring(name.LastIndexOfAny(new[] { '/', '\\' }) + 1).Trim();
            var extension = Path.GetExtension(name);
            var isArchive = string.Equals(extension, ".zip", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".adx", StringComparison.OrdinalIgnoreCase);
            if (!isArchive)
            {
                // The source app declared a ZIP file, so a missing extension must not reject it.
                extension = ".zip";
            }
            var stem = isArchive ? Path.GetFileNameWithoutExtension(name) : name;
            // The stem becomes the chart directory name, which must not be empty or a traversal segment.
            stem = stem.Trim().TrimEnd('.');
            if (stem.Length == 0)
            {
                stem = FallbackName;
            }
            return stem + extension;
        }
    }
}
