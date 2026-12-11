using System;
using System.IO;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Plugins.FFmpeg
{
    /// <summary>
    /// Creates a unique directory under Unity's temporary cache path for an FFmpeg plugin test and deletes it with its contents
    /// when disposed.
    /// </summary>
    /// <remarks>
    /// The plugin does not depend on a host storage layer, so its tests create their files with <c>System.IO</c>, as
    /// <see cref="FFmpegTestOutputFileOpener"/> does for the files that the recording APIs write.
    /// </remarks>
    public sealed class FFmpegTestDirectory : IDisposable
    {
        /// <summary>Creates a new, empty temporary directory.</summary>
        /// <exception cref="IOException">The directory could not be created.</exception>
        /// <exception cref="UnauthorizedAccessException">Creating the directory is not permitted.</exception>
        public FFmpegTestDirectory()
        {
            Location = Path.Combine(Application.temporaryCachePath, "MajdataPlay.Tests.FFmpeg", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Location);
        }

        /// <summary>Gets the full path of the temporary directory.</summary>
        public string Location { get; }

        /// <summary>Builds the full path of a file directly inside the directory without touching the filesystem.</summary>
        /// <param name="name">The file name.</param>
        /// <returns>The full path.</returns>
        public string PathOf(string name)
        {
            return Path.Combine(Location, name);
        }

        /// <summary>Creates a UTF-8 text file directly inside the directory.</summary>
        /// <param name="name">The file name.</param>
        /// <param name="text">The file contents.</param>
        /// <returns>The full path of the file.</returns>
        /// <exception cref="IOException">The file could not be written.</exception>
        public string WriteText(string name, string text)
        {
            var path = PathOf(name);
            File.WriteAllText(path, text);
            return path;
        }

        /// <summary>Creates a binary file directly inside the directory.</summary>
        /// <param name="name">The file name.</param>
        /// <param name="bytes">The file contents.</param>
        /// <returns>The full path of the file.</returns>
        /// <exception cref="IOException">The file could not be written.</exception>
        public string WriteBytes(string name, byte[] bytes)
        {
            var path = PathOf(name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        /// <summary>Gets whether a file exists directly inside the directory.</summary>
        /// <param name="name">The file name.</param>
        /// <returns>True when the file exists.</returns>
        public bool Contains(string name)
        {
            return File.Exists(PathOf(name));
        }

        /// <summary>Deletes the directory and everything in it, ignoring a directory that no longer exists.</summary>
        /// <exception cref="IOException">A file in the directory is still open.</exception>
        public void Dispose()
        {
            if (Directory.Exists(Location))
            {
                Directory.Delete(Location, true);
            }
        }
    }
}
