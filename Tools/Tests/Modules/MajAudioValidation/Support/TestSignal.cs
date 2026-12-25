using System;

namespace MajAudioValidation.Support
{
    /// <summary>Generates samples that identify their frame, so a shift by a single frame is noticed.</summary>
    internal static class TestSignal
    {
        /// <summary>The magnitude that no sample exceeds; two signals at volume 2 still do not clip.</summary>
        internal const float Peak = 0.2f;

        /// <summary>Gets a sample.</summary>
        /// <param name="frame">The frame.</param>
        /// <param name="channel">The channel.</param>
        /// <returns>A value that a 16-bit file stores exactly and that is never zero.</returns>
        internal static float At(int frame, int channel)
        {
            var hash = unchecked((uint)(frame * 2 + channel + 1) * 2654435761u);
            var magnitude = 1 + (int)(hash >> 8) % (int)(Peak * 32768 - 1);
            return ((hash & 1) == 0 ? magnitude : -magnitude) / 32768f;
        }

        /// <summary>Requires the signal in rendered stereo audio.</summary>
        /// <param name="rendered">The interleaved stereo frames.</param>
        /// <param name="start">The rendered frame at which the comparison begins.</param>
        /// <param name="count">The number of frames to compare.</param>
        /// <param name="signalFrame">The frame of the signal expected at <paramref name="start"/>.</param>
        /// <param name="gain">The expected gain.</param>
        /// <param name="message">What is compared.</param>
        /// <exception cref="CheckFailedException">A sample differs.</exception>
        internal static void Verify(float[] rendered, int start, int count, int signalFrame, float gain, string message)
        {
            for (var i = 0; i < count; i++)
            {
                for (var channel = 0; channel < 2; channel++)
                {
                    var expected = At(signalFrame + i, channel) * gain;
                    var actual = rendered[(start + i) * 2 + channel];
                    Expect.True(Math.Abs(expected - actual) < 1e-5f, $"{message}: frame {start + i}, channel {channel}: expected {expected}, found {actual}");
                }
            }
        }

        /// <summary>Requires silence in rendered stereo audio.</summary>
        /// <param name="rendered">The interleaved stereo frames.</param>
        /// <param name="start">The first silent frame.</param>
        /// <param name="count">The number of silent frames.</param>
        /// <param name="message">What is compared.</param>
        /// <exception cref="CheckFailedException">A sample is not zero.</exception>
        internal static void VerifySilence(float[] rendered, int start, int count, string message)
        {
            for (var i = start * 2; i < (start + count) * 2; i++)
            {
                Expect.True(rendered[i] == 0, $"{message}: frame {i / 2} is {rendered[i]} instead of silent");
            }
        }
    }
}
