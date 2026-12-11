using System.Collections.Generic;
using MajdataPlay.FFmpeg;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Plugins.FFmpeg
{
    /// <summary>Verifies how <see cref="FFmpegLog"/> routes the plugin's log messages to the installed sink.</summary>
    public class FFmpegLogTests
    {
        /// <summary>The sink that was installed before the test.</summary>
        private IFFmpegLogSink? _sink;

        /// <summary>Remembers the installed sink, which an application in the same Editor may have installed when it loaded.</summary>
        [SetUp]
        public void SetUp()
        {
            _sink = FFmpegLog.Sink;
        }

        /// <summary>Restores the sink that was installed before the test.</summary>
        [TearDown]
        public void TearDown()
        {
            FFmpegLog.Sink = _sink;
        }

        /// <summary>Checks that each internal logging helper writes its message unchanged at its own level.</summary>
        [Test]
        public void Helpers_WriteMessagesAtTheirLevels()
        {
            var sink = new RecordingSink();
            FFmpegLog.Sink = sink;

            FFmpegLog.LogDebug("[Decoder] debug");
            FFmpegLog.LogInfo("[Player] info");
            FFmpegLog.LogWarning("[Interop] warning");
            FFmpegLog.LogError("[Session] error");

            Assert.That(sink.Entries, Is.EqualTo(new[]
            {
                (FFmpegLogLevel.Debug, "[Decoder] debug"),
                (FFmpegLogLevel.Info, "[Player] info"),
                (FFmpegLogLevel.Warning, "[Interop] warning"),
                (FFmpegLogLevel.Error, "[Session] error"),
            }));
        }

        /// <summary>Checks that the installed sink is returned and that setting null restores a default sink.</summary>
        [Test]
        public void Sink_SetNullRestoresDefault()
        {
            var sink = new RecordingSink();

            FFmpegLog.Sink = sink;
            Assert.That(FFmpegLog.Sink, Is.SameAs(sink));

            FFmpegLog.Sink = null;
            Assert.That(FFmpegLog.Sink, Is.Not.Null);
            Assert.That(FFmpegLog.Sink, Is.Not.SameAs(sink));
        }

        /// <summary>Records the messages that the plugin writes.</summary>
        private sealed class RecordingSink : IFFmpegLogSink
        {
            /// <summary>Gets the recorded messages in the order they were written.</summary>
            public List<(FFmpegLogLevel Level, string Message)> Entries { get; } = new();

            /// <summary>Records one message.</summary>
            /// <param name="level">The severity of the message.</param>
            /// <param name="message">The message text.</param>
            public void Log(FFmpegLogLevel level, string message)
            {
                Entries.Add((level, message));
            }
        }
    }
}
