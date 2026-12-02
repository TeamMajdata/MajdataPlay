using System;
using System.Threading;
using System.Threading.Tasks;
using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Covers the pre-roll virtual WAV and the sample that keeps the chart time domain.</summary>
    public class PreRollAudioTests
    {
        /// <summary>A reader whose frame i holds the byte value i, at 8 kHz mono.</summary>
        private sealed class FakeReader : IPcmFrameReader
        {
            /// <summary>Gets the sample rate.</summary>
            public int SampleRate => 8000;

            /// <summary>Gets the channel count.</summary>
            public int Channels => 1;

            /// <summary>Gets the bytes per frame.</summary>
            public int FrameBytes => 2;

            /// <summary>Gets the track length in frames.</summary>
            public long FrameCount => 10;

            /// <summary>Gets whether the PCM reader has been released.</summary>
            public bool Disposed { get; private set; }

            /// <summary>Marks the PCM reader as released.</summary>
            public void Dispose()
            {
                Disposed = true;
            }

            /// <summary>Writes the frame index into the low byte of each frame.</summary>
            /// <param name="startFrame">The first frame to read.</param>
            /// <param name="destination">The destination.</param>
            /// <returns>The bytes written.</returns>
            public int ReadFrames(long startFrame, Span<byte> destination)
            {
                var frames = Math.Min(destination.Length / FrameBytes, (int)(FrameCount - startFrame));
                for (var i = 0; i < frames; i++)
                {
                    destination[i * 2] = (byte)(startFrame + i);
                    destination[i * 2 + 1] = 0;
                }
                return frames * FrameBytes;
            }
        }

        /// <summary>A sample whose position and heard position are set directly.</summary>
        private sealed class FakeSample : AudioSampleWrap
        {
            /// <summary>Gets or sets the reported position.</summary>
            public double Position { get; set; }

            /// <summary>Gets or sets the reported heard position; negative reports no position.</summary>
            public double Heard { get; set; } = -1;

            /// <summary>Gets whether play was requested.</summary>
            public bool Played { get; private set; }

            /// <summary>Gets whether dispose was requested.</summary>
            public bool Disposed { get; private set; }

            /// <inheritdoc/>
            public override bool IsEmpty => false;

            /// <inheritdoc/>
            public override bool IsPlaying => Played;

            /// <inheritdoc/>
            public override float Volume { get; set; } = 1;

            /// <inheritdoc/>
            public override float Speed { get; set; } = 1;

            /// <inheritdoc/>
            public override double CurrentSec
            {
                get => Position;
                set => Position = value;
            }

            /// <inheritdoc/>
            public override TimeSpan Length { get; } = TimeSpan.FromSeconds(60);

            /// <inheritdoc/>
            public override bool IsLoop { get; set; }

            /// <inheritdoc/>
            public override bool TryGetHeardPosition(out double seconds)
            {
                seconds = Heard;
                return Heard >= 0;
            }

            /// <inheritdoc/>
            public override void Play() => Played = true;

            /// <inheritdoc/>
            public override void Pause() => Played = false;

            /// <inheritdoc/>
            public override void Stop() => Played = false;

            /// <inheritdoc/>
            public override void PlayOneShot()
            {
            }

            /// <inheritdoc/>
            public override void SetVolume(float volume) => Volume = volume;

            /// <inheritdoc/>
            public override void Dispose() => Disposed = true;

            /// <inheritdoc/>
            public override ValueTask DisposeAsync()
            {
                Dispose();
                return new ValueTask(Task.CompletedTask);
            }
        }

        /// <summary>Checks that the prepended silence is written and that the frame count includes it.</summary>
        [Test]
        public void PreRollWav_RendersSilenceBeforeTheTrack()
        {
            using var wav = new PreRollTrackWav(new FakeReader(), 3);
            var buffer = new byte[4 * 2];

            wav.RenderPcm16(0, 4, buffer);

            Assert.That(wav.FrameCount, Is.EqualTo(13));
            Assert.That(wav.PreRollSeconds, Is.EqualTo(3.0 / 8000).Within(1e-12));
            Assert.That(buffer, Is.All.Zero);
        }

        /// <summary>Checks that a range crossing the pre-roll boundary mixes silence and track frames.</summary>
        [Test]
        public void PreRollWav_CrossesTheBoundary()
        {
            using var wav = new PreRollTrackWav(new FakeReader(), 3);
            var buffer = new byte[4 * 2];

            wav.RenderPcm16(1, 4, buffer);

            Assert.That(buffer[0], Is.Zero, "frame 1 is pre-roll");
            Assert.That(buffer[2], Is.Zero, "frame 2 is pre-roll");
            Assert.That(buffer[4], Is.Zero, "frame 3 is the first body frame, whose value is zero");
            Assert.That(buffer[6], Is.EqualTo(1), "frame 4 is body frame 1");
        }

        /// <summary>Checks that a range past the end of the track is silent.</summary>
        [Test]
        public void PreRollWav_PastTheEnd_IsSilent()
        {
            using var wav = new PreRollTrackWav(new FakeReader(), 3);
            var buffer = new byte[2 * 2];

            wav.RenderPcm16(13, 2, buffer);

            Assert.That(buffer, Is.All.Zero);
        }

        /// <summary>Checks that the wrapper reports chart positions and the music length, not the virtual ones.</summary>
        [Test]
        public void PreRollSample_KeepsTheChartTimeDomain()
        {
            var source = new FakeSample();
            var playback = new FakeSample { Position = 2.0 };
            var sample = new PreRollAudioSample(source, playback, 2.0);

            Assert.That(sample.Length, Is.EqualTo(TimeSpan.FromSeconds(60)), "the length stays the music length");
            Assert.That(sample.CurrentSec, Is.EqualTo(0).Within(1e-9), "chart zero is the start of the music");

            sample.CurrentSec = 1.5;
            Assert.That(playback.Position, Is.EqualTo(3.5).Within(1e-9), "a chart seek adds the pre-roll");

            playback.Heard = 2.25;
            Assert.That(sample.TryGetHeardPosition(out var heard), Is.True);
            Assert.That(heard, Is.EqualTo(0.25).Within(1e-9));

            playback.Heard = 0.5;
            Assert.That(sample.TryGetHeardPosition(out heard), Is.True);
            Assert.That(heard, Is.EqualTo(-1.5).Within(1e-9), "the pre-roll is negative chart time");
        }

        /// <summary>Checks that disposing a pre-roll releases its playback and reader while leaving the original usable.</summary>
        [Test]
        public void PreRollSample_DisposesOwnedResourcesAndKeepsTheOriginal()
        {
            using var source = new FakeSample();
            var playback = new FakeSample();
            var reader = new FakeReader();
            var sample = new PreRollAudioSample(source, playback, 1.0, new PreRollTrackWav(reader, 8000));

            sample.Dispose();
            sample.Dispose();

            Assert.That(playback.Disposed, Is.True);
            Assert.That(reader.Disposed, Is.True);
            Assert.That(source.Disposed, Is.False);
            source.Play();
            Assert.That(source.IsPlaying, Is.True);
        }
    }
}
