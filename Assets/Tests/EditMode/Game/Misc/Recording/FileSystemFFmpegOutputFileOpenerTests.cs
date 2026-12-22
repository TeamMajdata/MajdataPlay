using System.IO;
using MajdataPlay.FFmpeg;
using MajdataPlay.Recording;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Recording
{
    /// <summary>Verifies that <see cref="FileSystemFFmpegOutputFileOpener"/> creates the FFmpeg plugin's output through the game's storage layer.</summary>
    public class FileSystemFFmpegOutputFileOpenerTests
    {
        /// <summary>The FFmpeg output opener before the test.</summary>
        private IFFmpegOutputFileOpener? _opener;

        /// <summary>Remembers the global opener that the tests change.</summary>
        [SetUp]
        public void SetUp()
        {
            _opener = FFmpegOutputFiles.Opener;
        }

        /// <summary>Restores the global opener.</summary>
        [TearDown]
        public void TearDown()
        {
            FFmpegOutputFiles.Opener = _opener;
        }

        /// <summary>Checks that the Editor installs the game's opener when it loads, before any recording can start.</summary>
        [Test]
        public void EditorLoad_InstallsOpener()
        {
            Assert.That(FFmpegOutputFiles.Opener, Is.SameAs(FileSystemFFmpegOutputFileOpener.Instance));
        }

        /// <summary>Checks that installing the opener replaces a missing one.</summary>
        [Test]
        public void Install_SetsOpener()
        {
            FFmpegOutputFiles.Opener = null;

            FileSystemFFmpegOutputFileOpener.Install();

            Assert.That(FFmpegOutputFiles.Opener, Is.SameAs(FileSystemFFmpegOutputFileOpener.Instance));
        }

        /// <summary>Checks that the opener creates a new writable, seekable file and never overwrites an existing one.</summary>
        [Test]
        public void OpenWrite_CreatesNewFileWithoutOverwriting()
        {
            using var directory = new TemporaryDirectory();
            var path = Path.Combine(directory.Location, "capture.mkv");

            using (var stream = FileSystemFFmpegOutputFileOpener.Instance.OpenWrite(path))
            {
                Assert.That(stream.CanWrite && stream.CanSeek, Is.True);
                stream.WriteByte(42);
            }

            Assert.Throws<IOException>(() => FileSystemFFmpegOutputFileOpener.Instance.OpenWrite(path).Dispose());
            Assert.That(directory.Directory.FindFile("capture.mkv")!.ReadAllBytes(), Is.EqualTo(new byte[] { 42 }));
        }
    }
}
