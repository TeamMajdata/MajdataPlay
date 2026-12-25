using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Prepends silence to a track so the stream can start before the chart reaches zero.</summary>
    /// <remarks>
    /// The file is generated on demand: the pre-roll is zeroed and the body is read from the source reader, so the memory
    /// cost is the reader's own cursor and nothing per frame. Reads are pure functions of the requested frame range.
    /// </remarks>
    internal sealed class PreRollTrackWav : IWavPcmSource, IDisposable
    {
        private readonly IPcmFrameReader _reader;
        private readonly long _preRollFrames;
        private bool _disposed;

        /// <summary>Creates a WAV source that starts with silence.</summary>
        /// <param name="reader">The reader of the track that follows the silence.</param>
        /// <param name="preRollFrames">The number of silent frames to prepend.</param>
        /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="preRollFrames"/> is negative.</exception>
        internal PreRollTrackWav(IPcmFrameReader reader, long preRollFrames)
        {
            if (reader is null)
            {
                throw new ArgumentNullException(nameof(reader));
            }
            else if (preRollFrames < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(preRollFrames), preRollFrames, "The pre-roll must not be negative.");
            }

            _reader = reader;
            _preRollFrames = preRollFrames;
        }

        /// <inheritdoc/>
        public int SampleRate => _reader.SampleRate;

        /// <inheritdoc/>
        public int Channels => _reader.Channels;

        /// <inheritdoc/>
        public int FrameBytes => _reader.FrameBytes;

        /// <inheritdoc/>
        public bool IsFloat => true;

        /// <inheritdoc/>
        public long FrameCount => _preRollFrames + _reader.FrameCount;

        /// <summary>Gets the length of the prepended silence in seconds.</summary>
        internal double PreRollSeconds => (double)_preRollFrames / _reader.SampleRate;

        /// <inheritdoc/>
        public void RenderPcm(long startFrame, int frameCount, Span<byte> destination)
        {
            if (startFrame < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(startFrame), startFrame, "The start frame must not be negative.");
            }
            else if (frameCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(frameCount), frameCount, "The frame count must not be negative.");
            }

            var byteCount = (long)frameCount * FrameBytes;
            if (destination.Length < byteCount)
            {
                throw new ArgumentException("The destination is too small for the requested frames.", nameof(destination));
            }

            var window = destination.Slice(0, (int)byteCount);
            window.Clear();

            var bodyStart = Math.Max(startFrame, _preRollFrames);
            var bodyEnd = Math.Min(startFrame + frameCount, FrameCount);
            if (bodyEnd <= bodyStart)
            {
                return;
            }

            var frames = (int)(bodyEnd - bodyStart);
            var destinationOffset = (int)((bodyStart - startFrame) * FrameBytes);
            // A short read leaves the remaining frames silent, which only happens at the end of the source.
            _reader.ReadFrames(bodyStart - _preRollFrames, window.Slice(destinationOffset, frames * FrameBytes));
        }

        /// <summary>Releases the source reader.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _reader.Dispose();
        }
    }
}
