using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Renders parts of a track to interleaved PCM for a virtual WAV file.</summary>
    internal interface IWavPcmSource
    {
        /// <summary>Gets the sample rate in hertz.</summary>
        int SampleRate { get; }

        /// <summary>Gets the channel count.</summary>
        int Channels { get; }

        /// <summary>Gets whether the samples are IEEE float32 rather than signed PCM16.</summary>
        bool IsFloat { get; }

        /// <summary>Gets the number of bytes one frame occupies.</summary>
        int FrameBytes { get; }

        /// <summary>Gets the length of the source in frames.</summary>
        long FrameCount { get; }

        /// <summary>Renders a range of the source to interleaved PCM.</summary>
        /// <param name="startFrame">The first frame to render.</param>
        /// <param name="frameCount">The number of frames to render.</param>
        /// <param name="destination">The destination; it must hold <paramref name="frameCount"/> frames.</param>
        void RenderPcm(long startFrame, int frameCount, Span<byte> destination);
    }
}
