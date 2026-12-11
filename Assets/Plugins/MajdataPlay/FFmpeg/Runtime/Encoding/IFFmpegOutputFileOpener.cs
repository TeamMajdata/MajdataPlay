#nullable enable
using System;
using System.IO;

namespace MajdataPlay.FFmpeg
{
    /// <summary>Creates the local output files that <see cref="FFmpegVideoEncoder"/> and <see cref="FFmpegCameraCapturer"/> record into.</summary>
    /// <remarks>
    /// The plugin never opens an output file by itself: a host decides how files are created, for example through its own storage
    /// layer, and installs the opener as <see cref="FFmpegOutputFiles.Opener"/> or passes it to
    /// <see cref="FFmpegVideoEncoder.Open(string, IFFmpegOutputFileOpener, System.Threading.CancellationToken)"/>. The encoder calls
    /// the opener on its own thread, which is the camera capturer's background worker, so an implementation must be thread safe.
    /// </remarks>
    public interface IFFmpegOutputFileOpener
    {
        /// <summary>Creates a new file and opens it for writing; an existing file must never be overwritten.</summary>
        /// <param name="path">The full local path of the file to create; its extension already selected the container.</param>
        /// <returns>
        /// A writable, seekable stream positioned at the start of the empty file. The encoder takes ownership of it and disposes it
        /// when the encoder is disposed, including after a failed open.
        /// </returns>
        /// <exception cref="IOException">The file already exists or cannot be created.</exception>
        /// <exception cref="UnauthorizedAccessException">Creating the file is not permitted.</exception>
        Stream OpenWrite(string path);
    }
}
