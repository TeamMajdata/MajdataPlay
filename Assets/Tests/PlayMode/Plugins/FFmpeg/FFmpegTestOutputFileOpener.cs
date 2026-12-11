using System.IO;
using MajdataPlay.FFmpeg;

#nullable enable
namespace MajdataPlay.Tests.Plugins.FFmpeg
{
    /// <summary>Creates the output files of the FFmpeg plugin's path-based recording APIs directly with <see cref="FileStream"/>.</summary>
    /// <remarks>
    /// The plugin installs no opener of its own and a host's opener is not available to the plugin's tests, so the tests install
    /// this one through <see cref="FFmpegTestHost"/>. Like every opener it never overwrites an existing file. It is thread safe.
    /// </remarks>
    public sealed class FFmpegTestOutputFileOpener : IFFmpegOutputFileOpener
    {
        /// <summary>Creates a new file and opens it for writing.</summary>
        /// <param name="path">The full local path of the file to create.</param>
        /// <returns>A writable, seekable stream positioned at the start of the empty file.</returns>
        /// <exception cref="IOException">The file already exists or cannot be created.</exception>
        /// <exception cref="System.UnauthorizedAccessException">Creating the file is not permitted.</exception>
        public Stream OpenWrite(string path)
        {
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        }
    }
}
