using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MajAudioValidation.Support;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.OpenHarmony;
using MajdataPlay.Net;

namespace MajAudioValidation.Checks
{
    /// <summary>Checks online previews, which play while they are being downloaded.</summary>
    internal static class DownloadChecks
    {
        /// <summary>The address that stands for that of a scripted response.</summary>
        private const string DisplayUri = "http://preview.test/track";

        /// <summary>The length of the downloaded track.</summary>
        private const int Frames = 60000;

        /// <summary>The bytes of a stereo frame of 16-bit samples.</summary>
        private const int FrameBytes = 4;

        /// <summary>A preview from an HTTP server, with the calls that the song list makes.</summary>
        internal static void Http()
        {
            using var output = new OfflineOutput();
            using var server = new LoopbackServer(WavFile.CreateSignal(Frames));
            using var client = new HttpClient();
            foreach (var path in new[] { "length", LoopbackServer.ChunkedPath })
            {
                var response = client.GetAsync(new Uri(server.Address, path), HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
                var content = response.Content.ReadAsStream();
                using var preview = OHAudioSample.CreateFromDownload(output.Engine, new DownloadResponse(response, content), content, DisplayUri, default);
                Expect.True(!preview.CanSeek, "A download must not claim to seek");
                Expect.Throws<NotSupportedException>(() => _ = preview.CurrentSec, "The position of a download");
                Expect.Throws<NotSupportedException>(() => preview.DecodeMonoAsync(48000), "Decoding a download");

                preview.SetVolume(0.5f);
                preview.IsLoop = true;
                preview.Stop();
                preview.Speed = 1;
                preview.Play();
                TestSignal.Verify(output.RenderDownload(Frames), 0, Frames, 0, 0.5f, $"The preview ({path})");
                VerifyEnd(output, preview);
                // A download cannot play again. The song list tries it all the same, which must neither throw nor fill the log.
                preview.PlayOneShot();
                preview.Play();
                preview.CurrentSec = 1;
                Expect.True(!preview.IsPlaying, "A finished download must not play");
                preview.Pause();
                preview.IsLoop = false;
            }
            Expect.Equal(0, MajDebug.Count("Warning "), "Warnings");
        }

        /// <summary>A response that is no audio file.</summary>
        internal static void InvalidBody()
        {
            using var output = new OfflineOutput();
            var body = new ScriptedStream(Encoding.ASCII.GetBytes(new string('x', 200000)));
            Expect.Throws<OHAudioException>(() => Open(output, body), "Playing text");
            Expect.True(body.IsDisposed, "The connection must be closed");
            MajDebug.Clear();
        }

        /// <summary>A connection that breaks before the format is known.</summary>
        internal static void BrokenBeforeFormat()
        {
            using var output = new OfflineOutput();
            var failure = new IOException("The connection was reset.");
            var body = new ScriptedStream(WavFile.CreateSignal(Frames), 10, failure);
            var exception = Expect.Throws<IOException>(() => Open(output, body), "Opening a broken download");
            Expect.True(ReferenceEquals(failure, exception.InnerException), "The cause must be kept");
            Expect.True(exception.Message.Contains(DisplayUri, StringComparison.Ordinal), "The message must name the address");
            Expect.True(body.IsDisposed, "The connection must be closed");
            MajDebug.Clear();
        }

        /// <summary>A connection that breaks later: what has arrived still plays.</summary>
        internal static void BrokenAfterFormat()
        {
            const int Arrived = 30000;
            // The decoder may drop the packet that the failure cut off.
            const int Intact = Arrived - 4096;
            using var output = new OfflineOutput();
            var body = new ScriptedStream(WavFile.CreateSignal(Frames), Arrived * FrameBytes, new IOException("The connection was reset."));
            using var preview = Open(output, body);
            Expect.Soon(() => body.IsDisposed, "The connection must be closed");
            preview.Play();
            TestSignal.Verify(output.RenderDownload(Intact), 0, Intact, 0, 1, "The arrived part");
            VerifyEnd(output, preview);
            Expect.Equal(1, MajDebug.Count("Downloading " + DisplayUri + " failed"), "Reports of the failure");
        }

        /// <summary>A cancellation before, during and after the creation.</summary>
        internal static void Cancelled()
        {
            using var output = new OfflineOutput();
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var file = WavFile.CreateSignal(Frames);
            var body = new ScriptedStream(file);
            Expect.Throws<OperationCanceledException>(() => Open(output, body, cancelled.Token), "A cancelled token");
            Expect.True(body.IsDisposed, "The connection must be closed");

            using var stalled = new CancellationTokenSource(100);
            body = new ScriptedStream(file, 10);
            var elapsed = Stopwatch.StartNew();
            Expect.Throws<OperationCanceledException>(() => Open(output, body, stalled.Token), "Cancelling a stalled download");
            Expect.True(elapsed.Elapsed.TotalSeconds < 2, $"The cancellation took {elapsed.Elapsed.TotalSeconds} seconds");
            Expect.True(body.IsDisposed, "The connection must be closed");

            using var late = new CancellationTokenSource();
            using var preview = Open(output, new ScriptedStream(file), late.Token);
            late.Cancel();
            preview.Play();
            TestSignal.Verify(output.RenderDownload(Frames), 0, Frames, 0, 1, "Cancelling after the creation");
            OHAudioLog.Drain();
            Expect.Equal(0, MajDebug.Count("failed"), "Reports of a failure, although the caller wanted to stop");
        }

        /// <summary>Releasing the engine at the end of the game wakes a creation that waits for a stalled connection.</summary>
        internal static void EngineReleased()
        {
            var output = new OfflineOutput();
            var body = new ScriptedStream(WavFile.CreateSignal(Frames), 10);
            var creation = Task.Run(() => Open(output, body));
            Thread.Sleep(100);
            Expect.True(!creation.IsCompleted, "The creation must wait for the format");
            output.Dispose();
            Expect.Soon(() => creation.IsCompleted, "The creation must end with the engine");
            Expect.Throws<ObjectDisposedException>(() => creation.GetAwaiter().GetResult(), "Opening a download while the engine is released");
            Expect.True(body.IsDisposed, "The connection must be closed");
            Expect.True(output.Engine.IsClosed, "The engine must be released");
        }

        /// <summary>A paused preview of unlimited length waits without reading or computing, and goes on when it plays.</summary>
        internal static void FullFeed()
        {
            const int DataBytes = 1 << 30;
            var header = WavFile.CreateSignal(0);
            BitConverter.TryWriteBytes(header.AsSpan(4), 36 + DataBytes);
            BitConverter.TryWriteBytes(header.AsSpan(40), DataBytes);
            using var output = new OfflineOutput();
            var body = new ScriptedStream((position, buffer) => FillEndless(header, position, buffer.Span), header.Length + (long)DataBytes);
            using var preview = Open(output, body);
            Thread.Sleep(500);
            var position = body.Position;
            using var process = Process.GetCurrentProcess();
            var used = process.TotalProcessorTime;
            Thread.Sleep(1000);
            process.Refresh();
            Expect.Equal(position, body.Position, "The bytes read while the feed is full");
            Expect.True(position < 64 << 20, $"The feed took {position} bytes");
            Expect.True((process.TotalProcessorTime - used).TotalMilliseconds < 200, "Waiting must not keep a processor busy");

            preview.Play();
            var framesToPlay = (int)(position / FrameBytes) + 48000;
            TestSignal.Verify(output.RenderDownload(framesToPlay), 0, framesToPlay, 0, 1, "Playback beyond the capacity of the feed");
            Expect.True(body.Position > position, "The download must go on");
            preview.Dispose();
            Expect.Soon(() => body.IsDisposed, "The connection must be closed");
            Expect.Equal(0, MajDebug.Count("Warning "), "Warnings");
        }

        /// <summary>Disposing a preview closes a connection that delivers nothing.</summary>
        internal static void DisposedWhileStalled()
        {
            using var output = new OfflineOutput();
            var body = new ScriptedStream(CreateFloatSignal(Frames), 100000);
            var preview = Open(output, body);
            preview.Play();
            TestSignal.Verify(output.RenderDownload(2400), 0, 2400, 0, 1, "The arrived part");
            var elapsed = Stopwatch.StartNew();
            preview.Dispose();
            Expect.True(elapsed.Elapsed.TotalSeconds < 1, $"The disposal took {elapsed.Elapsed.TotalSeconds} seconds");
            Expect.True(body.IsDisposed, "The connection must be closed");
            Expect.Throws<ObjectDisposedException>(preview.Play, "Playing a disposed preview");
            output.Render(4800);
            Expect.Equal(0, output.Engine.GetStatus().ActiveChannels, "Channels after the disposal");
            Expect.Equal(0, MajDebug.Count("Warning "), "Warnings");
        }

        /// <summary>Creates a preview from a scripted response.</summary>
        /// <param name="output">The output that plays it.</param>
        /// <param name="body">The response body.</param>
        /// <param name="token">Cancels the creation.</param>
        /// <returns>The preview.</returns>
        internal static OHAudioSample Open(OfflineOutput output, ScriptedStream body, CancellationToken token = default)
        {
            var response = new HttpResponseMessage { Content = new StreamContent(body) };
            return OHAudioSample.CreateFromDownload(output.Engine, new DownloadResponse(response, body), body, DisplayUri, token);
        }

        /// <summary>Creates a file of float samples, which plays after far fewer bytes than one of 16-bit samples.</summary>
        /// <param name="frames">The number of frames.</param>
        /// <returns>The file.</returns>
        internal static byte[] CreateFloatSignal(int frames)
        {
            return WavFile.CreateFloat(OfflineOutput.SampleRate, 2, frames, TestSignal.At);
        }

        /// <summary>Requires that a preview ends soon.</summary>
        /// <param name="output">The output that plays it.</param>
        /// <param name="preview">The preview.</param>
        /// <exception cref="CheckFailedException">The preview goes on.</exception>
        private static void VerifyEnd(OfflineOutput output, OHAudioSample preview)
        {
            Expect.Soon(() =>
            {
                output.Render(240);
                return !preview.IsPlaying;
            }, "The preview must end");
        }

        /// <summary>Generates a file whose signal never ends.</summary>
        /// <param name="header">The start of the file.</param>
        /// <param name="position">The position in the file.</param>
        /// <param name="buffer">Receives the bytes.</param>
        private static void FillEndless(byte[] header, long position, Span<byte> buffer)
        {
            for (var i = 0; i < buffer.Length; i++)
            {
                var offset = position + i;
                if (offset < header.Length)
                {
                    buffer[i] = header[offset];
                    continue;
                }
                offset -= header.Length;
                var sample = (short)Math.Round(TestSignal.At((int)(offset / FrameBytes), (int)(offset / 2 % 2)) * 32768);
                buffer[i] = (byte)(offset % 2 == 0 ? sample : sample >> 8);
            }
        }
    }
}
