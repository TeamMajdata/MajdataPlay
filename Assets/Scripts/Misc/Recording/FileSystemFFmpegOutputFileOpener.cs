#if !UNITY_OPENHARMONY || UNITY_EDITOR
#nullable enable
using MajdataPlay.FFmpeg;
using MajdataPlay.IO.Storage;
using System;
using System.IO;
using UnityEngine;

namespace MajdataPlay.Recording
{
    /// <summary>Creates the FFmpeg plugin's output files through <see cref="FileSystem"/>.</summary>
    /// <remarks>
    /// The FFmpeg plugin does not open files itself; its path-based recording APIs create their output through
    /// <see cref="FFmpegOutputFiles.Opener"/>. <see cref="Install"/> sets this opener there before any scene or FFmpeg component
    /// runs, and again after every Editor domain reload, so that recordings are written through the game's storage layer. The
    /// opener is thread safe, because <see cref="FileSystem"/> is.
    /// </remarks>
    internal sealed class FileSystemFFmpegOutputFileOpener : IFFmpegOutputFileOpener
    {
        /// <summary>Gets the opener that <see cref="Install"/> sets.</summary>
        internal static FileSystemFFmpegOutputFileOpener Instance { get; } = new();

        /// <summary>Makes <see cref="Instance"/> the output file opener of the FFmpeg plugin.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        internal static void Install()
        {
            FFmpegOutputFiles.Opener = Instance;
        }

        /// <summary>Creates a new file with <see cref="FileSystem.File.OpenWrite"/>, which never overwrites an existing file.</summary>
        /// <param name="path">The full local path of the file to create.</param>
        /// <returns>The caller-owned writable stream of the new file.</returns>
        /// <exception cref="ArgumentException">The path is invalid.</exception>
        /// <exception cref="NotSupportedException">The storage backend cannot create the file.</exception>
        /// <exception cref="IOException">The file already exists or cannot be created.</exception>
        /// <exception cref="UnauthorizedAccessException">Creating the file is not permitted.</exception>
        public Stream OpenWrite(string path)
        {
            return FileSystem.File.OpenWrite(path);
        }
    }
}
#endif
