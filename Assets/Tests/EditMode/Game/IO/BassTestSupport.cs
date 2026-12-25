using System;
using System.IO;
using System.Text;
using ManagedBass;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Builds in-memory WAV files and initializes BASS on its silent "no sound" device for audio tests.</summary>
    internal static class BassTestSupport
    {
        /// <summary>The sample rate of generated test audio.</summary>
        public const int SampleRate = 44100;

        /// <summary>Gets a value indicating whether this helper initialized BASS and must free it.</summary>
        public static bool OwnsDevice { get; private set; }

        /// <summary>Initializes BASS on the silent device, which never opens real audio hardware.</summary>
        /// <exception cref="InvalidOperationException">BASS could not be initialized.</exception>
        public static void InitNoSoundDevice()
        {
            if (Bass.Init(0, SampleRate, DeviceInitFlags.Default))
            {
                OwnsDevice = true;
                return;
            }
            if (Bass.LastError != Errors.Already)
            {
                throw new InvalidOperationException($"BASS could not be initialized: {Bass.LastError}");
            }
            Bass.CurrentDevice = 0;
        }

        /// <summary>Frees BASS when this helper initialized it.</summary>
        public static void FreeNoSoundDevice()
        {
            if (OwnsDevice)
            {
                Bass.Free();
                OwnsDevice = false;
            }
        }

        /// <summary>Builds a 16-bit PCM WAV file with a constant-amplitude square wave.</summary>
        /// <param name="channels">The number of interleaved channels.</param>
        /// <param name="frames">The number of frames.</param>
        /// <param name="amplitude">The peak amplitude from 0 to 1.</param>
        /// <returns>The WAV file bytes.</returns>
        public static byte[] CreateSquareWave(int channels, int frames, float amplitude)
        {
            var samples = new short[frames * channels];
            var peak = (short)(amplitude * short.MaxValue);
            for (var frame = 0; frame < frames; frame++)
            {
                var value = (frame / 50) % 2 == 0 ? peak : (short)-peak;
                for (var channel = 0; channel < channels; channel++)
                {
                    samples[(frame * channels) + channel] = value;
                }
            }
            return CreateWav(channels, samples);
        }

        /// <summary>Builds a 16-bit PCM WAV file with a 997 Hz sine, the reference tone of loudness measurements.</summary>
        /// <param name="channels">The number of interleaved channels, which all carry the same signal.</param>
        /// <param name="frames">The number of frames.</param>
        /// <param name="amplitude">The peak amplitude from 0 to 1.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <returns>The WAV file bytes.</returns>
        public static byte[] CreateSineWave(int channels, int frames, float amplitude, int sampleRate = SampleRate)
        {
            return CreateWav(channels, CreateSineSamples(channels, frames, amplitude, sampleRate), sampleRate);
        }

        /// <summary>Generates the interleaved 16-bit samples of a 997 Hz sine.</summary>
        /// <param name="channels">The number of interleaved channels, which all carry the same signal.</param>
        /// <param name="frames">The number of frames.</param>
        /// <param name="amplitude">The peak amplitude from 0 to 1.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <returns>The interleaved samples.</returns>
        public static short[] CreateSineSamples(int channels, int frames, float amplitude, int sampleRate = SampleRate)
        {
            const double Frequency = 997;
            var samples = new short[frames * channels];
            for (var frame = 0; frame < frames; frame++)
            {
                var value = (short)Math.Round(Math.Sin(2 * Math.PI * Frequency * frame / sampleRate) * amplitude * short.MaxValue);
                for (var channel = 0; channel < channels; channel++)
                {
                    samples[(frame * channels) + channel] = value;
                }
            }
            return samples;
        }

        /// <summary>Builds a 16-bit PCM WAV file from interleaved samples.</summary>
        /// <param name="channels">The number of interleaved channels.</param>
        /// <param name="samples">The interleaved samples.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <returns>The WAV file bytes.</returns>
        public static byte[] CreateWav(int channels, short[] samples, int sampleRate = SampleRate)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.ASCII);
            var dataLength = samples.Length * sizeof(short);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataLength);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * channels * sizeof(short));
            writer.Write((short)(channels * sizeof(short)));
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataLength);
            foreach (var sample in samples)
            {
                writer.Write(sample);
            }
            writer.Flush();
            return stream.ToArray();
        }

        /// <summary>Creates a decoding BASS stream over WAV bytes held in memory.</summary>
        /// <param name="wav">The WAV file bytes; BASS keeps reading them, so the caller must keep them alive.</param>
        /// <param name="flags">Additional stream flags.</param>
        /// <returns>The stream handle.</returns>
        /// <exception cref="InvalidOperationException">BASS could not create the stream.</exception>
        public static int CreateDecodeStream(byte[] wav, BassFlags flags = BassFlags.Default)
        {
            var handle = Bass.CreateStream(wav, 0, wav.Length, BassFlags.Decode | flags);
            if (handle == 0)
            {
                throw new InvalidOperationException($"BASS could not decode the test WAV: {Bass.LastError}");
            }
            return handle;
        }
    }
}
