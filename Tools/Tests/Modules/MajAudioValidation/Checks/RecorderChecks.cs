using System;
using MajAudioValidation.Support;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.OpenHarmony;

namespace MajAudioValidation.Checks
{
    /// <summary>Checks the recorder against the contract of <see cref="MajdataPlay.IO.IAudioRecorder"/>.</summary>
    internal static class RecorderChecks
    {
        /// <summary>A recording is independent of the master volume and starts at the first callback after the start.</summary>
        internal static void Capture()
        {
            const int Latency = 480;
            using var output = new OfflineOutput(Latency);
            using var effect = Samples.CreateEffect(output, 48000);
            using var recorder = OHAudioRecorder.Create(output.Engine, 1);
            Expect.Equal(48000, recorder.SampleRate, "The sample rate");
            Expect.Equal(2, recorder.Channels, "The channel count");
            Expect.True(!recorder.IsRecording && recorder.PlaybackDelay == TimeSpan.Zero, "A new recorder must be stopped");

            output.Engine.SetMasterVolume(0);
            effect.Play();
            output.Render(480);
            recorder.Start();
            recorder.Start();
            Expect.True(recorder.IsRecording, "The recorder must record");
            TestSignal.VerifySilence(output.Render(4800), 0, 4800, "At master volume zero");
            recorder.Stop();
            recorder.Stop();
            Expect.True(!recorder.IsRecording, "The recorder must be stopped");
            output.Render(480);
            Expect.Near(Samples.Seconds(Latency), recorder.PlaybackDelay.TotalSeconds, 1e-6, "The delay until the first frame is heard");

            var captured = new float[4800 * 2 + 100];
            Expect.Equal(500, recorder.Read(captured.AsSpan(0, 501)), "A read into a buffer without room for the last frame");
            Expect.Equal(4800 * 2 - 500, recorder.Read(captured.AsSpan(500)), "The rest of the recording");
            Expect.Equal(0, recorder.Read(captured), "A read after the end");
            TestSignal.Verify(captured, 0, 4800, 480, 1, "The recording");

            recorder.Start();
            output.Render(480);
            Expect.Equal(960, recorder.Read(captured), "The second recording");
            TestSignal.Verify(captured, 0, 480, 480 + 4800 + 480, 1, "The second recording");
        }

        /// <summary>A reader that falls behind loses the newest audio, which is counted and reported.</summary>
        internal static void Overflow()
        {
            using var output = new OfflineOutput();
            using var effect = Samples.CreateEffect(output, 96000);
            using var recorder = OHAudioRecorder.Create(output.Engine, 1);
            recorder.Start();
            effect.Play();
            output.Render(48000 + 4800);
            Expect.Equal(4800L, recorder.DroppedFrames, "The lost frames");
            recorder.Stop();
            Expect.Equal(1, MajDebug.Count("Warning OHAudioRecorder: Incomplete audio"), "Warnings about lost audio");
            var captured = new float[48000 * 2];
            Expect.Equal(captured.Length, recorder.Read(captured), "The kept samples");
            TestSignal.Verify(captured, 0, 48000, 0, 1, "The kept audio");
        }

        /// <summary>Disposal, in both orders with the engine.</summary>
        internal static void Disposal()
        {
            using var output = new OfflineOutput();
            var recorder = OHAudioRecorder.Create(output.Engine, 1);
            using var other = OHAudioRecorder.Create(output.Engine, 1);
            recorder.Start();
            other.Start();
            output.Render(480);
            recorder.Dispose();
            recorder.Dispose();
            output.Render(480);
            Expect.True(!recorder.IsRecording && recorder.DroppedFrames == 0 && recorder.PlaybackDelay == TimeSpan.Zero, "The state after the disposal");
            Expect.Throws<ObjectDisposedException>(recorder.Start, "Starting a disposed recorder");
            Expect.Throws<ObjectDisposedException>(recorder.Stop, "Stopping a disposed recorder");
            Expect.Throws<ObjectDisposedException>(() => recorder.Read(new float[2]), "Reading a disposed recorder");

            var captured = new float[960 * 2];
            Expect.Equal(captured.Length, other.Read(captured), "Another recorder goes on");
            output.Dispose();
            Expect.Equal(0, other.Read(captured), "A read after the engine was released");
            Expect.True(!other.IsRecording, "Nothing records after the engine was released");
            other.Stop();
        }
    }
}
