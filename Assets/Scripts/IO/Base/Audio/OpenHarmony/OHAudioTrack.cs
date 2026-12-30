#if UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Buffers;
using System;
using System.Runtime.InteropServices;
using System.Threading;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Owns an encoded track in native memory, which any number of channels and decoders share.</summary>
    internal sealed class OHAudioTrack : OHAudioHandle
    {
        /// <summary>Takes ownership of a track and reads its description.</summary>
        /// <param name="pointer">The track.</param>
        /// <exception cref="OHAudioException">The track cannot be described.</exception>
        private unsafe OHAudioTrack(IntPtr pointer) : base(pointer)
        {
            var info = new OHAudioTrackInfo { StructSize = (uint)sizeof(OHAudioTrackInfo) };
            using (var track = Borrow())
            {
                OHAudioException.ThrowIfFailed(OHAudioNative.TrackGetInfo(track.Pointer, &info), "Reading the track format");
            }
            Format = new AudioTrackFormat(info.SampleRate, info.Channels);
            FrameCount = info.FrameCount;
            DurationSeconds = info.DurationSeconds;
            Codec = ReadName(info.Codec);
            Container = ReadName(info.Container);
        }

        /// <summary>Gets the format the track decodes to by default.</summary>
        internal AudioTrackFormat Format { get; }

        /// <summary>Gets the exact length in frames of <see cref="Format"/>.</summary>
        internal long FrameCount { get; }

        /// <summary>Gets the exact length in seconds.</summary>
        internal double DurationSeconds { get; }

        /// <summary>Gets the name of the codec, for logs.</summary>
        internal string Codec { get; }

        /// <summary>Gets the name of the container, for logs.</summary>
        internal string Container { get; }

        /// <summary>Opens an encoded file.</summary>
        /// <param name="data">The whole file; the library copies it, so it may be dropped afterwards.</param>
        /// <returns>The track.</returns>
        /// <exception cref="OHAudioException">The data is no supported audio file.</exception>
        internal static unsafe OHAudioTrack Open(ReadOnlySpan<byte> data)
        {
            var pointer = IntPtr.Zero;
            fixed (byte* bytes = data)
            {
                OHAudioException.ThrowIfFailed(OHAudioNative.TrackOpen(bytes, data.Length, &pointer), "Opening the audio track");
            }
            return new OHAudioTrack(pointer);
        }

        /// <summary>Decodes the whole track on the calling thread, without disturbing any channel.</summary>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="channels">The channel count of the returned samples; surplus channels of the track are dropped.</param>
        /// <param name="token">Cancels the decode between blocks of one second.</param>
        /// <returns>The interleaved samples; those before the failure when the track is damaged.</returns>
        /// <exception cref="ObjectDisposedException">The track has been released.</exception>
        /// <exception cref="OHAudioException">The track cannot be converted to this format.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        internal float[] Decode(int sampleRate, int channels, CancellationToken token)
        {
            // BASS keeps the first channels instead of mixing all of them, and an analysis has to see the same on every platform.
            var decodedChannels = Math.Max(channels, Format.Channels);
            using var decoder = OHAudioDecoder.Create(this, sampleRate, decodedChannels);
            using var chunk = Pool<float>.Rent(checked(sampleRate * decodedChannels));
            var block = chunk.AsSpan(0, sampleRate * decodedChannels);
            var expectedFrames = (long)Math.Ceiling(FrameCount * (double)sampleRate / Format.SampleRate);
            var samples = new float[checked(expectedFrames * channels)];
            var written = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var frames = decoder.Read(block) / decodedChannels;
                if (frames == 0)
                {
                    break;
                }
                var end = checked(written + frames * channels);
                if (end > samples.Length)
                {
                    Array.Resize(ref samples, checked(end + sampleRate * channels));
                }
                CopyChannels(block.Slice(0, frames * decodedChannels), decodedChannels, samples.AsSpan(written, end - written), channels);
                written = end;
            }
            Array.Resize(ref samples, written);
            return samples;
        }

        /// <inheritdoc/>
        protected override bool ReleaseHandle()
        {
            OHAudioNative.TrackRelease(handle);
            return true;
        }

        /// <summary>Copies the first channels of every frame.</summary>
        /// <param name="source">The interleaved frames to copy from.</param>
        /// <param name="sourceChannels">The channel count of <paramref name="source"/>.</param>
        /// <param name="destination">Receives the interleaved frames.</param>
        /// <param name="channels">The channel count of <paramref name="destination"/>, which is not larger.</param>
        private static void CopyChannels(ReadOnlySpan<float> source, int sourceChannels, Span<float> destination, int channels)
        {
            if (sourceChannels == channels)
            {
                source.CopyTo(destination);
                return;
            }
            var read = 0;
            for (var write = 0; write < destination.Length; write += channels)
            {
                for (var channel = 0; channel < channels; channel++)
                {
                    destination[write + channel] = source[read + channel];
                }
                read += sourceChannels;
            }
        }

        /// <summary>Reads a terminated name of the track description.</summary>
        /// <param name="name">The first byte of the name.</param>
        /// <returns>The name.</returns>
        private static unsafe string ReadName(byte* name)
        {
            return Marshal.PtrToStringUTF8((IntPtr)name) ?? string.Empty;
        }
    }
}
#endif
