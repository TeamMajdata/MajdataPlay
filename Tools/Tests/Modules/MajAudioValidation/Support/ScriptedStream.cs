using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MajAudioValidation.Support
{
    /// <summary>A response body that arrives as a check wants it to: in parts, stalling, failing or without an end.</summary>
    internal sealed class ScriptedStream : Stream
    {
        /// <summary>Fills a buffer with the body from a position.</summary>
        private readonly Action<long, Memory<byte>> _fill;

        /// <summary>The length of the body.</summary>
        private readonly long _length;

        /// <summary>The bytes that have arrived; a reader waits behind them.</summary>
        private readonly long _available;

        /// <summary>The failure behind the arrived bytes, or null to stall there.</summary>
        private readonly Exception? _failure;

        /// <summary>Completes when the stream is disposed.</summary>
        private readonly TaskCompletionSource _disposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The number of read bytes.</summary>
        private long _position;

        /// <summary>Creates a body from a file.</summary>
        /// <param name="data">The file.</param>
        /// <param name="available">The bytes that arrive, or a negative number for all of them.</param>
        /// <param name="failure">The failure behind the arrived bytes, or null to stall there.</param>
        internal ScriptedStream(byte[] data, long available = -1, Exception? failure = null)
            : this((position, buffer) => data.AsMemory((int)position, buffer.Length).CopyTo(buffer), data.Length)
        {
            _available = available < 0 ? data.Length : available;
            _failure = failure;
        }

        /// <summary>Creates a body that is generated while it is read.</summary>
        /// <param name="fill">Fills a buffer with the body from a position.</param>
        /// <param name="length">The length of the body.</param>
        internal ScriptedStream(Action<long, Memory<byte>> fill, long length)
        {
            _fill = fill;
            _length = length;
            _available = length;
        }

        /// <inheritdoc/>
        public override bool CanRead => true;

        /// <inheritdoc/>
        public override bool CanSeek => false;

        /// <inheritdoc/>
        public override bool CanWrite => false;

        /// <inheritdoc/>
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc/>
        public override long Position
        {
            get => Interlocked.Read(ref _position);
            set => throw new NotSupportedException();
        }

        /// <summary>Gets whether the stream has been disposed, which closes the connection of a real response.</summary>
        internal bool IsDisposed => _disposal.Task.IsCompleted;

        /// <inheritdoc/>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_position == _length)
            {
                return 0;
            }
            if (_position == _available)
            {
                if (_failure is not null)
                {
                    throw _failure;
                }
                // Like some network streams, this one notices only that it is closed, not that a read is cancelled.
                await _disposal.Task;
                throw new ObjectDisposedException(nameof(ScriptedStream));
            }
            var count = (int)Math.Min(buffer.Length, _available - _position);
            _fill(_position, buffer.Slice(0, count));
            Interlocked.Add(ref _position, count);
            return count;
        }

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException("The download must read asynchronously.");
        }

        /// <inheritdoc/>
        public override void Flush()
        {
        }

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc/>
        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            _disposal.TrySetResult();
            base.Dispose(disposing);
        }
    }
}
