using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using MajdataPlay.IO.Storage;
using MajdataPlay.Utils;
using ManagedBass;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Utils
{
    /// <summary>Verifies the format probing of <see cref="BassHelper"/> on the silent BASS device.</summary>
    public class BassHelperTests
    {
        /// <summary>Whether this fixture initialized BASS and must free it.</summary>
        private bool _ownsDevice;

        /// <summary>Initializes BASS on the silent device, which never opens audio hardware.</summary>
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _ownsDevice = Bass.Init(0, 44100, DeviceInitFlags.Default);
            if (!_ownsDevice)
            {
                Assert.That(Bass.LastError, Is.EqualTo(Errors.Already));
                Bass.CurrentDevice = 0;
            }
        }

        /// <summary>Frees BASS when the fixture initialized it.</summary>
        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            if (_ownsDevice)
            {
                Bass.Free();
            }
        }

        /// <summary>Checks that a WAV buffer is decoded by the first format probe.</summary>
        [Test]
        public void CreateStream_ManagedBuffer_DecodesWav()
        {
            var wav = CreateWav(1000);

            var stream = BassHelper.CreateStream(wav, 0, wav.LongLength, BassFlags.Decode);
            try
            {
                Assert.That(stream, Is.Not.Zero);
                Assert.That(Bass.ChannelGetInfo(stream).Frequency, Is.EqualTo(44100));
                Assert.That(Bass.ChannelGetLength(stream), Is.EqualTo(1000 * 2));
            }
            finally
            {
                Bass.StreamFree(stream);
            }
        }

        /// <summary>Checks that a WAV buffer in pinned memory is decoded by the pointer overload.</summary>
        [Test]
        public void CreateStream_PinnedBuffer_DecodesWav()
        {
            var wav = CreateWav(500);
            var handle = GCHandle.Alloc(wav, GCHandleType.Pinned);
            try
            {
                var stream = BassHelper.CreateStream(handle.AddrOfPinnedObject(), 0, wav.LongLength, BassFlags.Decode);
                Assert.That(stream, Is.Not.Zero);
                Bass.StreamFree(stream);
            }
            finally
            {
                handle.Free();
            }
        }

        /// <summary>Decodes the whole track for offset analysis without moving the playback decoder.</summary>
        /// <param name="opus">Use the shipped Opus chart in addition to the fixture's PCM stream.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void FromDecodeChannel_MeasuresBytesAndPreservesTheCursor(bool opus)
        {
            const long cursor = 128;
            var audio = opus
                ? FileSystem.File.Open(UnityEngine.Application.streamingAssetsPath + "/MaiCharts/Original/MAJTITLE/track.opus").ReadAllBytes()
                : CreateWav(4410);
            var pin = GCHandle.Alloc(audio, GCHandleType.Pinned);
            var channel = 0;
            try
            {
                channel = BassHelper.CreateStream(pin.AddrOfPinnedObject(), 0, audio.LongLength, BassFlags.Decode | BassFlags.Prescan);
                var frequency = Bass.ChannelGetInfo(channel).Frequency;
                var seconds = Bass.ChannelBytes2Seconds(channel, Bass.ChannelGetLength(channel));
                var frames = (int)Math.Round(frequency * seconds);
                Assert.That(frames, Is.Positive);
                Assert.That(Bass.ChannelSetPosition(channel, cursor), Is.True);
                var pcm = BassTrackPcm.FromDecodeChannel(channel, frequency);
                Assert.That(pcm.Length, Is.EqualTo(frames));
                Assert.That(Bass.ChannelGetPosition(channel), Is.EqualTo(cursor));
                Assert.That(BassTrackPcm.FromDecodeChannel(channel, frequency).Length, Is.EqualTo(frames));
                Assert.That(Bass.ChannelGetPosition(channel), Is.EqualTo(cursor));
            }
            finally
            {
                if (channel != 0)
                {
                    Bass.StreamFree(channel);
                }
                pin.Free();
            }
        }

        /// <summary>Checks that data no probe recognises ends with a range error or the BASS error of the last probe.</summary>
        [Test]
        public void CreateStream_UnknownFormat_Throws()
        {
            var garbage = new byte[64];
            var handle = GCHandle.Alloc(garbage, GCHandleType.Pinned);
            try
            {
                Assert.That(() => BassHelper.CreateStream(garbage, 0, garbage.LongLength, BassFlags.Decode),
                    Throws.InstanceOf<ArgumentOutOfRangeException>().Or.InstanceOf<BassException>());
                Assert.That(() => BassHelper.CreateStream(handle.AddrOfPinnedObject(), 0, garbage.LongLength, BassFlags.Decode),
                    Throws.InstanceOf<ArgumentOutOfRangeException>().Or.InstanceOf<BassException>());
            }
            finally
            {
                handle.Free();
            }
        }

        /// <summary>Builds a mono 16-bit WAV file of silence.</summary>
        /// <param name="frames">The number of frames.</param>
        /// <returns>The WAV bytes.</returns>
        private static byte[] CreateWav(int frames)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.ASCII);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + (frames * 2));
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(44100);
            writer.Write(44100 * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(frames * 2);
            writer.Write(new byte[frames * 2]);
            writer.Flush();
            return stream.ToArray();
        }
    }
}
