using System;
using System.IO;
using System.Text;

namespace MajAudioValidation.Support
{
    /// <summary>Builds uncompressed audio files.</summary>
    internal static class WavFile
    {
        /// <summary>The format tag of integer samples.</summary>
        private const short IntegerFormat = 1;

        /// <summary>The format tag of float samples.</summary>
        private const short FloatFormat = 3;

        /// <summary>Builds a 16-bit stereo file at 48 kHz with the identifying signal.</summary>
        /// <param name="frames">The length of the file.</param>
        /// <returns>The file.</returns>
        internal static byte[] CreateSignal(int frames)
        {
            return Create16Bit(48000, 2, frames, TestSignal.At);
        }

        /// <summary>Builds a 16-bit file.</summary>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channel count.</param>
        /// <param name="frames">The length of the file.</param>
        /// <param name="sample">Gets the sample of a frame and channel.</param>
        /// <returns>The file.</returns>
        internal static byte[] Create16Bit(int sampleRate, int channels, int frames, Func<int, int, float> sample)
        {
            return Create(IntegerFormat, sampleRate, channels, frames, (writer, frame, channel) =>
            {
                writer.Write((short)Math.Round(sample(frame, channel) * 32768));
            });
        }

        /// <summary>Builds a float file, whose samples may exceed full scale.</summary>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channel count.</param>
        /// <param name="frames">The length of the file.</param>
        /// <param name="sample">Gets the sample of a frame and channel.</param>
        /// <returns>The file.</returns>
        internal static byte[] CreateFloat(int sampleRate, int channels, int frames, Func<int, int, float> sample)
        {
            return Create(FloatFormat, sampleRate, channels, frames, (writer, frame, channel) =>
            {
                writer.Write(sample(frame, channel));
            });
        }

        /// <summary>Builds a file.</summary>
        /// <param name="format">The format tag.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The channel count.</param>
        /// <param name="frames">The length of the file.</param>
        /// <param name="write">Writes the sample of a frame and channel.</param>
        /// <returns>The file.</returns>
        private static byte[] Create(short format, int sampleRate, int channels, int frames, Action<BinaryWriter, int, int> write)
        {
            var sampleBytes = format == FloatFormat ? 4 : 2;
            var dataBytes = frames * channels * sampleBytes;
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataBytes);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write(format);
            writer.Write((short)channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * channels * sampleBytes);
            writer.Write((short)(channels * sampleBytes));
            writer.Write((short)(sampleBytes * 8));
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataBytes);
            for (var frame = 0; frame < frames; frame++)
            {
                for (var channel = 0; channel < channels; channel++)
                {
                    write(writer, frame, channel);
                }
            }
            writer.Flush();
            return stream.ToArray();
        }
    }
}
