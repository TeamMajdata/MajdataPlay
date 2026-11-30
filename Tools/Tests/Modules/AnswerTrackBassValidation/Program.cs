using System;
using System.Collections.Generic;
using MajdataPlay.IO;
using ManagedBass;
using ManagedBass.Mix;
using ManagedBass.Fx;

#nullable enable
namespace AnswerTrackBassValidation
{
    /// <summary>
    /// Checks the generated WAV source against the real BASS libraries without an output device: the decoded length,
    /// arbitrary seeks and the tempo stream used to mirror the music sample's processing latency.
    /// </summary>
    internal static class Program
    {
        private const int SampleRate = 48000;
        private const int Channels = 2;
        private const int ClickFrame = 4800;

        private static int _failures;

        private static int Main()
        {
            if (!Bass.Init(Bass.NoSoundDevice, SampleRate))
            {
                Console.WriteLine($"ANSWER_TRACK_BASS_VALIDATION_FAILED (Bass.Init: {Bass.LastError})");
                return 1;
            }

            try
            {
                var content = BuildContent();
                VerifyDecodeAndSeek(content);
                VerifyTempoLatency(content, 0);
                VerifyTempoLatency(content, 50);
            }
            finally
            {
                Bass.Free();
            }

            if (_failures == 0)
            {
                Console.WriteLine("ANSWER_TRACK_BASS_VALIDATION_PASSED");
                return 0;
            }

            Console.WriteLine($"ANSWER_TRACK_BASS_VALIDATION_FAILED ({_failures} failures)");
            return 1;
        }

        /// <summary>Creates a ten-second track with one click at 0.1 s.</summary>
        private static AnswerTrackContent BuildContent()
        {
            var normal = new float[Channels];
            for (var channel = 0; channel < Channels; channel++)
            {
                normal[channel] = 0.5f;
            }

            return new AnswerTrackContent(
                SampleRate,
                Channels,
                SampleRate * 10,
                new AnswerSoundPcm(normal, SampleRate, Channels),
                new AnswerSoundPcm(new float[Channels], SampleRate, Channels),
                new[] { new AnswerSoundEvent(0.1, AnswerSoundKind.Normal) });
        }

        /// <summary>Checks that the virtual WAV decodes to the expected length and that arbitrary seeks land on the click.</summary>
        private static void VerifyDecodeAndSeek(AnswerTrackContent content)
        {
            var wav = new AnswerTrackWav(new AnswerTrackRenderer(content));
            using var decode = new DecodeStream(wav);
            Check(decode.Handle != 0, $"the virtual WAV decodes ({Bass.LastError})");
            if (decode.Handle == 0)
            {
                return;
            }

            var length = Bass.ChannelBytes2Seconds(decode.Handle, Bass.ChannelGetLength(decode.Handle));
            Check(Math.Abs(length - 10.0) < 0.01, $"the decode length is 10 s, actual {length:F3}");

            var click = FindClick(ReadSource(decode.Handle, Channels), Channels);
            Check(click == ClickFrame, $"the click decodes at frame {ClickFrame}, actual {click}");

            decode.Seek(1.0);
            var afterSeek = FindClick(ReadSource(decode.Handle, Channels), Channels);
            Check(afterSeek == -1, $"the click is behind a seek to 1 s, actual {afterSeek}");

            decode.Seek(0.05);
            var seeked = FindClick(ReadSource(decode.Handle, Channels), Channels);
            Check(seeked == ClickFrame - SampleRate / 20, $"the click follows a seek to 0.05 s, actual {seeked}");
        }

