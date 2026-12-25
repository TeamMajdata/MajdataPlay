#if UNITY_OPENHARMONY || UNITY_EDITOR
using System;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Passes an encoded file to a channel while it is being downloaded.</summary>
    internal sealed class OHAudioFeed : OHAudioHandle
    {
        /// <summary>Takes ownership of the writing end of a feed.</summary>
        /// <param name="pointer">The feed.</param>
        private OHAudioFeed(IntPtr pointer) : base(pointer)
        {
        }

        /// <summary>Creates an empty feed.</summary>
        /// <param name="contentLength">The size of the file in bytes, or zero when it is unknown.</param>
        /// <param name="capacity">The bytes that may wait for the decoder, or zero for a default.</param>
        /// <returns>The feed.</returns>
        /// <exception cref="OHAudioException">The feed cannot be created.</exception>
        internal static unsafe OHAudioFeed Create(long contentLength, int capacity)
        {
            var pointer = IntPtr.Zero;
            OHAudioException.ThrowIfFailed(OHAudioNative.FeedCreate(contentLength, capacity, &pointer), "Creating the download buffer");
            return new OHAudioFeed(pointer);
        }

        /// <summary>Appends bytes without blocking.</summary>
        /// <param name="data">The bytes to append.</param>
        /// <param name="accepted">Receives how many bytes were taken; zero while the feed is full.</param>
        /// <returns>False when nothing reads the feed any more.</returns>
        /// <exception cref="ObjectDisposedException">The feed has been released.</exception>
        internal unsafe bool TryWrite(ReadOnlySpan<byte> data, out int accepted)
        {
            using var feed = Borrow();
            fixed (byte* bytes = data)
            {
                accepted = OHAudioNative.FeedWrite(feed.Pointer, bytes, data.Length);
            }
            return accepted >= 0;
        }

        /// <summary>Marks the end of the file, which also wakes a channel that is being created from the feed.</summary>
        /// <param name="isFailed">Whether the download stopped early.</param>
        internal void End(bool isFailed)
        {
            try
            {
                using var feed = Borrow();
                OHAudioLog.ReportFailure(OHAudioNative.FeedEnd(feed.Pointer, isFailed ? 1 : 0), nameof(End));
            }
            catch (ObjectDisposedException)
            {
                // Another thread has released the feed, which ends it as well.
            }
        }

        /// <inheritdoc/>
        protected override bool ReleaseHandle()
        {
            OHAudioNative.FeedRelease(handle);
            return true;
        }
    }
}
#endif
