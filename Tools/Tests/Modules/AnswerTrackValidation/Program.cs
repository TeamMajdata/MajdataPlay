using System;
using System.Collections.Generic;
using MajdataPlay.IO;

#nullable enable
namespace AnswerTrackValidation
{
    /// <summary>Checks the backend-independent answer track rendering and WAV source.</summary>
    internal static class Program
    {
        private const int SampleRate = 48000;
        private static int _failures;

        private static int Main()
        {
            OnsetLandsOnExactFrame();
            SameSoundTruncatesPreviousTail();
            NormalAndMineMix();
            DelayShiftsOnsets();
            ChannelsInterleave();
            WavHeaderDescribesTheTrack();
            RandomReadsMatchSequential();

            if (_failures == 0)
            {
                Console.WriteLine("ANSWER_TRACK_VALIDATION_PASSED");
                return 0;
            }

            Console.WriteLine($"ANSWER_TRACK_VALIDATION_FAILED ({_failures} failures)");
            return 1;
        }

        /// <summary>Checks that an onset lands on the frame of its output time and the frame before it stays silent.</summary>
        private static void OnsetLandsOnExactFrame()
        {
            var content = Content(
                channels: 1,
                frames: SampleRate * 2,
                normal: Pcm(1, 1f),
                mine: Pcm(1, 0f),
                new AnswerSoundEvent(1.0, AnswerSoundKind.Normal));

            var samples = Render(content, SampleRate - 2, 4);
            Check(samples[0] == 0, "the frame before an onset is silent");
            Check(samples[1] == 0, "the frame before an onset is silent");
            Check(samples[2] == short.MaxValue, "the onset lands on the exact frame");
            Check(samples[3] == 0, "the sound ends after one frame");
        }

        /// <summary>Checks that a later onset of the same sound cuts the previous tail at its own frame.</summary>
        private static void SameSoundTruncatesPreviousTail()
        {
            // Both onsets play the same constant sound, so an untruncated first sound would double the amplitude.
            var content = Content(
                channels: 1,
                frames: SampleRate * 2,
                normal: Pcm(SampleRate / 2, 0.3f),
                mine: Pcm(1, 0f),
                new AnswerSoundEvent(1.0, AnswerSoundKind.Normal),
                new AnswerSoundEvent(1.1, AnswerSoundKind.Normal));

            var before = Render(content, 52799, 1);
            Check(Math.Abs(before[0] - 9830) <= 1, "the first sound plays until the next onset");

            var after = Render(content, 52800, 2);
            Check(Math.Abs(after[0] - 9830) <= 1, "the first sound is cut at the next onset");
            Check(Math.Abs(after[1] - 9830) <= 1, "only the second sound plays after the onset");
        }

        /// <summary>Checks that the normal and mine sounds of the same instant sum instead of truncating each other.</summary>
        private static void NormalAndMineMix()
        {
            var content = Content(
                channels: 1,
                frames: SampleRate * 2,
                normal: Pcm(SampleRate / 10, 0.25f),
                mine: Pcm(SampleRate / 10, 0.5f),
                new AnswerSoundEvent(1.0, AnswerSoundKind.Normal),
                new AnswerSoundEvent(1.0, AnswerSoundKind.Mine));

            var samples = Render(content, SampleRate, 2);
            Check(Math.Abs(samples[0] - 24575) <= 1, "different sounds mix without clamping");
        }

        /// <summary>Checks that a positive delay shifts every onset by the rounded frame count.</summary>
        private static void DelayShiftsOnsets()
        {
            var content = new AnswerTrackContent(
                SampleRate,
                1,
                SampleRate * 2,
                new AnswerSoundPcm(Pcm(1, 1f), SampleRate, 1),
                new AnswerSoundPcm(Pcm(1, 0f), SampleRate, 1),
                new[] { new AnswerSoundEvent(1.0, AnswerSoundKind.Normal) },
                delaySeconds: 0.01);

            var before = Render(content, 48479, 1);
            var onset = Render(content, 48480, 1);
            Check(before[0] == 0, "the delay moves the onset");
            Check(onset[0] == short.MaxValue, "the delayed onset lands on the exact frame");
        }

        /// <summary>Checks the interleaving of a stereo track.</summary>
        private static void ChannelsInterleave()
        {
            var content = Content(
                channels: 2,
                frames: SampleRate,
                normal: Pcm(1, 0.5f, -0.5f),
                mine: Pcm(1, 0f, 0f),
                new AnswerSoundEvent(0.5, AnswerSoundKind.Normal));

            var samples = Render(content, SampleRate / 2, 1);
            Check(samples[0] == 16383 && samples[1] == -16383, "the channels stay interleaved");
        }

