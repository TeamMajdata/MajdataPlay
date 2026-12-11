#nullable enable
using System;
using System.Collections.Generic;

namespace MajdataPlay.FFmpeg
{
    /// <summary>Lists the Android MediaCodec encoder components from which <see cref="FFmpegVideoEncoder"/> chooses a hardware encoder.</summary>
    /// <remarks>
    /// A host that can call Android's <c>MediaCodecList</c> installs an implementation as <see cref="FFmpegMediaCodec.EncoderQuery"/>.
    /// The encoder calls it on its own worker thread, so an implementation must attach that thread to the Java VM for the duration
    /// of the query. Any exception other than <see cref="OperationCanceledException"/> rules out hardware encoding for that
    /// recording, which then falls back to software encoding of the same format.
    /// </remarks>
    public interface IFFmpegMediaCodecEncoderQuery
    {
        /// <summary>Lists the regular encoder components that declare a MIME type, with capabilities for one recording.</summary>
        /// <param name="mimeType">The MediaCodec MIME type to match, such as <c>video/avc</c>.</param>
        /// <param name="width">The coded width FFmpeg will configure.</param>
        /// <param name="height">The coded height FFmpeg will configure.</param>
        /// <param name="frameRate">The output frame rate.</param>
        /// <param name="bitRate">The requested target bitrate in bits per second.</param>
        /// <param name="constantBitRate">Whether CBR support is required instead of VBR support.</param>
        /// <returns>The matching candidates in <c>MediaCodecList</c> order.</returns>
        /// <exception cref="PlatformNotSupportedException">Execution is outside an Android player.</exception>
        /// <exception cref="NotSupportedException">
        /// The Android API level is below <see cref="FFmpegMediaCodec.MinimumHardwareClassificationApiLevel"/>, so hardware
        /// components cannot be classified.
        /// </exception>
        IReadOnlyList<MediaCodecEncoderCandidate> GetCandidates(string mimeType, int width, int height, int frameRate, int bitRate,
            bool constantBitRate);
    }
}
