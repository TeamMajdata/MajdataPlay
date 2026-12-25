using System;
using System.Runtime.CompilerServices;
using MajAudioValidation.Support;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.OpenHarmony;

namespace MajAudioValidation.Checks
{
    /// <summary>Checks the binding of the library: layouts, errors, logs and what runs every frame.</summary>
    internal static class InterfaceChecks
    {
        /// <summary>The sizes that a 64-bit C compiler gives the structures of the header.</summary>
        internal static void StructureSizes()
        {
            Expect.Equal(24, Unsafe.SizeOf<OHAudioEngineConfig>(), nameof(OHAudioEngineConfig));
            Expect.Equal(80, Unsafe.SizeOf<OHAudioEngineStatus>(), nameof(OHAudioEngineStatus));
            Expect.Equal(96, Unsafe.SizeOf<OHAudioTrackInfo>(), nameof(OHAudioTrackInfo));
            Expect.Equal(24, Unsafe.SizeOf<OHAudioChannelConfig>(), nameof(OHAudioChannelConfig));
            Expect.Equal(16, Unsafe.SizeOf<OHAudioClip>(), nameof(OHAudioClip));
            Expect.Equal(16, Unsafe.SizeOf<OHAudioSequenceEvent>(), nameof(OHAudioSequenceEvent));
            Expect.Equal(48, Unsafe.SizeOf<OHAudioSequenceConfig>(), nameof(OHAudioSequenceConfig));
            Expect.Equal(32, Unsafe.SizeOf<OHAudioRecorderStatus>(), nameof(OHAudioRecorderStatus));
            Expect.Equal(OHAudioNative.ApiVersion, OHAudioNative.GetApiVersion(), "The interface version");
        }

        /// <summary>Data that is no audio file, and a device that this computer's library does not have.</summary>
        internal static void InvalidData()
        {
            using var output = new OfflineOutput();
            var text = new byte[4096];
            Array.Fill(text, (byte)'x');
            var failure = Expect.Throws<OHAudioException>(() => OHAudioSample.Create(output.Engine, text, false, false), "Loading text");
            Expect.Equal(OHAudioResult.Format, failure.Result, "The reason");
            Expect.Throws<OHAudioException>(() => OHAudioSample.Create(output.Engine, Array.Empty<byte>(), false, false), "Loading nothing");
            // The game falls back to Unity audio on this exception.
            Expect.Throws<OHAudioException>(() => OHAudioEngine.CreateForDevice(), "Opening a device");
            MajDebug.Clear();
        }

        /// <summary>The report after the start and the numbers it is made of.</summary>
        internal static void StatusAndLog()
        {
            const int Latency = 480;
            using var output = new OfflineOutput(Latency);
            using var effect = Samples.CreateEffect(output, 48000);
            var monitor = new OHAudioEngineMonitor(output.Engine, 0);
            Expect.Equal(OfflineOutput.SampleRate, output.Engine.OutputFormat.SampleRate, "The output rate");
            Expect.Equal(2, output.Engine.OutputFormat.Channels, "The output channels");

            effect.Play();
            output.Render(4800);
            var status = output.Engine.GetStatus();
            Expect.Equal(4800L, status.MixedFrames, "Mixed frames");
            Expect.Equal(20L, status.Callbacks, "Callbacks");
            Expect.Equal(1, status.ActiveChannels, "Active channels");
            Expect.Near(Samples.Seconds(Latency), status.LatencySeconds, 1e-6, "The latency");

            for (var second = 0; second < 30; second++)
            {
                monitor.Update(second);
            }
            Expect.Equal(1, MajDebug.Count("[MajAudio] Output "), "Reports of an output that does not change");
            Expect.Equal(1, MajDebug.Count("latency 10.0 ms"), "Reports with the latency");
        }

        /// <summary>What the game calls in every frame must not produce garbage.</summary>
        internal static void NoAllocationPerFrame()
        {
            using var output = new OfflineOutput(480);
            using var music = Samples.CreateMusic(output, 48000);
            var monitor = new OHAudioEngineMonitor(output.Engine, 0);
            music.Play();
            output.Render(480);
            var sum = RunFrames(output, monitor, music, 100);

            var before = GC.GetAllocatedBytesForCurrentThread();
            sum += RunFrames(output, monitor, music, 10000);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Expect.True(sum > 0, "The position must move");
            Expect.Equal(0L, allocated, "Bytes allocated by 10000 frames");
        }

        /// <summary>Makes the calls of some frames.</summary>
        /// <param name="output">The output.</param>
        /// <param name="monitor">The monitor that is updated.</param>
        /// <param name="music">The music that is polled.</param>
        /// <param name="frames">The number of frames.</param>
        /// <returns>The sum of the positions, so that nothing is optimized away.</returns>
        private static double RunFrames(OfflineOutput output, OHAudioEngineMonitor monitor, OHAudioSample music, int frames)
        {
            var sum = 0d;
            for (var frame = 0; frame < frames; frame++)
            {
                monitor.Update(10 + frame / 60d);
                music.Volume = 0.5f;
                sum += music.CurrentSec;
                sum += music.TryGetHeardPosition(out var heard) ? heard : 0;
                sum += music.IsPlaying ? 1 : 0;
                sum += output.Engine.GetStatus().LatencySeconds;
            }
            return sum;
        }
    }
}
