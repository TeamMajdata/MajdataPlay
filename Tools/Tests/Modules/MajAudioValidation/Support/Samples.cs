using System;
using MajdataPlay.IO.OpenHarmony;

namespace MajAudioValidation.Support
{
    /// <summary>Creates the samples that several checks use.</summary>
    internal static class Samples
    {
        /// <summary>Creates a sound effect with the identifying signal.</summary>
        /// <param name="output">The output that plays it.</param>
        /// <param name="frames">Its length.</param>
        /// <returns>The sample, which is decoded completely.</returns>
        internal static OHAudioSample CreateEffect(OfflineOutput output, int frames)
        {
            return OHAudioSample.Create(output.Engine, WavFile.CreateSignal(frames), normalize: false, speedChange: false);
        }

        /// <summary>Creates a music track with the identifying signal.</summary>
        /// <param name="output">The output that plays it.</param>
        /// <param name="frames">Its length.</param>
        /// <returns>The sample, which is decoded while it plays.</returns>
        internal static OHAudioSample CreateMusic(OfflineOutput output, int frames)
        {
            return OHAudioSample.Create(output.Engine, WavFile.CreateSignal(frames), normalize: true, speedChange: false);
        }

        /// <summary>Converts frames of the output to seconds.</summary>
        /// <param name="frames">The number of frames.</param>
        /// <returns>The time in seconds.</returns>
        internal static double Seconds(double frames)
        {
            return frames / OfflineOutput.SampleRate;
        }

        /// <summary>Requires the position of a sample.</summary>
        /// <param name="frames">The expected position in frames.</param>
        /// <param name="sample">The sample.</param>
        /// <param name="message">When the position is read.</param>
        /// <exception cref="CheckFailedException">The position differs.</exception>
        internal static void VerifyPosition(double frames, OHAudioSample sample, string message)
        {
            Expect.Near(Seconds(frames), sample.CurrentSec, 1e-9, message);
        }
    }
}
