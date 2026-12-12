using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Diagnostics
{
    /// <summary>Verifies how <see cref="MajDebugFFmpegLogSink"/> forwards FFmpeg plugin messages to <see cref="MajDebug"/>.</summary>
    public class MajDebugFFmpegLogSinkTests
    {
        /// <summary>The FFmpeg log sink before the test.</summary>
        private IFFmpegLogSink? _sink;

        /// <summary>Remembers the global sink that the tests change.</summary>
        [SetUp]
        public void SetUp()
        {
            _sink = FFmpegLog.Sink;
        }

        /// <summary>Restores the global sink.</summary>
        [TearDown]
        public void TearDown()
        {
            FFmpegLog.Sink = _sink;
        }

        /// <summary>Checks that every FFmpeg level maps to the MajDebug level of the same name.</summary>
        /// <param name="level">The FFmpeg plugin level.</param>
        /// <param name="expected">The expected MajDebug level.</param>
        [TestCase(FFmpegLogLevel.Debug, LogLevel.Debug)]
        [TestCase(FFmpegLogLevel.Info, LogLevel.Info)]
        [TestCase(FFmpegLogLevel.Warning, LogLevel.Warning)]
        [TestCase(FFmpegLogLevel.Error, LogLevel.Error)]
        public void ToLogLevel_MapsLevels(FFmpegLogLevel level, LogLevel expected)
        {
            Assert.That(MajDebugFFmpegLogSink.ToLogLevel(level), Is.EqualTo(expected));
        }

        /// <summary>Checks that an unknown level is written as an error rather than dropped.</summary>
        [Test]
        public void ToLogLevel_WritesUnknownLevelsAsErrors()
        {
            Assert.That(MajDebugFFmpegLogSink.ToLogLevel((FFmpegLogLevel)42), Is.EqualTo(LogLevel.Error));
        }

        /// <summary>Checks that the Editor installs the game's sink when it loads, before any FFmpeg code can log.</summary>
        [Test]
        public void EditorLoad_InstallsFFmpegSink()
        {
            Assert.That(FFmpegLog.Sink, Is.SameAs(MajDebugFFmpegLogSink.Instance));
        }

        /// <summary>Checks that installing the sink replaces the plugin's default sink.</summary>
        [Test]
        public void Install_SetsFFmpegSink()
        {
            FFmpegLog.Sink = null;
            MajDebugFFmpegLogSink.Install();

            Assert.That(FFmpegLog.Sink, Is.SameAs(MajDebugFFmpegLogSink.Instance));
        }

        /// <summary>Checks that the forwarded entries carry the FFmpeg tag that the game log used before the split.</summary>
        [Test]
        public void Tag_IsFFmpeg()
        {
            Assert.That(MajDebugFFmpegLogSink.Tag, Is.EqualTo("FFmpeg"));
        }
    }
}
