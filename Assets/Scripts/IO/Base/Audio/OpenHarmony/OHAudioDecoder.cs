#if UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;
using System;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Decodes a track outside the mixer. Only one thread may use it.</summary>
    internal sealed class OHAudioDecoder : OHAudioHandle
    {
        /// <summary>The channel count of the decoded samples.</summary>
        private readonly int _channels;

        /// <summary>Takes ownership of a decoder.</summary>
        /// <param name="pointer">The decoder.</param>
        /// <param name="channels">The channel count it decodes to.</param>
        private OHAudioDecoder(IntPtr pointer, int channels) : base(pointer)
        {
            _channels = channels;
        }

        /// <summary>Creates a decoder at the start of a track.</summary>
        /// <param name="track">The track, which the decoder keeps alive.</param>
        /// <param name="sampleRate">The sample rate to convert to.</param>
        /// <param name="channels">The channel count to convert to.</param>
        /// <returns>The decoder.</returns>
        /// <exception cref="ObjectDisposedException">The track has been released.</exception>
        /// <exception cref="OHAudioException">The track cannot be decoded to this format.</exception>
        internal static unsafe OHAudioDecoder Create(OHAudioTrack track, int sampleRate, int channels)
        {
            var pointer = IntPtr.Zero;
            using (var borrowed = track.Borrow())
            {
                var result = OHAudioNative.DecoderCreate(borrowed.Pointer, sampleRate, channels, &pointer);
                OHAudioException.ThrowIfFailed(result, "Creating the track decoder");
            }
            return new OHAudioDecoder(pointer, channels);
        }

        /// <summary>Decodes the next samples.</summary>
        /// <param name="destination">Receives interleaved samples; only whole frames are written.</param>
        /// <returns>The number of samples written, or zero at the end of the track or of its undamaged part.</returns>
        /// <exception cref="ObjectDisposedException">The decoder has been released.</exception>
        internal unsafe int Read(Span<float> destination)
        {
            int frames;
            using (var decoder = Borrow())
            {
                fixed (float* samples = destination)
                {
                    frames = OHAudioNative.DecoderRead(decoder.Pointer, samples, destination.Length / _channels);
                }
            }
            if (frames < 0)
            {
                OHAudioLog.Drain();
                MajDebug.LogWarning(OHAudioLog.Tag, $"{OHAudioLog.Prefix}Decoding stopped before the end of the track: {(OHAudioResult)frames}");
                return 0;
            }
            return frames * _channels;
        }

        /// <inheritdoc/>
        protected override bool ReleaseHandle()
        {
            OHAudioNative.DecoderDestroy(handle);
            return true;
        }
    }
}
#endif
