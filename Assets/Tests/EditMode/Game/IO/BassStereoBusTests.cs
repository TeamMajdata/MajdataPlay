#nullable enable
using System;
using System.Collections.Generic;
using MajdataPlay.IO;
using ManagedBass;
using ManagedBass.Mix;
using NUnit.Framework;

namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies that <see cref="BassStereoBus"/> keeps recordings independent of the speaker layout and volumes. The tests
    /// pull a decoding output mixer themselves, so no audio device is needed.
    /// </summary>
    public class BassStereoBusTests
    {
        /// <summary>The number of frames pulled per block.</summary>
        private const int BlockFrames = 1024;

        /// <summary>The level of the left source channel.</summary>
        private const float LeftLevel = 0.5f;

        /// <summary>The level of the right source channel.</summary>
        private const float RightLevel = -0.25f;

        /// <summary>The BASS channels created by the test, freed in reverse order.</summary>
        private readonly List<int> _channels = new();

        /// <summary>Initializes BASS on the silent device once for the fixture.</summary>
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            BassTestSupport.InitNoSoundDevice();
        }

        /// <summary>Frees BASS after the fixture.</summary>
        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            BassTestSupport.FreeNoSoundDevice();
        }

        /// <summary>Frees the channels of the test.</summary>
        [TearDown]
        public void TearDown()
        {
            for (var i = _channels.Count - 1; i >= 0; i--)
            {
                Bass.StreamFree(_channels[i]);
            }
            _channels.Clear();
        }

        /// <summary>Checks that the recording stays stereo when only some of the speakers, or none, are audible.</summary>
        /// <param name="speakers">The device channel count.</param>
        /// <param name="firstAudibleSpeaker">The first device channel that plays; earlier ones are muted.</param>
        [TestCase(1, 0)]
        [TestCase(2, 0)]
        [TestCase(2, 2)]
        [TestCase(3, 0)]
        [TestCase(4, 2)]
        [TestCase(6, 4)]
        [TestCase(8, 0)]
        [TestCase(8, 4)]
        [TestCase(10, 0)]
        public void Recording_IgnoresSpeakerRouting(int speakers, int firstAudibleSpeaker)
        {
            var matrix = new float[speakers, 2];
            for (var speaker = firstAudibleSpeaker; speaker < speakers; speaker++)
            {
                matrix[speaker, speaker % 2] = 1f;
            }
            var output = CreateOutput(speakers);
            var bus = CreateBus(output, matrix);
            AddSource(bus, isForceMono: false);
            using var recorder = new BassAudioRecorder(bus, 1, new SilentProbe());
            recorder.Start();

            var played = Pull(output, speakers);
            var recorded = new float[BlockFrames * 2];
            var read = recorder.Read(recorded);

            Assert.That(recorder.Channels, Is.EqualTo(2));
            Assert.That(recorder.SampleRate, Is.EqualTo(BassTestSupport.SampleRate));
            Assert.That(read, Is.EqualTo(recorded.Length), "the bus renders exactly the frames the device pulls");
            for (var frame = 0; frame < BlockFrames; frame++)
            {
                Assert.That(recorded[frame * 2], Is.EqualTo(LeftLevel).Within(1e-6f));
                Assert.That(recorded[(frame * 2) + 1], Is.EqualTo(RightLevel).Within(1e-6f));
            }
            for (var speaker = 0; speaker < speakers; speaker++)
            {
                var level = speaker % 2 == 0 ? LeftLevel : RightLevel;
                var expected = speaker < firstAudibleSpeaker ? 0f : level;
                Assert.That(played[((BlockFrames - 1) * speakers) + speaker], Is.EqualTo(expected).Within(1e-6f));
            }
        }

        /// <summary>Checks that muting playback on the bus silences every speaker without reaching the recorder.</summary>
        [Test]
        public void PlaybackGain_MutesSpeakersButNotTheRecording()
        {
            var output = CreateOutput(4);
            var bus = CreateBus(output, new float[,] { { 1f, 0f }, { 0f, 1f }, { 1f, 0f }, { 0f, 1f } });
            AddSource(bus, isForceMono: false);
            using var gain = new BassOutputGain(bus, 0f);
            using var recorder = new BassAudioRecorder(bus, 1, new SilentProbe());
            recorder.Start();

            var played = Pull(output, 4);
            var recorded = new float[BlockFrames * 2];
            recorder.Read(recorded);

            Assert.That(played, Is.All.EqualTo(0f));
            Assert.That(recorded[0], Is.EqualTo(LeftLevel).Within(1e-6f));
            Assert.That(recorded[1], Is.EqualTo(RightLevel).Within(1e-6f));
        }

        /// <summary>Checks that forced mono reaches both the recording and the speakers at the same level.</summary>
        [Test]
        public void ForceMono_AppliesOnceToRecordingAndSpeakers()
        {
            var output = CreateOutput(3);
            var bus = CreateBus(output, new float[,] { { 0.5f, 0.5f }, { 0.5f, 0.5f }, { 0.5f, 0.5f } });
            AddSource(bus, isForceMono: true);
            using var recorder = new BassAudioRecorder(bus, 1, new SilentProbe());
            recorder.Start();

            var played = Pull(output, 3);
            var recorded = new float[BlockFrames * 2];
            recorder.Read(recorded);

            var expected = (LeftLevel + RightLevel) / 2f;
            Assert.That(recorded, Is.All.EqualTo(expected).Within(1e-6f));
            Assert.That(played, Is.All.EqualTo(expected).Within(1e-6f));
        }

        /// <summary>Checks that a matrix of the wrong size and an invalid mixer are rejected before BASS reads them.</summary>
        [Test]
        public void Create_RejectsMismatchedMatrixAndInvalidMixer()
        {
            var output = CreateOutput(10);

            Assert.Throws<ArgumentException>(() => BassStereoBus.Create(output, new float[,] { { 0.5f, 0.5f } }));
            Assert.Throws<ArgumentException>(() => BassStereoBus.Create(output, new float[10, 1]));
            Assert.Throws<InvalidOperationException>(() => BassStereoBus.Create(0, new float[2, 2]));
        }

        /// <summary>Creates a decoding mixer standing in for the device mixer.</summary>
        /// <param name="speakers">The device channel count.</param>
        /// <returns>The mixer handle.</returns>
        private int CreateOutput(int speakers)
        {
            var output = BassMix.CreateMixerStream(BassTestSupport.SampleRate, speakers, BassFlags.MixerNonStop | BassFlags.Decode | BassFlags.Float);
            Assert.That(output, Is.Not.Zero, Bass.LastError.ToString());
            _channels.Add(output);
            return output;
        }

        /// <summary>Creates a bus that the test frees.</summary>
        /// <param name="output">The device mixer.</param>
        /// <param name="matrix">The speaker levels.</param>
        /// <returns>The bus handle.</returns>
        private int CreateBus(int output, float[,] matrix)
        {
            var bus = BassStereoBus.Create(output, matrix);
            _channels.Add(bus);
            return bus;
        }

        /// <summary>Adds a constant stereo source with a different level on each side.</summary>
        /// <param name="bus">The bus the source joins.</param>
        /// <param name="isForceMono">Whether the source is mixed to mono.</param>
        private void AddSource(int bus, bool isForceMono)
        {
            var samples = new float[BlockFrames * 4];
            for (var i = 0; i < samples.Length; i += 2)
            {
                samples[i] = LeftLevel;
                samples[i + 1] = RightLevel;
            }
            var source = Bass.CreateStream(BassTestSupport.SampleRate, 2, BassFlags.Decode | BassFlags.Float, StreamProcedureType.Push);
            _channels.Add(source);
            Assert.That(Bass.StreamPutData(source, samples, samples.Length * sizeof(float)), Is.GreaterThanOrEqualTo(0));
            Assert.That(BassMix.MixerAddChannel(bus, source, BassFlags.MixerChanMatrix | BassFlags.MixerChanNoRampin), Is.True);
            Assert.That(BassMix.ChannelSetMatrix(source, BassStereoBus.GetSourceMatrix(isForceMono)), Is.True);
        }

        /// <summary>Pulls one block from the device mixer, as the output thread does.</summary>
        /// <param name="output">The device mixer.</param>
        /// <param name="speakers">The device channel count.</param>
        /// <returns>The interleaved speaker samples.</returns>
        private static float[] Pull(int output, int speakers)
        {
            var buffer = new float[BlockFrames * speakers];
            Assert.That(Bass.ChannelGetData(output, buffer, buffer.Length * sizeof(float)), Is.EqualTo(buffer.Length * sizeof(float)));
            return buffer;
        }

        /// <summary>A probe for an output without a measurable latency.</summary>
        private sealed class SilentProbe : BassOutputLatencyProbe
        {
            /// <summary>Reports that the latency is unknown.</summary>
            /// <param name="blockSeconds">The block duration, unused.</param>
            /// <returns>Always -1.</returns>
            public override double Measure(double blockSeconds)
            {
                return -1;
            }
        }
    }
}
