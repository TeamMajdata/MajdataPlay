using System;
using System.Threading;
using MajAudioValidation.Support;
using MajdataPlay;
using MajdataPlay.IO;
using MajdataPlay.IO.OpenHarmony;

namespace MajAudioValidation.Checks
{
    /// <summary>Checks the measured level and the decoding for analysis.</summary>
    internal static class TrackChecks
    {
        /// <summary>The gain of a track equals that of the loudness meter that every backend feeds.</summary>
        internal static void Loudness()
        {
            // Loud and quiet parts of a sine, so that the gates of the measurement matter.
            VerifyLevel(44100, 2, (frame, channel) => Envelope(frame, 44100) * 0.8f * Sine(frame, 440 + channel * 100, 44100));
            VerifyLevel(48000, 1, (frame, _) => Envelope(frame, 48000) * 0.1f * Sine(frame, 1000, 48000));
            // Beyond full scale, where the 16-bit streams of BASS clip.
            VerifyLevel(48000, 2, (frame, _) => 1.5f * Sine(frame, 300, 48000));
            VerifyLevel(48000, 2, (_, _) => 0);
        }

        /// <summary>Decoded samples equal the file, with the channel handling of BASS.</summary>
        internal static void DecodedSamples()
        {
            const int Frames = 100000;
            using var output = new OfflineOutput();
            using var stereo = Samples.CreateMusic(output, Frames);
            stereo.Play();
            TestSignal.Verify(output.Render(480), 0, 480, 0, stereo.Volume, "Before the decode");
            var interleaved = stereo.DecodeInterleavedAsync(48000, 2).AsTask().GetAwaiter().GetResult();
            var left = stereo.DecodeMonoAsync(48000).AsTask().GetAwaiter().GetResult();
            TestSignal.Verify(output.Render(480), 0, 480, 480, stereo.Volume, "Playback goes on after the decode");

            Expect.Equal(Frames * 2, interleaved.Length, "The stereo length");
            Expect.Equal(Frames, left.Length, "The mono length");
            TestSignal.Verify(interleaved, 0, Frames, 0, 1, "The stereo samples");
            for (var frame = 0; frame < Frames; frame++)
            {
                Expect.True(left[frame] == interleaved[frame * 2], $"Mono frame {frame} must be the left channel");
            }

            var file = WavFile.Create16Bit(48000, 1, Frames, TestSignal.At);
            using var mono = OHAudioSample.Create(output.Engine, file, false, false);
            var doubled = mono.DecodeInterleavedAsync(48000, 2).AsTask().GetAwaiter().GetResult();
            Expect.Equal(Frames * 2, doubled.Length, "The length of a mono file in stereo");
            for (var frame = 0; frame < Frames; frame++)
            {
                var isDoubled = doubled[frame * 2] == doubled[frame * 2 + 1];
                Expect.True(isDoubled && Math.Abs(doubled[frame * 2] - TestSignal.At(frame, 0)) < 1e-6f, $"Mono frame {frame} must be on both channels");
            }
        }

        /// <summary>Other sample rates keep the duration.</summary>
        internal static void DecodedLengths()
        {
            using var output = new OfflineOutput();
            foreach (var sourceRate in new[] { 22050, 32000, 44100, 48000, 96000 })
            {
                var frames = sourceRate * 2 + 7;
                var file = WavFile.Create16Bit(sourceRate, 2, frames, (frame, _) => 0.5f * Sine(frame, 440, sourceRate));
                using var sample = OHAudioSample.Create(output.Engine, file, false, false);
                Expect.Near(frames / (double)sourceRate, sample.Length.TotalSeconds, 1e-4, $"The length at {sourceRate} Hz");
                foreach (var rate in new[] { 22050, 44100, 48000 })
                {
                    var decoded = sample.DecodeMonoAsync(rate).AsTask().GetAwaiter().GetResult();
                    Expect.Near(frames * (double)rate / sourceRate, decoded.Length, 1, $"The frames from {sourceRate} to {rate} Hz");
                    Expect.Near(0, decoded[rate], 0.01, $"The sine from {sourceRate} to {rate} Hz after a second");
                    Expect.Near(0.5 * Math.Sin(2 * Math.PI * 440 * 10007 / rate), decoded[10007], 0.01, $"The sine from {sourceRate} to {rate} Hz");
                }
            }
        }

        /// <summary>Wrong arguments, cancellation and samples that cannot be decoded.</summary>
        internal static void DecodeArguments()
        {
            using var output = new OfflineOutput();
            using var sample = Samples.CreateMusic(output, 48000);
            Expect.Throws<ArgumentOutOfRangeException>(() => sample.DecodeInterleavedAsync(48000, 0), "Decoding to no channel");
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            Expect.Throws<OperationCanceledException>(
                () => sample.DecodeMonoAsync(48000, cancellation.Token).AsTask().GetAwaiter().GetResult(), "A cancelled decode");
            using var playback = sample.CreatePreRollPlayback(output.Engine, 1);
            Expect.Throws<NotSupportedException>(() => playback!.DecodeMonoAsync(48000), "Decoding a pre-roll channel");
        }

        /// <summary>Compares the gain of a track with the result of a loudness meter that got the same samples at once.</summary>
        /// <param name="sampleRate">The sample rate of the track.</param>
        /// <param name="channels">The channel count of the track.</param>
        /// <param name="sample">Gets the sample of a frame and channel.</param>
        private static void VerifyLevel(int sampleRate, int channels, Func<int, int, float> sample)
        {
            var frames = sampleRate * 5;
            var samples = new float[frames * channels];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = Math.Clamp(sample(i / channels, i % channels), -1f, 1f);
            }
            var meter = new LoudnessMeter(sampleRate, channels);
            meter.Add(samples);
            var expected = new AudioLevel(meter.Peak, meter.GetIntegratedLoudness());

            using var output = new OfflineOutput();
            using var track = OHAudioSample.Create(output.Engine, WavFile.CreateFloat(sampleRate, channels, frames, sample), true, false);
            foreach (var isNormalized in new[] { true, false })
            {
                MajEnv.UserSettings.Volume.LoudnessNormalization = isNormalized;
                track.Volume = 1;
                Expect.Near(expected.Gain(isNormalized), track.Volume, 1e-6, $"The gain at {sampleRate} Hz with normalization {isNormalized}");
            }
        }

        /// <summary>Gets a volume that alternates every second between loud and quiet.</summary>
        /// <param name="frame">The frame.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <returns>The volume.</returns>
        private static float Envelope(int frame, int sampleRate)
        {
            return frame / sampleRate % 2 == 0 ? 1f : 0.01f;
        }

        /// <summary>Gets a sample of a sine.</summary>
        /// <param name="frame">The frame.</param>
        /// <param name="frequency">The frequency in hertz.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <returns>The sample.</returns>
        private static float Sine(int frame, double frequency, int sampleRate)
        {
            return (float)Math.Sin(2 * Math.PI * frequency * frame / sampleRate);
        }
    }
}
