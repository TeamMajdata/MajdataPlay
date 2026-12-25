using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Reads interleaved 32-bit float PCM frames of a track by absolute frame index.</summary>
    internal interface IPcmFrameReader : IDisposable
    {
        /// <summary>Gets the sample rate in hertz.</summary>
        int SampleRate { get; }

        /// <summary>Gets the channel count.</summary>
        int Channels { get; }

        /// <summary>Gets the number of bytes one frame occupies.</summary>
        int FrameBytes { get; }

        /// <summary>Gets the length of the track in frames.</summary>
        long FrameCount { get; }

        /// <summary>Reads frames starting at an absolute frame index.</summary>
        /// <param name="startFrame">The first frame to read.</param>
        /// <param name="destination">The destination; only whole frames are written.</param>
        /// <returns>The number of bytes written; zero at or past the end of the track.</returns>
        int ReadFrames(long startFrame, Span<byte> destination);
    }
}
