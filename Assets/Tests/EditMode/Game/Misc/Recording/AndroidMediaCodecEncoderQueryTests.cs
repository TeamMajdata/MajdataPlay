using System;
using MajdataPlay.FFmpeg;
using MajdataPlay.Recording;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Recording
{
    /// <summary>Verifies how the game supplies Android MediaCodec encoder candidates to the FFmpeg plugin.</summary>
    public class AndroidMediaCodecEncoderQueryTests
    {
        /// <summary>The FFmpeg MediaCodec query before the test.</summary>
        private IFFmpegMediaCodecEncoderQuery? _query;

        /// <summary>Remembers the global query that the tests change.</summary>
        [SetUp]
        public void SetUp()
        {
            _query = FFmpegMediaCodec.EncoderQuery;
        }

        /// <summary>Restores the global query.</summary>
        [TearDown]
        public void TearDown()
        {
            FFmpegMediaCodec.EncoderQuery = _query;
        }

        /// <summary>Checks that installing makes the game's query the plugin's MediaCodec encoder query.</summary>
        [Test]
        public void Install_SetsQuery()
        {
            FFmpegMediaCodec.EncoderQuery = null;

            AndroidMediaCodecEncoderQuery.Install();

            Assert.That(FFmpegMediaCodec.EncoderQuery, Is.SameAs(AndroidMediaCodecEncoderQuery.Instance));
        }

        /// <summary>Checks that the Android capability query is unavailable outside an Android player.</summary>
        [Test]
        public void GetCandidates_OutsidePlayer_IsNotSupported()
        {
            Assert.Throws<PlatformNotSupportedException>(() =>
                AndroidMediaCodecEncoderQuery.Instance.GetCandidates("video/avc", 1920, 1088, 60, 8000000, false));
        }
    }
}