        /// <summary>Measures where the click leaves the tempo stream at one tempo value.</summary>
        /// <param name="content">The track content.</param>
        /// <param name="tempoPercent">The tempo percentage used for the music sample.</param>
        private static void VerifyTempoLatency(AnswerTrackContent content, int tempoPercent)
        {
            var wav = new AnswerTrackWav(new AnswerTrackRenderer(content));
            using var decode = new DecodeStream(wav);
            Check(decode.Handle != 0, $"the tempo source decodes at tempo {tempoPercent}% ({Bass.LastError})");
            if (decode.Handle == 0)
            {
                return;
            }

            var tempo = BassFx.TempoCreate(decode.Handle, BassFlags.Decode | BassFlags.Float | BassFlags.FxFreeSource);
            Check(tempo != 0, $"the tempo stream is created at tempo {tempoPercent}% ({Bass.LastError})");
            if (tempo == 0)
            {
                return;
            }

            try
            {
                Bass.ChannelSetAttribute(tempo, ChannelAttribute.Tempo, tempoPercent);
                var click = FindClick(ReadSource(tempo, Channels), Channels);
                Console.WriteLine($"tempo {tempoPercent}%: click frame {click}");
                Check(click >= 0, $"the click leaves the tempo stream at tempo {tempoPercent}%");
                if (tempoPercent == 0)
                {
                    // At the unmodified speed the tempo stream must not move the click; the game uses the answer track only
                    // at that speed because a real tempo change delays or smears transients in a tempo-dependent way.
                    Check(click == ClickFrame, $"the unmodified tempo stream keeps the click at frame {ClickFrame}, actual {click}");
                }
            }
            finally
            {
                Bass.StreamFree(tempo);
            }
        }

        /// <summary>Reads a decoding channel through a float mixer, the way the game's samples are read.</summary>
        /// <param name="source">The decoding channel.</param>
        /// <param name="channels">The channel count of the source.</param>
        /// <returns>The interleaved samples.</returns>
        private static float[] ReadSource(int source, int channels)
        {
            var mixer = BassMix.CreateMixerStream(SampleRate, channels, BassFlags.Float | BassFlags.Decode);
            if (mixer == 0)
            {
                return Array.Empty<float>();
            }

            try
            {
                if (!BassMix.MixerAddChannel(mixer, source, BassFlags.Default))
                {
                    return Array.Empty<float>();
                }

                var buffer = new float[SampleRate * channels];
                var samples = new List<float>();
                while (true)
                {
                    var bytes = Bass.ChannelGetData(mixer, buffer, buffer.Length * sizeof(float));
                    if (bytes <= 0)
                    {
                        break;
                    }

                    var count = bytes / sizeof(float);
                    for (var i = 0; i < count; i++)
                    {
                        samples.Add(buffer[i]);
                    }
                }

                return samples.ToArray();
            }
            finally
            {
                BassMix.MixerRemoveChannel(mixer);
                Bass.StreamFree(mixer);
            }
        }

        /// <summary>Finds the frame of the loudest sample.</summary>
        /// <param name="samples">The interleaved samples.</param>
        /// <param name="channels">The channel count.</param>
        /// <returns>The frame index of the loudest sample, or -1 when the stream is silent.</returns>
        private static int FindClick(float[] samples, int channels)
        {
            var peak = 0f;
            var peakFrame = -1;
            for (var i = 0; i < samples.Length; i++)
            {
                var value = Math.Abs(samples[i]);
                if (value > peak)
                {
                    peak = value;
                    peakFrame = i / channels;
                }
            }

            return peak > 0.01f ? peakFrame : -1;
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

        /// <summary>Owns one decoding stream of the virtual WAV.</summary>
        private sealed class DecodeStream : IDisposable
        {
            private readonly AnswerTrackWav _wav;

            internal DecodeStream(AnswerTrackWav wav)
            {
                _wav = wav;
                Handle = Bass.CreateStream(StreamSystem.NoBuffer, BassFlags.Decode | BassFlags.Float, new VirtualWavFileProcedures(wav));
            }

            internal int Handle { get; }

            internal void Seek(double seconds)
            {
                Bass.ChannelSetPosition(Handle, Bass.ChannelSeconds2Bytes(Handle, seconds));
            }

            public void Dispose()
            {
                if (Handle != 0)
                {
                    Bass.StreamFree(Handle);
                }
            }
        }
    }
}
