using MajdataPlay.Diagnostics;
using MajdataPlay.Utils;
using ManagedBass;
using System;
using System.Runtime.InteropServices;
using System.Threading;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Reads interleaved 32-bit float PCM from an encoded track through a decode channel it owns.</summary>
    /// <remarks>
    /// The decode channel has its own pin over the encoded bytes, so the song cache can dispose its sample independently.
    /// Reads seek the channel to the requested frame and keep a cursor so sequential reads do not seek again.
    /// </remarks>
    internal sealed class BassPcmReader : IPcmFrameReader
    {
        private readonly int _decode;
        private GCHandle _dataPin;
        private long _cursorFrame = -1;
        private bool _disposed;

#if UNITY_ANDROID || GODOT_ANDROID || UNITY_EDITOR || (GODOT && DEBUG)
        /// <summary>Enables mixer timing only for a debug trace, decided before the first read.</summary>
        private readonly bool _traceReads = MajDebug.MinLogLevel == LogLevel.Debug;
        /// <summary>Monotonic start of the first music read, published after both timings are ready.</summary>
        private long _firstReadTicks;
        /// <summary>Duration of the first seek in microseconds.</summary>
        private int _firstSeekUs;
        /// <summary>Duration of the first decode in microseconds.</summary>
        private int _firstDecodeUs;
        /// <summary>Longest read in microseconds since the last report.</summary>
        private int _peakReadUs;

        /// <summary>Collects callback timings on the game thread without blocking the decoder.</summary>
        /// <returns>First read timestamp and seek, decode and interval peak durations in microseconds.</returns>
        internal (long Start, int Seek, int Decode, int Peak) TakeReadTimings()
        {
            var start = Volatile.Read(ref _firstReadTicks);
            return (start, _firstSeekUs, _firstDecodeUs, Interlocked.Exchange(ref _peakReadUs, 0));
        }
#endif

        /// <inheritdoc/>
        public int SampleRate { get; }

        /// <inheritdoc/>
        public int Channels { get; }

        /// <inheritdoc/>
        public int FrameBytes { get; }

        /// <inheritdoc/>
        public long FrameCount { get; }

        private BassPcmReader(int decode, GCHandle dataPin, int sampleRate, int channels, long frameCount)
        {
            _decode = decode;
            _dataPin = dataPin;
            SampleRate = sampleRate;
            Channels = channels;
            FrameBytes = channels * sizeof(float);
            FrameCount = frameCount;
        }

        /// <summary>Creates a reader with its own pin over an encoded track.</summary>
        /// <param name="encodedData">The encoded bytes to pin for the lifetime of the reader.</param>
        /// <param name="frameCountHint">The known frame count, used when BASS cannot report the decoded length.</param>
        /// <returns>The reader, or null when the track cannot be decoded to float PCM.</returns>
        internal static BassPcmReader? TryCreate(byte[] encodedData, long frameCountHint = 0)
        {
            if (encodedData.Length == 0)
            {
                return null;
            }

            var dataPin = default(GCHandle);
            var decode = 0;
            try
            {
                dataPin = GCHandle.Alloc(encodedData, GCHandleType.Pinned);
                decode = BassHelper.CreateStream(dataPin.AddrOfPinnedObject(), 0, encodedData.LongLength, BassFlags.Decode | BassFlags.Prescan | BassFlags.Float);
                if (decode == 0)
                {
                    MajDebug.LogWarning(nameof(BassPcmReader), "[PreRoll] Cannot decode the music for the pre-roll track");
                    return null;
                }

                var info = Bass.ChannelGetInfo(decode);
#if (UNITY_ANDROID || GODOT_ANDROID) && !UNITY_EDITOR
                if (MajDebug.MinLogLevel == LogLevel.Debug)
                {
                    MajDebug.LogDebug("Audio", $"[SyncTrace] reader type={info.ChannelType} plugin={info.Plugin}");
                }
#endif
                if ((info.Flags & BassFlags.Float) == 0)
                {
                    MajDebug.LogWarning(nameof(BassPcmReader), "[PreRoll] The music decoder did not return float samples");
                    return null;
                }

                var lengthBytes = Bass.ChannelGetLength(decode);
                if (lengthBytes <= 0)
                {
                    lengthBytes = Bass.ChannelGetLength(decode, PositionFlags.Bytes);
                }
                var frameBytes = info.Channels * sizeof(float);
                if (lengthBytes <= 0 && frameCountHint > 0)
                {
                    // BASS cannot report the decoded length of some memory streams; the music length is known instead.
                    MajDebug.LogInfo(nameof(BassPcmReader), "[PreRoll] Using the known music length for the decoded track");
                    lengthBytes = frameCountHint * frameBytes;
                }
                if (lengthBytes <= 0)
                {
                    MajDebug.LogWarning(nameof(BassPcmReader), $"[PreRoll] Cannot measure the decoded music: {Bass.LastError}");
                    return null;
                }

                var frameCount = lengthBytes / frameBytes;
                if (frameCount <= 0)
                {
                    MajDebug.LogWarning(nameof(BassPcmReader), "[PreRoll] The decoded music has no frames");
                    return null;
                }

                var reader = new BassPcmReader(decode, dataPin, info.Frequency, info.Channels, frameCount);
                decode = 0;
                dataPin = default;
                return reader;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return null;
            }
            finally
            {
                if (decode != 0)
                {
                    Bass.StreamFree(decode);
                }
                if (dataPin.IsAllocated)
                {
                    dataPin.Free();
                }
            }
        }

        /// <inheritdoc/>
        public unsafe int ReadFrames(long startFrame, Span<byte> destination)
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

#if UNITY_ANDROID || GODOT_ANDROID || UNITY_EDITOR || (GODOT && DEBUG)
            var start = _traceReads ? InputClock.Now : 0;
#endif
            if (_cursorFrame != startFrame)
            {
                if (!Bass.ChannelSetPosition(_decode, startFrame * FrameBytes, PositionFlags.Decode | PositionFlags.Bytes))
                {
                    MajDebug.LogWarning(nameof(BassPcmReader), $"[PreRoll] Cannot seek the music: {Bass.LastError}");
                    return 0;
                }
                _cursorFrame = startFrame;
            }

#if UNITY_ANDROID || GODOT_ANDROID || UNITY_EDITOR || (GODOT && DEBUG)
            var decodeStart = _traceReads ? InputClock.Now : 0;
#endif
            // The decoder only borrows the destination for the synchronous call.
            var total = 0;
            fixed (byte* target = destination)
            {
                while (total < byteCount)
                {
                    var read = Bass.ChannelGetData(_decode, (IntPtr)(target + total), byteCount - total);
                    if (read <= 0)
                    {
                        break;
                    }
                    total += read;
                }
            }
#if UNITY_ANDROID || GODOT_ANDROID || UNITY_EDITOR || (GODOT && DEBUG)
            if (_traceReads)
            {
                // One writer per reader. Never format or enqueue a log on the mixer thread.
                var end = InputClock.Now;
                var duration = (int)(InputClock.SecondsBetween(start, end) * 1_000_000);
                if (duration > Volatile.Read(ref _peakReadUs))
                {
                    Volatile.Write(ref _peakReadUs, duration);
                }
                if (Volatile.Read(ref _firstReadTicks) == 0)
                {
                    _firstSeekUs = (int)(InputClock.SecondsBetween(start, decodeStart) * 1_000_000);
                    _firstDecodeUs = duration - _firstSeekUs;
                    Volatile.Write(ref _firstReadTicks, start);
                }
            }
#endif
            if (total == 0)
            {
                return 0;
            }

            _cursorFrame = startFrame + (total / FrameBytes);
            return total;
        }

        /// <summary>Releases the decode channel before unpinning its encoded bytes.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            Bass.StreamFree(_decode);
            _dataPin.Free();
        }
    }
}
