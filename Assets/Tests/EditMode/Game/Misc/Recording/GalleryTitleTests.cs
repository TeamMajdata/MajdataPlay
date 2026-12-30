using MajdataPlay.Recording;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Recording
{
    /// <summary>Tests <see cref="GalleryTitle"/>.</summary>
    public sealed class GalleryTitleTests
    {
        /// <summary>Checks that only the extension and the characters that the gallery rejects change.</summary>
        /// <param name="fileName">The file name of a recording.</param>
        /// <param name="expected">The expected title.</param>
        [TestCase("Song_2026-12-28_00_00_00.mp4", "Song_2026-12-28_00_00_00")]
        [TestCase("曲名 [DX].v2_2026.mkv", "曲名 _DX_.v2_2026")]
        [TestCase("Don't {stop}`_1.mp4", "Don_t _stop___1")]
        [TestCase("a:b*c?d\"e<f>g|h_1.mp4", "a_b_c_d_e_f_g_h_1")]
        [TestCase("a/b\\c", "a_b_c")]
        public void FromFileName_ReplacesRejectedCharacters(string fileName, string expected)
        {
            Assert.That(GalleryTitle.FromFileName(fileName), Is.EqualTo(expected));
        }
    }
}
