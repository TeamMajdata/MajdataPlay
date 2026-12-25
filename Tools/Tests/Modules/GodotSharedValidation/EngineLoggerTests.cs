#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.GodotPlayer;
using NUnit.Framework;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Checks that engine errors reach the game log, which the source receives from Unity.</summary>
    public class EngineLoggerTests
    {
        /// <summary>The number of worker threads that report an error at the same time.</summary>
        private const int WorkerCount = 4;

        /// <summary>The log writer in place before the test.</summary>
        private TextWriter? _savedWriter;

        /// <summary>The writer that receives the logs of the test.</summary>
        private StringWriter _writer = null!;

        /// <summary>Replaces the log writer and starts forwarding.</summary>
        [SetUp]
        public void SetUp()
        {
            _savedWriter = PrivateMember.GetStaticField<TextWriter?>(typeof(MajDebug), "s_logWriter");
            MajDebug.SetLogWriter(new StringWriter(), false);
            MajDebug.FlushLog();
            _writer = new StringWriter();
            MajDebug.SetLogWriter(_writer, false);
            EngineLogger.Install();
        }

        /// <summary>Stops forwarding and restores the log writer.</summary>
        [TearDown]
        public void TearDown()
        {
            EngineLogger.Uninstall();
            MajDebug.SetLogWriter(new StringWriter(), false);
            MajDebug.FlushLog();
            MajDebug.SetLogWriter(_savedWriter, false);
        }

        /// <summary>Counts a text in the written log.</summary>
        /// <param name="text">The text to find.</param>
        /// <returns>The number of occurrences.</returns>
        private int CountWritten(string text)
        {
            return Regex.Matches(_writer.ToString(), Regex.Escape(text)).Count;
        }

        /// <summary>Checks the level, the text and the location of forwarded errors.</summary>
        [Test]
        public void EngineErrors_ReachTheLogOnceWithTheirLevel()
        {
            GD.PushError("engine-error-probe");
            GD.PushWarning("engine-warning-probe");
            // A second pass would write the entries again if printing them raised another engine message.
            MajDebug.FlushLog();
            MajDebug.FlushLog();

            Assert.That(CountWritten("[E]engine-error-probe"), Is.EqualTo(1));
            Assert.That(CountWritten("[W]engine-warning-probe"), Is.EqualTo(1));
            Assert.That(_writer.ToString(), Does.Contain("   at "));
        }

        /// <summary>Checks that an error raised inside the engine carries its explanation instead of the failed condition.</summary>
        [Test]
        public void NativeError_LogsItsRationale()
        {
            Assert.That(ResourceLoader.Load("res://missing_engine_logger_probe.tres"), Is.Null);
            MajDebug.FlushLog();

            Assert.That(_writer.ToString(), Does.Match(@"\[E\][^\n]*missing_engine_logger_probe\.tres"));
        }

        /// <summary>Checks that errors from several threads are all written.</summary>
        [Test]
        public void WorkerThreads_AreForwarded()
        {
            var threads = new System.Threading.Thread[WorkerCount];
            for (var i = 0; i < WorkerCount; i++)
            {
                var message = $"worker-probe-{i};";
                threads[i] = new System.Threading.Thread(() => GD.PushError(message));
                threads[i].Start();
            }
            foreach (var thread in threads)
            {
                thread.Join();
            }
            MajDebug.FlushLog();

            for (var i = 0; i < WorkerCount; i++)
            {
                Assert.That(CountWritten($"[E]worker-probe-{i};"), Is.EqualTo(1));
            }
        }

        /// <summary>Checks that the entries written by the game are not captured a second time.</summary>
        [Test]
        public void GameLogs_AreNotCapturedAgain()
        {
            MajDebug.LogError("Probe", "game-error-probe");
            MajDebug.FlushLog();
            MajDebug.FlushLog();

            Assert.That(CountWritten("game-error-probe"), Is.EqualTo(1));
        }

        /// <summary>Checks that nothing is queued after the logger was removed.</summary>
        [Test]
        public void Uninstall_StopsForwarding()
        {
            EngineLogger.Uninstall();

            GD.PushWarning("removed-logger-probe");
            MajDebug.FlushLog();

            Assert.That(CountWritten("removed-logger-probe"), Is.Zero);
        }
    }
}
