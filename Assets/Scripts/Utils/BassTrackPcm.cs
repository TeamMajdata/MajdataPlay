#nullable enable
using ManagedBass;
using ManagedBass.Mix;
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace MajdataPlay.Utils
{
    /// <summary>Decodes BASS channels and buffers to mono float, resampling through a mixer.</summary>
    public static class BassTrackPcm
    {
        /// <summary>
        /// Decodes a channel that nothing else is playing. The channel's decode position is saved and
        /// restored around the read, so the caller's own cursor is left where it was.
        /// </summary>
        /// <param name="channel">A decode channel, not a mixer source.</param>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The mono samples.</returns>
        /// <exception cref="InvalidOperationException">BASS could not seek, mix or read the channel.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        public static float[] FromDecodeChannel(int channel, int sampleRate, CancellationToken token = default)
        {
            return FromDecodeChannel(channel, sampleRate, 1, token);
        }

        /// <summary>
        /// Decodes a channel that nothing else is playing to interleaved samples. The channel's decode position is
        /// saved and restored around the read, so the caller's own cursor is left where it was.
        /// </summary>
        /// <param name="channel">A decode channel, not a mixer source.</param>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="channels">The channel count of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The interleaved samples.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="channels"/> is not positive.</exception>
        /// <exception cref="InvalidOperationException">BASS could not seek, mix or read the channel.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        public static float[] FromDecodeChannel(int channel, int sampleRate, int channels, CancellationToken token = default)
        {
            if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
            }

            var savedPosition = Bass.ChannelGetPosition(channel, PositionFlags.Decode | PositionFlags.Bytes);
            var mixer = 0;
            try
            {
                if (!Bass.ChannelSetPosition(channel, 0, PositionFlags.Decode | PositionFlags.Bytes))
                {
                    throw new InvalidOperationException($"Cannot rewind the decode channel: {Bass.LastError}");
                }

                // BASS_POS_DECODE selects a position cursor. Opus rejects it as a length mode.
                var bytes = Bass.ChannelGetLength(channel, PositionFlags.Bytes);
                if (bytes < 0)
                {
                    throw new InvalidOperationException($"Cannot measure the decode channel: {Bass.LastError}");
                }
                var seconds = Bass.ChannelBytes2Seconds(channel, bytes);
                mixer = BassMix.CreateMixerStream(sampleRate, channels, BassFlags.Float | BassFlags.Decode);
                if (mixer == 0 || !BassMix.MixerAddChannel(mixer, channel, BassFlags.Default))
                {
                    throw new InvalidOperationException($"Cannot mix the decode channel: {Bass.LastError}");
                }

                return Read(mixer, sampleRate, channels, seconds, token);
            }
            finally
            {
                if (mixer != 0)
                {
                    // Detach first, or freeing the mixer would leave the source channel ended.
                    BassMix.MixerRemoveChannel(channel);
                    Bass.StreamFree(mixer);
                }

                Bass.ChannelSetPosition(channel, savedPosition, PositionFlags.Decode | PositionFlags.Bytes);
            }
        }

        /// <summary>Decodes an encoded file that is already in memory, leaving the buffer untouched.</summary>
        /// <param name="data">The encoded file; it must stay pinned for the duration of the call.</param>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The mono samples.</returns>
        /// <exception cref="InvalidOperationException">BASS could not open or mix the track.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        public static float[] FromMemory(byte[] data, int sampleRate, CancellationToken token = default)
        {
            return FromMemory(data, sampleRate, 1, token);
        }

        /// <summary>Decodes an encoded file that is already in memory to interleaved samples.</summary>
        /// <param name="data">The encoded file; it must stay pinned for the duration of the call.</param>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="channels">The channel count of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The interleaved samples.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="channels"/> is not positive.</exception>
        /// <exception cref="InvalidOperationException">BASS could not open or mix the track.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        public static float[] FromMemory(byte[] data, int sampleRate, int channels, CancellationToken token = default)
        {
            // Pin here rather than letting BASS hold a reference to a managed array: the pin then lives
            // exactly as long as the decode stream, which this method frees before returning.
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                return FromPinned(handle.AddrOfPinnedObject(), data.LongLength, sampleRate, channels, token);
            }
            finally
            {
                handle.Free();
            }
        }

        /// <summary>
        /// Decodes an encoded file at an address the caller keeps pinned for the duration of the call.
        /// </summary>
        /// <param name="data">The address of the encoded file.</param>
        /// <param name="length">The length of the encoded file in bytes.</param>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The mono samples.</returns>
        /// <exception cref="InvalidOperationException">BASS could not open or mix the track.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        public static float[] FromPinned(IntPtr data, long length, int sampleRate, CancellationToken token = default)
        {
            return FromPinned(data, length, sampleRate, 1, token);
        }

        /// <summary>
        /// Decodes an encoded file at an address the caller keeps pinned for the duration of the call to interleaved
        /// samples.
        /// </summary>
        /// <param name="data">The address of the encoded file.</param>
        /// <param name="length">The length of the encoded file in bytes.</param>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="channels">The channel count of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The interleaved samples.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="channels"/> is not positive.</exception>
        /// <exception cref="InvalidOperationException">BASS could not open or mix the track.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        public static float[] FromPinned(IntPtr data, long length, int sampleRate, int channels, CancellationToken token = default)
        {
            if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
            }

            var decode = BassHelper.CreateStream(data, 0, length, BassFlags.Decode | BassFlags.Prescan);
            var mixer = 0;
            try
            {
                var seconds = Bass.ChannelBytes2Seconds(decode, Bass.ChannelGetLength(decode));
                mixer = BassMix.CreateMixerStream(sampleRate, channels, BassFlags.Float | BassFlags.Decode);
                if (mixer == 0 || !BassMix.MixerAddChannel(mixer, decode, BassFlags.Default))
                {
                    throw new InvalidOperationException($"Cannot mix the track: {Bass.LastError}");
                }

                return Read(mixer, sampleRate, channels, seconds, token);
            }
            finally
            {
                if (mixer != 0)
                {
                    BassMix.MixerRemoveChannel(decode);
                    Bass.StreamFree(mixer);
                }

                Bass.StreamFree(decode);
            }
        }

        private static float[] Read(int mixer, int sampleRate, int channels, double seconds, CancellationToken token)
        {
            var capacity = (int)Math.Ceiling(seconds * sampleRate) * channels + (sampleRate * channels);
            var pcm = new float[capacity];
            var chunk = new float[sampleRate * channels];
            var written = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var bytes = Bass.ChannelGetData(mixer, chunk, chunk.Length * sizeof(float));
                if (bytes <= 0)
                {
                    break;
                }

                var count = bytes / sizeof(float);
                if (written + count > pcm.Length)
                {
                    Array.Resize(ref pcm, written + count + (sampleRate * channels));
                }

                Array.Copy(chunk, 0, pcm, written, count);
                written += count;
            }

            if (written != pcm.Length)
            {
                Array.Resize(ref pcm, written);
            }

            return pcm;
        }
    }
}
