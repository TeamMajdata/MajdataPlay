using MajdataPlay.Diagnostics;
using MajdataPlay.Utils;
using ManagedBass;
using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Reads interleaved 16-bit PCM from an encoded track through a decode channel it owns.</summary>
    /// <remarks>
    /// The decode channel is created from the pinned encoded bytes of the track, so it is independent of the channel that
    /// plays the track and of the throwaway channel the offset analyzer decodes. Reads seek the channel to the requested
    /// frame and keep a cursor so sequential reads do not seek again.
    /// </remarks>
    internal sealed class BassPcmReader : IPcmFrameReader
    {
        private readonly int _decode;
        private long _cursorFrame = -1;
        private byte[] _scratch = Array.Empty<byte>();
        private bool _disposed;

        /// <inheritdoc/>
        public int SampleRate { get; }

        /// <inheritdoc/>
        public int Channels { get; }

        /// <inheritdoc/>
        public int FrameBytes { get; }

        /// <inheritdoc/>
        public long FrameCount { get; }

        private BassPcmReader(int decode, int sampleRate, int channels, long frameCount)
        {
            _decode = decode;
            SampleRate = sampleRate;
            Channels = channels;
            FrameBytes = channels * sizeof(short);
            FrameCount = frameCount;
        }

        /// <summary>Creates a reader over a pinned encoded track.</summary>
        /// <param name="address">The address of the pinned encoded bytes.</param>
        /// <param name="length">The length of the encoded bytes.</param>
        /// <param name="frameCountHint">The known frame count, used when BASS cannot report the decoded length.</param>
        /// <returns>The reader, or null when the track cannot be decoded to 16-bit PCM.</returns>
        internal static BassPcmReader? TryCreate(IntPtr address, long length, long frameCountHint = 0)
        {
            if (address == IntPtr.Zero || length <= 0)
            {
                return null;
            }

            var decode = 0;
            try
            {
                decode = BassHelper.CreateStream(address, 0, length, BassFlags.Decode | BassFlags.Prescan);
                if (decode == 0)
                {
                    MajDebug.LogWarning(nameof(BassPcmReader), "[PreRoll] Cannot decode the music for the pre-roll track");
                    return null;
                }

                var info = Bass.ChannelGetInfo(decode);
                if ((info.Flags & BassFlags.Float) != 0)
                {
                    // The virtual WAV declares 16-bit PCM; a float source would need a conversion layer.
                    MajDebug.LogWarning(nameof(BassPcmReader), "[PreRoll] The music decodes to float samples");
                    Bass.StreamFree(decode);
                    return null;
                }

                var lengthBytes = Bass.ChannelGetLength(decode);
                if (lengthBytes <= 0)
                {
                    lengthBytes = Bass.ChannelGetLength(decode, PositionFlags.Bytes);
                }
                var frameBytes = info.Channels * sizeof(short);
                if (lengthBytes <= 0 && frameCountHint > 0)
                {
                    // BASS cannot report the decoded length of some memory streams; the music length is known instead.
                    MajDebug.LogInfo(nameof(BassPcmReader), "[PreRoll] Using the known music length for the decoded track");
                    lengthBytes = frameCountHint * frameBytes;
                }
                if (lengthBytes <= 0)
                {
                    MajDebug.LogWarning(nameof(BassPcmReader), $"[PreRoll] Cannot measure the decoded music: {Bass.LastError}");
                    Bass.StreamFree(decode);
                    return null;
                }

                var frameCount = lengthBytes / frameBytes;
                if (frameCount <= 0)
                {
                    MajDebug.LogWarning(nameof(BassPcmReader), "[PreRoll] The decoded music has no frames");
                    Bass.StreamFree(decode);
                    return null;
                }

                return new BassPcmReader(decode, info.Frequency, info.Channels, frameCount);
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                if (decode != 0)
                {
                    Bass.StreamFree(decode);
                }
                return null;
            }
        }

        /// <inheritdoc/>
        public int ReadFrames(long startFrame, Span<byte> destination)
        {
            if (_disposed || destination.Length < FrameBytes || startFrame < 0 || startFrame >= FrameCount)
            {
                return 0;
            }

            var frames = destination.Length / FrameBytes;
            var remaining = FrameCount - startFrame;
            if (frames > remaining)
            {
                frames = (int)remaining;
            }
            var byteCount = frames * FrameBytes;

            if (_cursorFrame != startFrame)
            {
                if (!Bass.ChannelSetPosition(_decode, startFrame * FrameBytes, PositionFlags.Decode | PositionFlags.Bytes))
                {
                    MajDebug.LogWarning(nameof(BassPcmReader), $"[PreRoll] Cannot seek the music: {Bass.LastError}");
                    return 0;
                }
                _cursorFrame = startFrame;
            }

            if (_scratch.Length < byteCount)
            {
                _scratch = new byte[byteCount];
            }

            // The decode channel is read, not played, so a short read only means the next block is not ready yet.
            var total = 0;
            while (total < byteCount)
            {
                var read = Bass.ChannelGetData(_decode, _scratch, byteCount - total);
                if (read <= 0)
                {
                    break;
                }
                _scratch.AsSpan(0, read).CopyTo(destination.Slice(total, read));
                total += read;
            }
            if (total == 0)
            {
                return 0;
            }

            _cursorFrame = startFrame + (total / FrameBytes);
            return total;
        }

        /// <summary>Releases the decode channel.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_decode != 0)
            {
                Bass.StreamFree(_decode);
            }
        }
    }
}
