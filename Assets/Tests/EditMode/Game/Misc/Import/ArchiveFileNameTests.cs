#nullable enable
using MajdataPlay.Import;
using NUnit.Framework;

namespace MajdataPlay.Tests.Import
{
    /// <summary>Verifies the local names given to archives opened from other apps.</summary>
    public sealed class ArchiveFileNameTests
    {
        /// <summary>Checks that every reported name becomes one safe archive file name.</summary>
        /// <param name="displayName">The name reported by the source app.</param>
        /// <param name="expected">The expected local file name.</param>
        [TestCase("Song.zip", "Song.zip")]
        [TestCase("Song.ADX", "Song.ADX")]
        [TestCase("My Song v1.2", "My Song v1.2.zip")]
        [TestCase("primary:Download/Song.zip", "Song.zip")]
        [TestCase("..\\..\\Song.zip", "Song.zip")]
        [TestCase("..", "Import.zip")]
        [TestCase("...zip", "Import.zip")]
        [TestCase(".zip", "Import.zip")]
        [TestCase("folder/", "Import.zip")]
        [TestCase("", "Import.zip")]
        [TestCase(null, "Import.zip")]
        public void FromDisplayName_ReturnsSafeArchiveName(string? displayName, string expected)
        {
            Assert.That(ArchiveFileName.FromDisplayName(displayName), Is.EqualTo(expected));
        }
    }
}
