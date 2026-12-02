using System;
#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Presents a rendered answer track as the bytes of a 16-bit PCM WAV file.</summary>
    /// <remarks>
    /// The file is generated on demand, so a full-length track never has to exist in memory. Reads are pure functions of the
    /// requested file offset, which lets the backend read the file in any order.
    /// </remarks>
    public sealed class AnswerTrackWav
    {
        /// <summary>Holds the size of the canonical WAV header this class writes.</summary>
        public const int HeaderSize = 44;

        readonly IWavPcmSource _renderer;
        readonly byte[] _header;
        readonly int _frameBytes;
        readonly long _preRollFrames;
        readonly object _sync = new object();
        byte[] _scratch = Array.Empty<byte>();

        /// <summary>Creates a WAV source for a rendered track.</summary>
        /// <param name="renderer">The renderer that produces the PCM.</param>
        /// <exception cref="ArgumentNullException"><paramref name="renderer"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The track is too long for a WAV file.</exception>
        public AnswerTrackWav(AnswerTrackRenderer renderer) : this((IWavPcmSource)renderer)
        {
        }

        /// <summary>Creates a WAV source for any PCM source, such as a pre-roll track.</summary>
        /// <param name="renderer">The source that produces the PCM.</param>
        /// <param name="preRollFrames">The number of silent frames to prepend.</param>
        /// <exception cref="ArgumentNullException"><paramref name="renderer"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The track is too long for a WAV file or the pre-roll is negative.</exception>
        internal AnswerTrackWav(IWavPcmSource renderer, long preRollFrames = 0)
        {
            if (renderer is null)
            {
                throw new ArgumentNullException(nameof(renderer));
            }
            else if (preRollFrames < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(preRollFrames), preRollFrames, "The pre-roll must not be negative.");
            }

            _renderer = renderer;
            _frameBytes = renderer.FrameBytes;
            _preRollFrames = preRollFrames;

            var dataSize = (preRollFrames + renderer.FrameCount) * _frameBytes;
            if (dataSize > int.MaxValue - 36)
            {
                throw new ArgumentOutOfRangeException(nameof(renderer), dataSize, "The track is too long for a WAV file.");
            }

            _header = new byte[HeaderSize];
            WriteTag(_header, 0, "RIFF");
            WriteInt32(_header, 4, (int)dataSize + 36);
            WriteTag(_header, 8, "WAVE");
            WriteTag(_header, 12, "fmt ");
            WriteInt32(_header, 16, 16);
            WriteInt16(_header, 20, 1);
            WriteInt16(_header, 22, (short)renderer.Channels);
            WriteInt32(_header, 24, renderer.SampleRate);
            WriteInt32(_header, 28, renderer.SampleRate * _frameBytes);
            WriteInt16(_header, 32, (short)_frameBytes);
            WriteInt16(_header, 34, 16);
            WriteTag(_header, 36, "data");
            WriteInt32(_header, 40, (int)dataSize);

            Length = HeaderSize + dataSize;
        }

        /// <summary>Gets the length of the WAV file in bytes.</summary>
        public long Length { get; }

        /// <summary>Reads file bytes starting at an absolute offset.</summary>
        /// <param name="position">The absolute file offset.</param>
        /// <param name="destination">The destination buffer.</param>
        /// <returns>The number of bytes written; zero at or past the end of the file.</returns>
        public int Read(long position, Span<byte> destination)
        {
            if (position < 0 || position >= Length || destination.Length == 0)
            {
                return 0;
            }

            // The backend may decode a non-mixing stream and a mixing stream from the same file at once, so the scratch
            // buffer and the renderer cursor need one reader at a time.
            lock (_sync)
            {
                var count = (int)Math.Min(destination.Length, Length - position);
                var headerCount = 0;
                if (position < HeaderSize)
                {
                    headerCount = (int)Math.Min(count, HeaderSize - position);
                    _header.AsSpan((int)position, headerCount).CopyTo(destination);
                }

                if (headerCount < count)
                {
                    var dataPosition = position + headerCount - HeaderSize;
                    if (dataPosition < 0)
                    {
                        dataPosition = 0;
                    }

                    ReadData(dataPosition, destination.Slice(headerCount, count - headerCount));
                }

                return count;
            }
        }

        void ReadData(long byteOffset, Span<byte> destination)
        {
            if (destination.Length == 0)
            {
                return;
            }

            var firstFrame = byteOffset / _frameBytes;
            var offsetInFrame = (int)(byteOffset % _frameBytes);
            var frames = (offsetInFrame + destination.Length + _frameBytes - 1) / _frameBytes;
            var byteCount = frames * _frameBytes;
            if (_scratch.Length < byteCount)
            {
                _scratch = new byte[byteCount];
            }

            // The prepended silence is part of the file, so only the body goes through the renderer.
            var window = _scratch.AsSpan(0, byteCount);
            window.Clear();
            var bodyStart = Math.Max(firstFrame, _preRollFrames);
            var bodyEnd = Math.Min(firstFrame + frames, _preRollFrames + _renderer.FrameCount);
            if (bodyEnd > bodyStart)
            {
                var bodyFrames = (int)(bodyEnd - bodyStart);
                var destinationOffset = (int)((bodyStart - firstFrame) * _frameBytes);
                _renderer.RenderPcm16(bodyStart - _preRollFrames, bodyFrames,
                    window.Slice(destinationOffset, bodyFrames * _frameBytes));
            }
            window.Slice(offsetInFrame, destination.Length).CopyTo(destination);
        }

        static void WriteTag(byte[] destination, int offset, string tag)
        {
            for (var i = 0; i < tag.Length; i++)
            {
                destination[offset + i] = (byte)tag[i];
            }
        }

        static void WriteInt16(byte[] destination, int offset, short value)
        {
            destination[offset] = (byte)value;
            destination[offset + 1] = (byte)(value >> 8);
        }

        static void WriteInt32(byte[] destination, int offset, int value)
        {
            destination[offset] = (byte)value;
            destination[offset + 1] = (byte)(value >> 8);
            destination[offset + 2] = (byte)(value >> 16);
            destination[offset + 3] = (byte)(value >> 24);
        }
    }
}
