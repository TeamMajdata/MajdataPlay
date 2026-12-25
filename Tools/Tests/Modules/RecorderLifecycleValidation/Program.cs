#nullable enable
using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
using MajdataPlay.Recording;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.Tests.RecorderLifecycleValidation
{
    /// <summary>Exercises production recording lifecycle and file ownership without native media services.</summary>
    internal static class Program
    {
        /// <summary>Counts completed assertions.</summary>
        private static int s_assertions;

        /// <summary>Runs each isolated recording case after resetting in-memory fixtures.</summary>
        /// <returns>Zero if all cases pass, or one after a regression.</returns>
        private static async Task<int> Main()
        {
            var tests = new (string Name, Func<Task> Run)[]
            {
                ("successful output removes temporary sources", TestSuccessAsync),
                ("slow move keeps the player loop responsive and gates restart", () => TestSaveGateAsync(false)),
                ("provider copy and cleanup stay off the player loop", () => TestSaveGateAsync(true)),
                ("a replacement recorder keeps the previous save pending", TestReplacementDuringSaveAsync),
                ("only the latest pending request observes startup failure", TestReplacedRestartAsync),
                ("dispose cancels a deferred restart without losing the file", TestDisposeDuringSaveAsync),
                ("mux delays audio by the measured playback delay", TestPlaybackDelayAsync),
                ("one gain covers the last peak and resets on restart", TestAudioGainAsync),
                ("drain read failure waits for video and retains sources", TestReadFailureAsync),
                ("drain write failure is observed", TestWriteFailureAsync),
                ("mux failure preserves video fallback and PCM", TestMuxFallbackAsync),
                ("mux and fallback move failures retain both sources", TestMuxAndMoveFailureAsync),
                ("output move failure retains recoverable sources", TestMoveFailureAsync),
                ("video finalization failure closes audio and retains sources", TestVideoStopFailureAsync),
                ("one failed take has one observed shutdown", TestSingleFailureAsync),
                ("audio stop failure still finalizes video and drain", TestAudioStopFailureAsync),
                ("path creation failure restores idle and permits retry", TestPathFailureAsync),
                ("capturer start failure closes PCM and permits retry", TestStartFailureAsync),
                ("Dispose waits for output before releasing owned audio", TestDisposeAsync),
                ("LateUpdate detects drain failure", TestUnexpectedDrainFailureAsync)
            };
            var failed = 0;
            foreach (var test in tests)
            {
                TestStorage.Reset();
                try
                {
                    await test.Run().WaitAsync(TimeSpan.FromSeconds(5));
                    Console.WriteLine($"PASS {test.Name}");
                }
                catch (Exception exception)
                {
                    failed++;
                    Console.Error.WriteLine($"FAIL {test.Name}: {exception}");
                }
            }
            var marker = failed == 0 ? "RECORDER_LIFECYCLE_VALIDATION_PASSED" : "RECORDER_LIFECYCLE_VALIDATION_FAILED";
            Console.WriteLine($"{marker} ({tests.Length - failed} passed, {failed} failed, {s_assertions} assertions)");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>Queues captured continuations until the simulated player loop advances.</summary>
        private sealed class PlayerLoop : SynchronizationContext
        {
            /// <summary>Holds work explicitly marshalled back to the simulated player thread.</summary>
            private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _work = new();

            /// <inheritdoc/>
            public override void Post(SendOrPostCallback d, object? state)
            {
                _work.Enqueue((d, state));
            }

            /// <summary>Pumps callbacks without dispatching them on worker threads.</summary>
            /// <param name="done">Whether the expected operation completed.</param>
            /// <exception cref="TimeoutException">The recorder did not make progress.</exception>
            public void PumpUntil(Func<bool> done)
            {
                var clock = Stopwatch.StartNew();
                while (!done())
                {
                    if (clock.Elapsed > TimeSpan.FromSeconds(3))
                    {
                        throw new TimeoutException("The player loop was unable to advance.");
                    }
                    if (_work.TryDequeue(out var work))
                    {
                        work.Callback(work.State);
                    }
                    else
                    {
                        Thread.Sleep(1);
                    }
                }
            }
        }

        /// <summary>Pauses the real output worker and makes the player loop handle unrelated work while saving.</summary>
        /// <param name="crossProvider">Whether final transfer uses copy and delete instead of a move.</param>
        /// <returns>Completion after two non-overlapping recordings have been published.</returns>
        private static async Task TestSaveGateAsync(bool crossProvider)
        {
            var fixture = CreateFixture();
            await fixture.Recorder.StartRecordAsync();
            await fixture.Audio.ReadReached.Task;
            using var transferring = new ManualResetEventSlim();
            using var proceed = new ManualResetEventSlim();
            var main = Environment.CurrentManagedThreadId;
            var operations = new ConcurrentQueue<(string Name, int Thread)>();
            var target = crossProvider ? "copy" : "move";
            if (crossProvider)
            {
                TestStorage.OutputProvider = new object();
            }
            TestStorage.FileOperation = name =>
            {
                operations.Enqueue((name, Environment.CurrentManagedThreadId));
                if (name == target)
                {
                    transferring.Set();
                    if (Environment.CurrentManagedThreadId == main || !proceed.Wait(TimeSpan.FromSeconds(3)))
                    {
                        throw new InvalidOperationException("Output transfer blocked the player loop.");
                    }
                }
            };
            var previous = SynchronizationContext.Current;
            var loop = new PlayerLoop();
            SynchronizationContext.SetSynchronizationContext(loop);
            try
            {
                var save = fixture.Recorder.StopRecordAsync();
                var repeated = fixture.Recorder.StopRecordAsync();
                loop.PumpUntil(() => transferring.IsSet);
                var frame = false;
                loop.Post(_ => frame = true, null);
                loop.PumpUntil(() => frame);
                Assert(!save.IsCompleted && !repeated.IsCompleted, "Neither stop may finish before transfer.");
                Assert(!FFmpegRecorder.PendingSave.IsCompleted, "Scene navigation must wait for the final transfer.");
                Assert(OutputFiles().Length == 0 && TemporaryFiles().Length == 3, "Capture inputs remain until publication.");
                Assert(fixture.Capturer.StopCalls == 1 && TestStorage.MuxCalls == 1, "Repeated stops must share the save.");
                fixture.Recorder.SetOutputName("next-song");
                var next = fixture.Recorder.StartRecordAsync();
                Assert(!next.IsCompleted && fixture.Audio.StartCalls == 1, "A restart must wait for the saved file.");
                proceed.Set();
                loop.PumpUntil(() => save.IsCompleted && repeated.IsCompleted && next.IsCompleted);
                Assert(save.IsCompletedSuccessfully && repeated.IsCompletedSuccessfully && next.IsCompletedSuccessfully,
                    "Both stop callers and the next start must finish.");
                Assert(fixture.Audio.StartCalls == 2 && fixture.Recorder.IsRecording, "The next take must start exactly once.");
                Assert(OutputFiles().Single().Contains("fixture-song", StringComparison.Ordinal), "The output must keep its original name.");
                Assert(operations.All(op => op.Thread != main), "Mux, move, copy and delete must all stay off the player thread.");
                Assert(operations.Count(op => op.Name == "delete") == (crossProvider ? 3 : 2), "Cleanup must finish before restart.");
            }
            finally
            {
                proceed.Set();
                TestStorage.FileOperation = null;
                SynchronizationContext.SetSynchronizationContext(previous);
            }
            await fixture.Recorder.StopRecordAsync();
            Assert(OutputFiles().Length == 2 && TemporaryFiles().Length == 0, "Both files must be saved independently.");
        }

        /// <summary>Checks that rebuilding the recorder cannot release a waiting screen or start an unwanted take.</summary>
        /// <returns>Completion of the previous output and the replacement's stop request.</returns>
        private static async Task TestReplacementDuringSaveAsync()
        {
            var previous = CreateFixture();
            await previous.Recorder.StartRecordAsync();
            previous.Capturer.StopGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            previous.Recorder.Dispose();
            var replacement = CreateFixture();
            var restart = replacement.Recorder.StartRecordAsync();
            var stop = replacement.Recorder.StopRecordAsync();
            var waitsForPrevious = !stop.IsCompleted && !restart.IsCompleted;
            previous.Capturer.StopGate.SetResult(true);
            await Task.WhenAll(previous.Audio.Disposed.Task, restart, stop);
            Assert(waitsForPrevious, "Stopping a replacement must still wait for the previous output.");
            Assert(replacement.Audio.StartCalls == 0, "The replacement must not start after a stop request.");
            Assert(OutputFiles().Length == 1 && TemporaryFiles().Length == 0, "Only the previous take should be saved.");
        }

        /// <summary>Checks a new start after canceling a pending one during the same file transfer.</summary>
        /// <returns>Completion of the old stop and both start callers.</returns>
        private static async Task TestReplacedRestartAsync()
        {
            var fixture = CreateFixture();
            await fixture.Recorder.StartRecordAsync();
            var previous = SynchronizationContext.Current;
            var loop = new PlayerLoop();
            SynchronizationContext.SetSynchronizationContext(loop);
            try
            {
                fixture.Capturer.StopGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var save = fixture.Recorder.StopRecordAsync();
                var withdrawn = fixture.Recorder.StartRecordAsync();
                var stop = fixture.Recorder.StopRecordAsync();
                var requested = fixture.Recorder.StartRecordAsync();
                var error = new InvalidOperationException("Second take failed to start.");
                fixture.Capturer.StartFailure = error;
                fixture.Capturer.StopGate.SetResult(true);
                loop.PumpUntil(() => save.IsCompleted && withdrawn.IsCompleted && stop.IsCompleted && requested.IsCompleted);
                Assert(save.IsCompletedSuccessfully && stop.IsCompletedSuccessfully, "Both stops must wait for the original take.");
                Assert(withdrawn.IsCompletedSuccessfully, "An earlier request must not consume the newer start.");
                await ExpectExceptionAsync(requested, error);
                Assert(!fixture.Recorder.IsRecording, "The failed start must leave the recorder idle.");
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }

        /// <summary>Checks that a request waiting for an earlier recording cannot reopen a disposed recorder.</summary>
        /// <returns>Completion of the canceled restart and disposal.</returns>
        private static async Task TestDisposeDuringSaveAsync()
        {
            var fixture = CreateFixture();
            await fixture.Recorder.StartRecordAsync();
            fixture.Capturer.StopGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var saving = fixture.Recorder.StopRecordAsync();
            var start = fixture.Recorder.StartRecordAsync();
            Assert(!start.IsCompleted, "The restart must yield while the video trailer is pending.");
            fixture.Recorder.Dispose();
            fixture.Capturer.StopGate.SetResult(true);
            await Task.WhenAll(start, saving, fixture.Audio.Disposed.Task);
            Assert(fixture.Audio.StartCalls == 1 && OutputFiles().Length == 1, "Disposal must preserve only the original take.");
        }

        /// <summary>Checks normal start, audio drain, mux, output move, and cleanup.</summary>
        private static async Task TestSuccessAsync()
        {
            var fixture = CreateFixture();
            await fixture.Recorder.StartRecordAsync();
            await fixture.Audio.ReadReached.Task;
            Assert(fixture.Recorder.IsRecording, "Start must enter Recording.");
            Assert(fixture.Audio.StartCalls == 1, "Audio must begin with the capturer Started event.");
            await fixture.Recorder.StopRecordAsync();
            Assert(!fixture.Recorder.IsRecording, "Stop must leave Recording.");
            Assert(fixture.Capturer.StopCalls == 1 && fixture.Audio.StopCalls == 1, "Both sources must stop once.");
            Assert(TestStorage.MuxCalls == 1 && OutputFiles().Length == 1, "One combined output must be written.");
            Assert(TemporaryFiles().Length == 0, "Successful output must remove every temporary source.");
            Assert(TestStorage.MuxAudioGain == 1f, "Quiet recordings must not be boosted.");
        }

        /// <summary>Checks both channels, nonfinite samples, final drain, reuse and explicit recording mute.</summary>
        private static async Task TestAudioGainAsync()
        {
            var fixture = CreateFixture(0.5f);
            fixture.Audio.FinalFrame = new[] { float.NaN, -1.7f };
            await fixture.Recorder.StartRecordAsync();
            await fixture.Audio.ReadReached.Task;
            await fixture.Recorder.StopRecordAsync();
            Assert(TestStorage.MuxAudioGain == 0.25f, "The final negative peak must protect the entire recording.");
            var bytes = TestStorage.Files[OutputFiles().Single()].ToArray();
            Assert(BitConverter.ToSingle(bytes, 1) == 0.25f, "The drain must keep the original float level.");
            Assert(BitConverter.ToSingle(bytes, 9) == 0f, "A nonfinite input must become silence.");
            Assert(BitConverter.ToSingle(bytes, 13) == -1.7f, "Over-range peaks must survive until muxing.");

            fixture.Audio.FinalFrame = new[] { float.PositiveInfinity, 0f };
            await fixture.Recorder.StartRecordAsync();
            await fixture.Recorder.StopRecordAsync();
            Assert(TestStorage.MuxAudioGain == 0.5f, "A restart must clear the previous peak.");

            var muted = CreateFixture(0f);
            await muted.Recorder.StartRecordAsync();
            await muted.Recorder.StopRecordAsync();
            Assert(TestStorage.MuxAudioGain == 0f, "Zero recording gain must stay muted.");
        }

        /// <summary>Checks that the audio is placed on the video timeline where the audio recorder reports it was played.</summary>
        private static async Task TestPlaybackDelayAsync()
        {
            var fixture = CreateFixture();
            var playbackDelay = TimeSpan.FromMilliseconds(47.5);
            await fixture.Recorder.StartRecordAsync();
            await fixture.Audio.ReadReached.Task;
            fixture.Audio.PlaybackDelay = playbackDelay;
            await fixture.Recorder.StopRecordAsync();
            Assert(TestStorage.MuxCalls == 1, "One combined output must be written.");
            Assert(TestStorage.MuxAudioDelay == playbackDelay, "The muxer must delay the audio by the playback delay measured after Stop.");
            Assert(MajDebug.Messages.Any(message => message.Contains("delayed by 47.5 ms", StringComparison.Ordinal)),
                "The saved output must log the applied audio delay.");
        }

        /// <summary>Checks that drain errors propagate and another source's finalization is still awaited.</summary>
        private static async Task TestReadFailureAsync()
        {
            var fixture = CreateFixture();
            var error = new IOException("simulated PCM read failure");
            fixture.Audio.ReadFailure = error;
            fixture.Capturer.StopGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await fixture.Recorder.StartRecordAsync();
            await fixture.Audio.ReadReached.Task;
            var stop = fixture.Recorder.StopRecordAsync();
            Assert(!stop.IsCompleted && fixture.Capturer.StopCalls == 1, "Video must be stopped and awaited after an audio drain failure.");
            fixture.Capturer.StopGate.SetResult(true);
            await ExpectExceptionAsync(stop, error);
            AssertRecoverableSources();
            Assert(TestStorage.MuxCalls == 0, "A failed PCM drain must not silently mux truncated audio.");
        }

        /// <summary>Checks that disk writes fail the actual single-layer background task.</summary>
        private static async Task TestWriteFailureAsync()
        {
            var fixture = CreateFixture();
            var error = new IOException("simulated PCM disk full");
            TestStorage.AudioWriteFailure = error;
            await fixture.Recorder.StartRecordAsync();
            await fixture.Audio.ReadReached.Task;
            await ExpectExceptionAsync(fixture.Recorder.StopRecordAsync(), error);
            AssertRecoverableSources();
            Assert(TestStorage.MuxCalls == 0, "A PCM write error must propagate before muxing.");
        }

        /// <summary>Checks the documented video-only fallback while keeping PCM for recovery.</summary>
        private static async Task TestMuxFallbackAsync()
        {
            var fixture = CreateFixture();
            var error = new InvalidOperationException("simulated mux failure");
            TestStorage.MuxFailure = error;
            await fixture.Recorder.StartRecordAsync();
            await ExpectExceptionAsync(fixture.Recorder.StopRecordAsync(), error);
            Assert(OutputFiles().Single().EndsWith("_video-only.mkv", StringComparison.Ordinal), "Mux failure must preserve a video-only output when moving works.");
            Assert(TemporaryFiles().Single().EndsWith(".audio.pcm", StringComparison.Ordinal), "Failed muxing must preserve PCM for recovery.");
        }

        /// <summary>Checks that failed fallback storage does not delete the original recordings.</summary>
        private static async Task TestMuxAndMoveFailureAsync()
        {
            var fixture = CreateFixture();
            var error = new InvalidOperationException("simulated mux failure");
            TestStorage.MuxFailure = error;
            TestStorage.MoveFailure = new IOException("simulated disconnected output device");
            await fixture.Recorder.StartRecordAsync();
            await ExpectExceptionAsync(fixture.Recorder.StopRecordAsync(), error);
            AssertRecoverableSources();
            Assert(OutputFiles().Length == 0, "A disconnected output device must not invent a saved result.");
            Assert(MajDebug.Messages.Any(message => message.Contains(".video.mkv", StringComparison.Ordinal)
                && message.Contains(".audio.pcm", StringComparison.Ordinal)), "Failure logs must identify both recoverable source paths.");
        }

        /// <summary>Checks source retention when muxing worked but moving the result failed.</summary>
        private static async Task TestMoveFailureAsync()
        {
            var fixture = CreateFixture();
            var error = new IOException("simulated read-only output directory");
            TestStorage.MoveFailure = error;
            await fixture.Recorder.StartRecordAsync();
            await ExpectExceptionAsync(fixture.Recorder.StopRecordAsync(), error);
            AssertRecoverableSources();
            Assert(TestStorage.MuxCalls == 1 && OutputFiles().Length == 0, "A successful mux must not erase its sources when output transfer failed.");
            Assert(TemporaryFiles().Any(path => path.EndsWith(".muxed.mp4", StringComparison.Ordinal)),
                "A failed transfer must retain the finished MP4 for recovery.");
        }

        /// <summary>Checks that video finalization failure still closes the PCM worker.</summary>
        private static async Task TestVideoStopFailureAsync()
        {
            var fixture = CreateFixture();
            var error = new IOException("simulated video trailer failure");
            fixture.Capturer.StopFailure = error;
            await fixture.Recorder.StartRecordAsync();
            await ExpectExceptionAsync(fixture.Recorder.StopRecordAsync(), error);
            AssertRecoverableSources();
            Assert(!fixture.Audio.IsRecording && !fixture.Recorder.IsRecording, "A failed video trailer must not leave the audio source running.");
        }

        /// <summary>Simulates a source terminating before result navigation and settings disposal.</summary>
        /// <returns>Completion of the failed save, idle notifications and subsequent release.</returns>
        private static async Task TestSingleFailureAsync()
        {
            var fixture = CreateFixture();
            var failure = new InvalidOperationException("simulated surface output failure");
            fixture.Capturer.StopFailure = failure;
            fixture.Capturer.StopGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await fixture.Recorder.StartRecordAsync();
            fixture.Recorder.StopRecord();
            var first = fixture.Recorder.StopRecordAsync();
            var second = fixture.Recorder.StopRecordAsync();
            fixture.Capturer.StopGate.SetResult(true);
            await ExpectExceptionAsync(first, failure);
            await ExpectExceptionAsync(second, failure);
            await FFmpegRecorder.PendingSave;
            Assert(ReferenceEquals(first, second), "Concurrent stops must share one observed task.");
            Assert(fixture.Recorder.StopRecordAsync().IsCompletedSuccessfully, "An idle stop cannot rethrow an old error.");
            Assert(fixture.Recorder.LastSaveFailed, "The results screen must still be able to show a failure.");
            Assert(fixture.Capturer.StopCalls == 1, "Repeated stops must not close the failed source twice.");
            fixture.Capturer.StopFailure = null;
            fixture.Recorder.SetOutputName("next-take");
            await fixture.Recorder.StartRecordAsync();
            Assert(!fixture.Recorder.LastSaveFailed, "A new capture must not inherit the previous error.");
            await fixture.Recorder.StopRecordAsync();
            fixture.Recorder.Dispose();
            await fixture.Audio.Disposed.Task;
            Assert(fixture.Capturer.StopCalls == 2, "Each take must close exactly once.");
            Assert(MajDebug.Messages.Count(message => message.Contains(failure.Message, StringComparison.Ordinal)) == 1,
                "Stop, result navigation and disposal must report the original exception only once.");
        }

        /// <summary>Checks that audio Stop failure cannot bypass camera stop or drain cancellation.</summary>
        private static async Task TestAudioStopFailureAsync()
        {
            var fixture = CreateFixture();
            var error = new InvalidOperationException("simulated audio source stop failure");
            fixture.Audio.StopFailure = error;
            await fixture.Recorder.StartRecordAsync();
            await ExpectExceptionAsync(fixture.Recorder.StopRecordAsync(), error);
            Assert(fixture.Capturer.StopCalls == 1, "Video must stop even when audio Stop throws.");
            AssertRecoverableSources();
            Assert(!fixture.Recorder.IsRecording, "Cleanup failure must restore Idle.");
        }

        /// <summary>Checks that failure before creating capture files cannot leave Starting latched.</summary>
        private static async Task TestPathFailureAsync()
        {
            var fixture = CreateFixture();
            var error = new IOException("simulated temporary directory initialization failure");
            TestStorage.PathFailure = error;
            await ExpectExceptionAsync(fixture.Recorder.StartRecordAsync(), error);
            Assert(!fixture.Recorder.IsRecording, "Path creation failure must restore Idle.");
            TestStorage.PathFailure = null;
            await fixture.Recorder.StartRecordAsync();
            Assert(fixture.Recorder.IsRecording, "A failed path creation must permit a later retry.");
            await fixture.Recorder.StopRecordAsync();
        }

        /// <summary>Checks ownership cleanup after the capturer rejects initialization.</summary>
        private static async Task TestStartFailureAsync()
        {
            var fixture = CreateFixture();
            var error = new NotSupportedException("simulated unavailable encoder");
            fixture.Capturer.StartFailure = error;
            await ExpectExceptionAsync(fixture.Recorder.StartRecordAsync(), error);
            Assert(!fixture.Recorder.IsRecording && TemporaryFiles().Length == 0, "Start failure must close and remove unrecorded files.");
            fixture.Capturer.StartFailure = null;
            await fixture.Recorder.StartRecordAsync();
            await fixture.Recorder.StopRecordAsync();
            Assert(OutputFiles().Length == 1, "A rejected start must permit a successful retry.");
        }

        /// <summary>Checks that asynchronous Dispose waits for pending video before releasing audio.</summary>
        private static async Task TestDisposeAsync()
        {
            var fixture = CreateFixture();
            fixture.Capturer.StopGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await fixture.Recorder.StartRecordAsync();
            fixture.Recorder.Dispose();
            fixture.Recorder.Dispose();
            Assert(!fixture.Audio.Disposed.Task.IsCompleted, "Owned audio must outlive pending video finalization.");
            Assert(!fixture.Recorder.IsConnected, "Dispose must close the public connection immediately.");
            fixture.Capturer.StopGate.SetResult(true);
            await fixture.Audio.Disposed.Task;
            Assert(fixture.Capturer.StopCalls == 1, "Repeated Dispose must not duplicate source shutdown.");
            Assert(OutputFiles().Length == 1 && TemporaryFiles().Length == 0, "Dispose must finish output before releasing owned audio.");
        }

        /// <summary>Checks that polling notices a background source failure without another explicit stop call.</summary>
        private static async Task TestUnexpectedDrainFailureAsync()
        {
            var fixture = CreateFixture();
            fixture.Audio.ReadFailure = new IOException("simulated background PCM failure");
            await fixture.Recorder.StartRecordAsync();
            await fixture.Audio.ReadReached.Task;
            while (fixture.Recorder.IsRecording)
            {
                fixture.Recorder.OnLateUpdate();
                await Task.Yield();
            }
            fixture.Recorder.Dispose();
            await fixture.Audio.Disposed.Task;
            Assert(fixture.Capturer.StopCalls == 1, "LateUpdate must stop video when the audio drain faults.");
            Assert(MajDebug.Messages.Count(message => message.Contains("simulated background PCM failure", StringComparison.Ordinal)) == 1,
                "Disposing an unexpectedly stopped take must not repeat its fault.");
            AssertRecoverableSources();
        }

        /// <summary>Creates one production recorder with narrow in-memory source substitutes.</summary>
        /// <param name="gain">Optional recording gain, or null to exercise the original constructor.</param>
        /// <returns>The production recorder and its controllable sources.</returns>
        private static Fixture CreateFixture(float? gain = null)
        {
            var capturer = new FFmpegCameraCapturer();
            var audio = new TestAudioRecorder();
            var recorder = gain.HasValue
                ? new FFmpegRecorder(capturer, audio, MediaContainerFormat.MP4, gain.Value)
                : new FFmpegRecorder(capturer, audio, MediaContainerFormat.MP4);
            recorder.SetOutputName("fixture-song");
            return new Fixture(recorder, capturer, audio);
        }

        /// <summary>Lists only fixture output file paths.</summary>
        /// <returns>The saved output paths.</returns>
        private static string[] OutputFiles()
        {
            return TestStorage.Files.Keys.Where(path => path.StartsWith("/fixture/output", StringComparison.Ordinal)).ToArray();
        }

        /// <summary>Lists only fixture temporary file paths.</summary>
        /// <returns>The remaining temporary paths.</returns>
        private static string[] TemporaryFiles()
        {
            return TestStorage.Files.Keys.Where(path => path.StartsWith("/fixture/temp", StringComparison.Ordinal)).ToArray();
        }

        /// <summary>Checks that failed output retains closed and recoverable source files.</summary>
        private static void AssertRecoverableSources()
        {
            var temporary = TemporaryFiles();
            Assert(temporary.Any(path => path.EndsWith(".video.mkv", StringComparison.Ordinal)), "The recoverable video source must remain.");
            Assert(temporary.Any(path => path.EndsWith(".audio.pcm", StringComparison.Ordinal)), "The recoverable PCM source must remain.");
            Assert(temporary.All(path => TestStorage.Files[path].Closed), "Finalization must close every source before reporting failure.");
        }

        /// <summary>Checks that cleanup reports the original source or output failure.</summary>
        /// <param name="operation">The production lifecycle operation.</param>
        /// <param name="expected">The original failure object.</param>
        /// <returns>A task completing after the expected error is observed.</returns>
        private static async Task ExpectExceptionAsync(Task operation, Exception expected)
        {
            try
            {
                await operation;
            }
            catch (Exception exception)
            {
                Assert(ReferenceEquals(exception, expected), "The original failure must reach the caller.");
                return;
            }
            throw new InvalidOperationException("The expected recording failure was swallowed.");
        }

        /// <summary>Counts and enforces one lifecycle condition.</summary>
        /// <param name="condition">Whether the check passed.</param>
        /// <param name="message">The failure explanation.</param>
        private static void Assert(bool condition, string message)
        {
            s_assertions++;
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>Retains the production recorder and independent source substitutes.</summary>
        /// <param name="Recorder">The production wrapper.</param>
        /// <param name="Capturer">The controlled camera source.</param>
        /// <param name="Audio">The controlled PCM source.</param>
        private sealed record Fixture(FFmpegRecorder Recorder, FFmpegCameraCapturer Capturer, TestAudioRecorder Audio);
    }
}
