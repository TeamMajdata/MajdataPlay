using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using MajdataPlay.FFmpeg;
using MajdataPlay.FFmpeg.Internal;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Plugins.FFmpeg
{
    /// <summary>Verifies that path-based recording APIs create their output only through a host-provided opener.</summary>
    /// <remarks>These checks fail before any native call, so they also run outside Unity and without the FFmpeg libraries.</remarks>
    public class FFmpegOutputFilesTests
    {
        /// <summary>The opener that was installed before the test.</summary>
        private IFFmpegOutputFileOpener? _opener;

        /// <summary>Remembers the installed opener, which an application in the same Editor may have installed when it loaded.</summary>
        [SetUp]
        public void SetUp()
        {
            _opener = FFmpegOutputFiles.Opener;
        }

        /// <summary>Restores the opener that was installed before the test.</summary>
        [TearDown]
        public void TearDown()
        {
            FFmpegOutputFiles.Opener = _opener;
        }

        /// <summary>Creates small valid encoder options.</summary>
        /// <returns>The options.</returns>
        private static EncoderOptions Options()
        {
            return new EncoderOptions { Width = 64, Height = 48, FrameRate = 30, Format = VideoEncodingFormat.MPEG4 };
        }

        /// <summary>Checks that the installed opener is returned and that none is installed after clearing it.</summary>
        [Test]
        public void Opener_RoundTrips()
        {
            var opener = new RecordingOpener();

            FFmpegOutputFiles.Opener = opener;
            Assert.That(FFmpegOutputFiles.Opener, Is.SameAs(opener));

            FFmpegOutputFiles.Opener = null;
            Assert.That(FFmpegOutputFiles.Opener, Is.Null);
        }

        /// <summary>Checks that the encoder does not fall back to opening a file itself while no opener is installed.</summary>
        [Test]
        public void EncoderOpen_WithoutOpener_Throws()
        {
            FFmpegOutputFiles.Opener = null;
            using var encoder = new FFmpegVideoEncoder(Options());

            var error = Assert.Throws<InvalidOperationException>(() => encoder.Open("output.mkv", CancellationToken.None));

            Assert.That(error!.Message, Does.Contain(nameof(FFmpegOutputFiles.Opener)));
        }

        /// <summary>Checks that the explicit-opener overload rejects a null opener and still validates the path before opening.</summary>
        [Test]
        public void EncoderOpen_ExplicitOpener_ValidatesArguments()
        {
            var opener = new RecordingOpener();
            using var encoder = new FFmpegVideoEncoder(Options());

            Assert.Throws<ArgumentNullException>(() => encoder.Open("output.mkv", null!, CancellationToken.None));
            Assert.Throws<ArgumentException>(() => encoder.Open("http://example.invalid/out.mkv", opener, CancellationToken.None));
            Assert.That(opener.Paths, Is.Empty);
        }

        /// <summary>Checks that a camera recording session cannot start while no opener is installed, before its worker starts.</summary>
        [Test]
        public void EncodeSession_WithoutOpener_Throws()
        {
            FFmpegOutputFiles.Opener = null;

            Assert.Throws<InvalidOperationException>(() => new VideoEncodeSession("output.mkv", Options(), 2, CancellationToken.None));
            Assert.Throws<ArgumentNullException>(() =>
                new VideoEncodeSession("output.mkv", null!, Options(), 2, CapturePixelLayout.Rgba32, CancellationToken.None));
        }

        /// <summary>Records the paths it is asked to create and returns in-memory streams.</summary>
        internal sealed class RecordingOpener : IFFmpegOutputFileOpener
        {
            /// <summary>Gets the paths passed to <see cref="OpenWrite"/>.</summary>
            public List<string> Paths { get; } = new List<string>();

            /// <summary>Gets the streams returned by <see cref="OpenWrite"/>.</summary>
            public List<Stream> Streams { get; } = new List<Stream>();

            /// <summary>Gets or sets whether the returned streams refuse seeking.</summary>
            public bool NonSeekable { get; set; }

            /// <summary>Records the path and returns a new in-memory stream.</summary>
            /// <param name="path">The full output path.</param>
            /// <returns>A writable stream, seekable unless <see cref="NonSeekable"/> is set.</returns>
            public Stream OpenWrite(string path)
            {
                Paths.Add(path);
                var stream = NonSeekable ? new NonSeekableStream() : new MemoryStream();
                Streams.Add(stream);
                return stream;
            }
        }

        /// <summary>An in-memory stream that cannot seek, like a pipe.</summary>
        private sealed class NonSeekableStream : MemoryStream
        {
            /// <summary>Gets false, because the stream cannot seek.</summary>
            public override bool CanSeek => false;
        }
    }
}
