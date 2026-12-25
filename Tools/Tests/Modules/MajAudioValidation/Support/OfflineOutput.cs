using System;
using System.Threading;
using MajdataPlay.IO.OpenHarmony;

namespace MajAudioValidation.Support
{
    /// <summary>Runs an engine without a device: every callback happens when a check asks for it.</summary>
    internal sealed class OfflineOutput : IDisposable
    {
        /// <summary>The sample rate of the output.</summary>
        internal const int SampleRate = 48000;

        /// <summary>The frames of one callback.</summary>
        private const int CallbackFrames = 240;

        /// <summary>Starts an engine.</summary>
        /// <param name="latencyFrames">The latency that the output pretends to have.</param>
        internal OfflineOutput(int latencyFrames = 0)
        {
            Engine = OHAudioEngine.Create(new OHAudioEngineConfig
            {
                Output = OHAudioOutput.Offline,
                OfflineLatencyFrames = latencyFrames,
            });
        }

        /// <summary>Gets the engine.</summary>
        internal OHAudioEngine Engine { get; }

        /// <summary>Renders the next frames.</summary>
        /// <param name="frames">The number of frames.</param>
        /// <returns>The interleaved stereo frames.</returns>
        internal unsafe float[] Render(int frames)
        {
            var rendered = new float[frames * 2];
            using var engine = Engine.Borrow();
            fixed (float* samples = rendered)
            {
                for (var done = 0; done < frames; done += CallbackFrames)
                {
                    var count = Math.Min(CallbackFrames, frames - done);
                    var result = OHAudioNative.EngineRender(engine.Pointer, samples + done * 2, count);
                    OHAudioException.ThrowIfFailed(result, "Rendering");
                }
            }
            return rendered;
        }

        /// <summary>Renders a download at twice the speed of a device, because the output does not wait for the audio of a download.</summary>
        /// <param name="frames">The number of frames.</param>
        /// <returns>The interleaved stereo frames from the first audible callback on.</returns>
        /// <exception cref="CheckFailedException">Nothing becomes audible.</exception>
        internal float[] RenderDownload(int frames)
        {
            var callback = Array.Empty<float>();
            Expect.Soon(() => Array.Exists(callback = Render(CallbackFrames), sample => sample != 0), "The download must become audible");
            var rendered = new float[frames * 2];
            for (var done = 0; done < frames; done += CallbackFrames)
            {
                if (done > 0)
                {
                    callback = Render(CallbackFrames);
                }
                callback.AsSpan(0, Math.Min(callback.Length, rendered.Length - done * 2)).CopyTo(rendered.AsSpan(done * 2));
                if (done % (2 * CallbackFrames) == 0)
                {
                    Thread.Sleep(5);
                }
            }
            return rendered;
        }

        /// <summary>Releases the engine.</summary>
        public void Dispose()
        {
            Engine.Dispose();
        }
    }
}
