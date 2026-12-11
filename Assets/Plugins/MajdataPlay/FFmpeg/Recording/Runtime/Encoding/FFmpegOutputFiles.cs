#nullable enable
using System;
using System.Threading;
using UnityEngine;

namespace MajdataPlay.FFmpeg
{
    /// <summary>Holds the opener through which path-based recording APIs create their output files.</summary>
    /// <remarks>
    /// <see cref="FFmpegVideoEncoder.Open(string, System.Threading.CancellationToken)"/> and
    /// <see cref="FFmpegCameraCapturer.StartRecordingAsync"/> take a local path and create the file through <see cref="Opener"/>.
    /// No opener is installed by default, so those APIs fail with <see cref="InvalidOperationException"/> until the host installs
    /// one, for example from a <see cref="RuntimeInitializeOnLoadMethodAttribute"/> method with
    /// <see cref="RuntimeInitializeLoadType.SubsystemRegistration"/>; the plugin does not fall back to opening files itself.
    /// </remarks>
    public static class FFmpegOutputFiles
    {
        /// <summary>Stores the opener installed by the host, or null while none is installed.</summary>
        private static IFFmpegOutputFileOpener? s_opener;

        /// <summary>Gets or sets the opener that creates output files, or null while none is installed.</summary>
        /// <value>
        /// The installed opener. The value may be read and written from any thread. A camera recording uses the opener installed
        /// when it starts; an encoder reads it when it opens.
        /// </value>
        public static IFFmpegOutputFileOpener? Opener
        {
            get
            {
                return Volatile.Read(ref s_opener);
            }
            set
            {
                Volatile.Write(ref s_opener, value);
            }
        }

        /// <summary>Gets the installed opener for a path-based recording API.</summary>
        /// <returns>The installed <see cref="Opener"/>.</returns>
        /// <exception cref="InvalidOperationException">No opener is installed.</exception>
        internal static IFFmpegOutputFileOpener GetRequiredOpener()
        {
            return Opener ?? throw new InvalidOperationException("No FFmpeg output file opener is installed; set "
                + nameof(FFmpegOutputFiles) + "." + nameof(Opener) + " before recording to a local path.");
        }
    }
}
