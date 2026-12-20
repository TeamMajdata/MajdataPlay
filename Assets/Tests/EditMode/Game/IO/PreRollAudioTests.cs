using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Timer;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Covers the pre-roll virtual WAV and the sample that keeps the chart time domain.</summary>
    public class PreRollAudioTests
    {
        /// <summary>A reader whose frame i holds the float value i, at 8 kHz mono.</summary>
        private sealed class FakeReader : IPcmFrameReader
        {
            /// <summary>Gets the sample rate.</summary>
            public int SampleRate => 8000;

            /// <summary>Gets the channel count.</summary>
            public int Channels => 1;

            /// <summary>Gets the bytes per frame.</summary>
            public int FrameBytes => sizeof(float);

            /// <summary>Gets the track length in frames.</summary>
            public long FrameCount => 10;

            /// <summary>Gets whether the PCM reader has been released.</summary>
            public bool Disposed { get; private set; }

            /// <summary>Marks the PCM reader as released.</summary>
            public void Dispose()
            {
                Disposed = true;
            }

            /// <summary>Writes the frame index as an IEEE float.</summary>
            /// <param name="startFrame">The first frame to read.</param>
            /// <param name="destination">The destination.</param>
            /// <returns>The bytes written.</returns>
            public int ReadFrames(long startFrame, Span<byte> destination)
            {
                var frames = Math.Min(destination.Length / FrameBytes, (int)(FrameCount - startFrame));
                for (var i = 0; i < frames; i++)
                {
                    MemoryMarshal.Cast<byte, float>(destination)[i] = startFrame + i;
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

        /// <summary>Checks that a lag after lock produces a report even between periodic samples.</summary>
        [Test]
        public void SyncTrace_ReportsMusicLagAndIndependentAnswerWithoutChangingClock()
        {
            var trace = new AudioSyncTrace();
            var clock = new AudioLockedGameClock();
            using var music = new FakeSample();
            using var answer = new FakeSample { Heard = 1.04 };
            clock.Reset(10, 1, 1);
            Assert.That(trace.Sample(clock, 10, 1, 1, 0, 0, music, answer), Is.Not.Null);
            clock.Tick(10.01, 1.01, true);
            Assert.That(trace.Sample(clock, 10.01, 1.01, 1.01, 0, 0, music, answer), Is.Null);

            clock.Tick(10.04, 1.01, true);
            var rate = clock.Rate;
            var report = trace.Sample(clock, 10.04, 1.01, 1.01, 0, 0, music, answer);
            Assert.That(report, Does.Contain("[SyncTrace]").And.Contain($"phaseMs={-30:F2}")
                .And.Contain($"answer={1.04:F5}").And.Contain($"advanceMs={0:F2}"));
            Assert.That(clock.Rate, Is.EqualTo(rate));
            Assert.That(clock.GameTime, Is.EqualTo(1.04).Within(1e-9));
            Assert.That(music.Played, Is.False);
        }

        /// <summary>Checks reference loss, throttling, recovery and expiry without an answer track.</summary>
        [Test]
        public void SyncTrace_BoundsReportsAcrossReferenceLoss()
        {
            var trace = new AudioSyncTrace();
            var clock = new AudioLockedGameClock();
            using var music = new FakeSample();
            clock.Reset(100, 0, 0);
            trace.Sample(clock, 100, 0, 0, 0, 0, music, null);
            var lost = trace.Sample(clock, 100.01, double.NaN, double.NaN, 0, 0, music, null);
            Assert.That(lost, Does.Contain($"heard={double.NaN:F5}").And.Contain($"answer={double.NaN:F5}"));
            Assert.That(trace.Sample(clock, 100.02, 0.02, 0.02, 0, 0, music, null), Is.Null);
            Assert.That(trace.Sample(clock, 100.26, 0.26, 0.26, 0, 0, music, null), Is.Not.Null);
            Assert.That(trace.Sample(clock, 176, 76, 76, 0, 0, music, null), Is.Null);
        }

        /// <summary>Checks that the prepended silence is written and that the frame count includes it.</summary>
        [Test]
        public void PreRollWav_RendersSilenceBeforeTheTrack()
        {
            using var wav = new PreRollTrackWav(new FakeReader(), 3);
            var buffer = new byte[4 * sizeof(float)];

            wav.RenderPcm(0, 4, buffer);

            Assert.That(wav.FrameCount, Is.EqualTo(13));
            Assert.That(wav.PreRollSeconds, Is.EqualTo(3.0 / 8000).Within(1e-12));
            Assert.That(buffer, Is.All.Zero);
        }

        /// <summary>Checks that a range crossing the pre-roll boundary mixes silence and track frames.</summary>
        [Test]
        public void PreRollWav_CrossesTheBoundary()
        {
            using var wav = new PreRollTrackWav(new FakeReader(), 3);
            var buffer = new byte[4 * sizeof(float)];

            wav.RenderPcm(1, 4, buffer);

            var values = MemoryMarshal.Cast<byte, float>(buffer);
            Assert.That(values[0], Is.Zero, "frame 1 is pre-roll");
            Assert.That(values[1], Is.Zero, "frame 2 is pre-roll");
            Assert.That(values[2], Is.Zero, "frame 3 is the first body frame, whose value is zero");
            Assert.That(values[3], Is.EqualTo(1), "frame 4 is body frame 1");
        }

        /// <summary>Checks that a range past the end of the track is silent.</summary>
        [Test]
        public void PreRollWav_PastTheEnd_IsSilent()
        {
            using var wav = new PreRollTrackWav(new FakeReader(), 3);
            var buffer = new byte[2 * sizeof(float)];

            wav.RenderPcm(13, 2, buffer);

            Assert.That(buffer, Is.All.Zero);
        }

        /// <summary>Checks the IEEE float WAV header and byte-accurate reads across silence and unaligned samples.</summary>
        [Test]
        public void FloatWave_DescribesTheCompleteStreamAndSupportsRandomReads()
        {
            using var track = new PreRollTrackWav(new FakeReader(), 3);
            var wav = new AnswerTrackWav(track, 2);
            var bytes = new byte[(int)wav.Length];
            Assert.That(wav.Read(0, bytes), Is.EqualTo(bytes.Length));
            Assert.That(BitConverter.ToInt32(bytes, 4), Is.EqualTo(bytes.Length - 8));
            Assert.That(BitConverter.ToInt16(bytes, 20), Is.EqualTo(3));
            Assert.That(BitConverter.ToInt32(bytes, 28), Is.EqualTo(8000 * sizeof(float)));
            Assert.That(BitConverter.ToInt16(bytes, 34), Is.EqualTo(32));
            Assert.That(BitConverter.ToInt32(bytes, 46), Is.EqualTo(15));
            Assert.That(BitConverter.ToInt32(bytes, 54), Is.EqualTo(15 * sizeof(float)));
            Assert.That(BitConverter.ToSingle(bytes, 58 + 14 * sizeof(float)), Is.EqualTo(9f));
            for (var offset = bytes.Length - 1; offset >= 0; offset--)
            {
                var slice = new byte[11];
                var count = wav.Read(offset, slice);
                Assert.That(count, Is.EqualTo(Math.Min(slice.Length, bytes.Length - offset)));
                Assert.That(slice.AsSpan(0, count).SequenceEqual(bytes.AsSpan(offset, count)), Is.True);
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => new AnswerTrackWav(track, long.MaxValue));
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
