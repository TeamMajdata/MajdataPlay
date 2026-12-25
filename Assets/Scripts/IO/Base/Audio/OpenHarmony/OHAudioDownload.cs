#if UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.Net;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Copies the body of an HTTP response into a feed, so a channel plays it while it arrives.</summary>
    /// <remarks>
    /// The copy runs on the thread pool until the body ends, the channel is destroyed or this object is disposed. It owns the
    /// response and closes the connection at the first of these. A failed download ends the audio early, as with BASS.
    /// </remarks>
    internal sealed class OHAudioDownload : IDisposable
    {
        /// <summary>The number of bytes copied at once.</summary>
        private const int ChunkBytes = 32 * 1024;

        /// <summary>The largest file that is buffered as a whole.</summary>
        /// <remarks>A paused preview would otherwise keep its connection open until the server drops it.</remarks>
        private const long MaximumBufferedBytes = 64L * 1024 * 1024;

        /// <summary>The milliseconds to wait before trying a full feed again; playback frees far less than its capacity in it.</summary>
        private const int FullDelayMilliseconds = 100;

        /// <summary>Aborts a download when its creation is cancelled or the engine is disposed.</summary>
        private static readonly Action<object?> s_abortOnCancel = state => ((OHAudioDownload)state!).Dispose();

        /// <summary>The response that owns the connection.</summary>
        private readonly DownloadResponse _response;

        /// <summary>The response body.</summary>
        private readonly Stream _content;

        /// <summary>Receives the body.</summary>
        private readonly OHAudioFeed _feed;

        /// <summary>The address without its query, for log messages.</summary>
        private readonly string _displayUri;

        /// <summary>Stops the copy. It is never disposed, because it holds no resources and both threads may still use it.</summary>
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        /// <summary>The reason why the body could not be read to its end.</summary>
        private volatile Exception? _error;

        /// <summary>Nonzero once this object has been disposed.</summary>
        private int _isDisposed;

        /// <summary>Nonzero once the response has been closed.</summary>
        private int _isClosed;

        /// <summary>Takes ownership of a response and its feed.</summary>
        /// <param name="response">The successful response.</param>
        /// <param name="content">The body of <paramref name="response"/>.</param>
        /// <param name="feed">The feed to fill.</param>
        /// <param name="displayUri">The address without its query, for log messages.</param>
        private OHAudioDownload(DownloadResponse response, Stream content, OHAudioFeed feed, string displayUri)
        {
            _response = response;
            _content = content;
            _feed = feed;
            _displayUri = displayUri;
        }

        /// <summary>Starts to copy a response whose headers have been received.</summary>
        /// <param name="response">The successful response; owned by the new object, also when this method fails.</param>
        /// <param name="content">The body of <paramref name="response"/>.</param>
        /// <param name="displayUri">The address without its query, for log messages.</param>
        /// <returns>The running download.</returns>
        /// <exception cref="OHAudioException">The feed cannot be created.</exception>
        internal static OHAudioDownload Start(DownloadResponse response, Stream content, string displayUri)
        {
            var length = response.ContentLength ?? 0;
            var capacity = length <= MaximumBufferedBytes ? (int)length : 0;
            OHAudioFeed feed;
            try
            {
                feed = OHAudioFeed.Create(length, capacity);
            }
            catch
            {
                response.Dispose();
                throw;
            }
            var download = new OHAudioDownload(response, content, feed, displayUri);
            // The copy handles every exception itself, so nothing has to observe the task.
            _ = Task.Run(download.RunAsync);
            return download;
        }

        /// <summary>Creates the channel that plays the download. Blocks until its format is known.</summary>
        /// <param name="engine">The engine that mixes the channel.</param>
        /// <param name="token">Aborts the download and the creation; it does not affect the returned channel.</param>
        /// <returns>The channel.</returns>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        /// <exception cref="IOException">The download failed before the format was known.</exception>
        /// <exception cref="OHAudioException">The format is not supported.</exception>
        internal OHAudioChannel CreateChannel(OHAudioEngine engine, CancellationToken token)
        {
            OHAudioChannel channel;
            try
            {
                // Disposing a registration waits for a running abort, so no abort can start after this block.
                using (token.Register(s_abortOnCancel, this))
                using (engine.Closing.Register(s_abortOnCancel, this))
                {
                    channel = OHAudioChannel.CreateFromFeed(engine, _feed);
                }
            }
            catch (Exception e) when (e is OHAudioException or ObjectDisposedException)
            {
                ThrowIfAborted(engine, token);
                if (_error is not null)
                {
                    throw new IOException($"Downloading {_displayUri} failed while the audio stream was being created.", _error);
                }
                throw;
            }
            if (token.IsCancellationRequested || engine.Closing.IsCancellationRequested)
            {
                // The abort may have cut the body short after the format had been recognized.
                channel.Dispose();
                ThrowIfAborted(engine, token);
            }
            return channel;
        }

        /// <summary>Reports why the creation was aborted, if it was.</summary>
        /// <param name="engine">The engine of the channel.</param>
        /// <param name="token">The token of the creation.</param>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        private static void ThrowIfAborted(OHAudioEngine engine, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (engine.Closing.IsCancellationRequested)
            {
                throw new ObjectDisposedException(nameof(OHAudioEngine));
            }
        }

        /// <summary>Stops the copy and closes the connection. Repeated calls, from any thread, have no effect.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
            {
                return;
            }
            _stop.Cancel();
            // Ending the feed first wakes a channel creation that still borrows it. Nothing has failed, so no warning is due.
            _feed.End(false);
            _feed.Dispose();
            CloseResponse();
        }

        /// <summary>Copies the body and reports how it ended to the feed and the log.</summary>
        /// <returns>The completed copy, which never fails.</returns>
        private async Task RunAsync()
        {
            try
            {
                await CopyAsync(_stop.Token).ConfigureAwait(false);
                _feed.End(false);
            }
            catch (Exception) when (Volatile.Read(ref _isDisposed) != 0)
            {
                MajDebug.LogDebug(OHAudioLog.Tag, $"{OHAudioLog.Prefix}Download of {_displayUri} stopped because the stream was closed");
            }
            catch (Exception e)
            {
                _error = e;
                MajDebug.LogWarning(OHAudioLog.Tag, $"{OHAudioLog.Prefix}Downloading {_displayUri} failed: {e.Message}");
                _feed.End(true);
            }
            CloseResponse();
        }

        /// <summary>Copies the body until it ends or nothing reads the feed any more.</summary>
        /// <param name="token">Stops the copy.</param>
        /// <returns>The completed copy.</returns>
        /// <exception cref="IOException">The body could not be read.</exception>
        /// <exception cref="ObjectDisposedException">This object was disposed.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        private async Task CopyAsync(CancellationToken token)
        {
            using var chunk = Pool<byte>.Rent(ChunkBytes);
            var buffer = chunk.AsMemory(0, ChunkBytes);
            int count;
            while ((count = await _content.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                var pending = buffer.Slice(0, count);
                while (pending.Length > 0)
                {
                    if (!_feed.TryWrite(pending.Span, out var accepted))
                    {
                        return;
                    }
                    if (accepted == 0)
                    {
                        await Task.Delay(FullDelayMilliseconds, token).ConfigureAwait(false);
                    }
                    pending = pending.Slice(accepted);
                }
            }
        }

        /// <summary>Closes the body and the connection once, which also wakes a read that is still waiting.</summary>
        private void CloseResponse()
        {
            if (Interlocked.Exchange(ref _isClosed, 1) != 0)
            {
                return;
            }
            try
            {
                _content.Dispose();
                _response.Dispose();
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(OHAudioLog.Tag, $"{OHAudioLog.Prefix}Releasing the response of {_displayUri} failed: {e.Message}");
            }
        }
    }
}
#endif