        /// <summary>Checks the WAV header of a track.</summary>
        private static void WavHeaderDescribesTheTrack()
        {
            var content = Content(
                channels: 2,
                frames: SampleRate,
                normal: Pcm(1, 1f, 1f),
                mine: Pcm(1, 0f, 0f),
                new AnswerSoundEvent(0.0, AnswerSoundKind.Normal));

            var wav = new AnswerTrackWav(new AnswerTrackRenderer(content));
            var header = new byte[AnswerTrackWav.HeaderSize];
            Check(wav.Read(0, header) == AnswerTrackWav.HeaderSize, "the header is readable");
            Check(Tag(header, 0) == "RIFF" && Tag(header, 8) == "WAVE" && Tag(header, 12) == "fmt " && Tag(header, 36) == "data",
                "the header tags are canonical");
            Check(BitConverter.ToInt16(header, 20) == 1, "the format is PCM");
            Check(BitConverter.ToInt16(header, 22) == 2, "the channel count is written");
            Check(BitConverter.ToInt32(header, 24) == SampleRate, "the sample rate is written");
            Check(BitConverter.ToInt16(header, 34) == 16, "the bit depth is 16");
            Check(BitConverter.ToInt32(header, 40) == SampleRate * 2 * 2, "the data size is exact");
            Check(wav.Length == AnswerTrackWav.HeaderSize + (long)SampleRate * 2 * 2, "the file length is exact");

            var data = new byte[4];
            Check(wav.Read(AnswerTrackWav.HeaderSize, data) == 4, "the data follows the header");
            Check(BitConverter.ToInt16(data, 0) == short.MaxValue, "the data starts with the first frame");
        }

        /// <summary>Checks that arbitrary reads return the same bytes as a sequential read.</summary>
        private static void RandomReadsMatchSequential()
        {
            var content = Content(
                channels: 2,
                frames: SampleRate,
                normal: Pcm(2400, 0.5f, -0.25f),
                mine: Pcm(1200, 0.25f, 0.125f),
                new AnswerSoundEvent(0.25, AnswerSoundKind.Normal),
                new AnswerSoundEvent(0.5, AnswerSoundKind.Mine),
                new AnswerSoundEvent(0.75, AnswerSoundKind.Normal));

            var wav = new AnswerTrackWav(new AnswerTrackRenderer(content));
            var full = new byte[wav.Length];
            Check(wav.Read(0, full) == full.Length, "the whole file is readable");

            var random = new Random(12345);
            for (var i = 0; i < 200; i++)
            {
                var offset = (long)random.NextInt64(0, wav.Length);
                var length = random.Next(1, 8192);
                var buffer = new byte[length];
                var read = wav.Read(offset, buffer);
                var expected = Math.Min(length, wav.Length - offset);
                if (read != expected)
                {
                    Check(false, $"read {read} bytes at {offset}, expected {expected}");
                    return;
                }

                for (var b = 0; b < read; b++)
                {
                    if (buffer[b] != full[offset + b])
                    {
                        Check(false, $"byte mismatch at {offset + b}");
                        return;
                    }
                }
            }

            Check(true, string.Empty);
        }

        private static AnswerTrackContent Content(int channels,
                                                  long frames,
                                                  float[] normal,
                                                  float[] mine,
                                                  params AnswerSoundEvent[] events)
        {
            return new AnswerTrackContent(
                SampleRate,
                channels,
                frames,
                new AnswerSoundPcm(normal, SampleRate, channels),
                new AnswerSoundPcm(mine, SampleRate, channels),
                events);
        }

        private static float[] Pcm(int frames, params float[] frameValues)
        {
            var channels = frameValues.Length;
            var samples = new float[frames * channels];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = frameValues[i % channels];
            }

            return samples;
        }

        private static short[] Render(AnswerTrackContent content, long startFrame, int frameCount)
        {
            var renderer = new AnswerTrackRenderer(content);
            var bytes = new byte[frameCount * renderer.FrameBytes];
            renderer.RenderPcm16(startFrame, frameCount, bytes);
            var samples = new short[frameCount * renderer.Channels];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = BitConverter.ToInt16(bytes, i * sizeof(short));
            }

            return samples;
        }

        private static string Tag(byte[] bytes, int offset)
        {
            return $"{(char)bytes[offset]}{(char)bytes[offset + 1]}{(char)bytes[offset + 2]}{(char)bytes[offset + 3]}";
        }

        private static void Check(bool condition, string message)
        {
            if (condition)
            {
                return;
            }

            _failures++;
            Console.WriteLine($"FAIL: {message}");
        }
    }
}
