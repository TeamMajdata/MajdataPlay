using System;
using MajdataPlay.IO;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>Verifies the live-state and frame-snapshot separation of <see cref="InputStateBuffer"/>.</summary>
    public class InputStateBufferTests
    {
        /// <summary>Checks that a negative size is rejected.</summary>
        [Test]
        public void Constructor_NegativeCount_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new InputStateBuffer(-1));
        }

        /// <summary>Checks that published states are only visible in the snapshot after the frame update.</summary>
        [Test]
        public void Publish_IsVisibleAfterPreUpdate()
        {
            var buffer = new InputStateBuffer(3);
            var snapshot = Read(buffer, 3);
            Assert.That(snapshot.States, Is.EqualTo(new[] { false, false, false }));

            buffer.Publish(new[] { true, false, true });
            Assert.That(Read(buffer, 3).States, Is.EqualTo(new[] { false, false, false }), "before the frame update");
            Assert.That(buffer.IsCurrentlyOn(0), Is.True, "the live state is updated immediately");

            buffer.OnPreUpdate();
            snapshot = Read(buffer, 3);
            Assert.That(snapshot.States, Is.EqualTo(new[] { true, false, true }));
            Assert.That(snapshot.HadOn, Is.EqualTo(new[] { true, false, true }));
            Assert.That(snapshot.HadOff, Is.EqualTo(new[] { false, true, false }));
        }

        /// <summary>Checks that a short pulse between two frame updates is retained as an edge.</summary>
        [Test]
        public void Pulse_BetweenFrames_IsLatched()
        {
            var buffer = new InputStateBuffer(1);
            buffer.Publish(new[] { true });
            buffer.Publish(new[] { false });

            buffer.OnPreUpdate();
            var snapshot = Read(buffer, 1);

            Assert.That(snapshot.States[0], Is.False);
            Assert.That(snapshot.HadOn[0], Is.True);
            Assert.That(snapshot.HadOff[0], Is.True);
        }

        /// <summary>Checks that the edges are consumed by a frame update.</summary>
        [Test]
        public void PreUpdate_ConsumesPendingEdges()
        {
            var buffer = new InputStateBuffer(1);
            buffer.Publish(new[] { true });
            buffer.OnPreUpdate();

            buffer.OnPreUpdate();
            var snapshot = Read(buffer, 1);

            Assert.That(snapshot.States[0], Is.True);
            Assert.That(snapshot.HadOn[0], Is.False);
            Assert.That(snapshot.HadOff[0], Is.False);
        }

        /// <summary>Checks that clearing releases every live state and latches a release edge.</summary>
        [Test]
        public void Clear_ReleasesEverything()
        {
            var buffer = new InputStateBuffer(2);
            buffer.Publish(new[] { true, true });
            buffer.OnPreUpdate();

            buffer.Clear();
            Assert.That(buffer.IsCurrentlyOn(0), Is.False);
            buffer.OnPreUpdate();
            var snapshot = Read(buffer, 2);

            Assert.That(snapshot.States, Is.EqualTo(new[] { false, false }));
            Assert.That(snapshot.HadOff, Is.EqualTo(new[] { true, true }));
        }

        /// <summary>Checks that publishing the wrong number of states is rejected.</summary>
        [Test]
        public void Publish_WrongLength_Throws()
        {
            var buffer = new InputStateBuffer(2);

            Assert.Throws<ArgumentException>(() => buffer.Publish(new bool[3]));
        }

        /// <summary>Checks that copying into destinations that are too short is rejected.</summary>
        [Test]
        public void CopyTo_ShortDestination_Throws()
        {
            var buffer = new InputStateBuffer(2);

            Assert.Throws<ArgumentException>(() => buffer.CopyTo(new bool[1], new bool[2], new bool[2]));
            Assert.Throws<ArgumentException>(() => buffer.CopyTo(new bool[2], new bool[1], new bool[2]));
            Assert.Throws<ArgumentException>(() => buffer.CopyTo(new bool[2], new bool[2], new bool[1]));
        }

        /// <summary>Checks that larger destinations are accepted.</summary>
        [Test]
        public void CopyTo_LargerDestination_CopiesThePrefix()
        {
            var buffer = new InputStateBuffer(1);
            buffer.Publish(new[] { true });
            buffer.OnPreUpdate();

            var snapshot = Read(buffer, 3);

            Assert.That(snapshot.States, Is.EqualTo(new[] { true, false, false }));
        }

        /// <summary>Checks that out of range indices report released.</summary>
        [Test]
        public void IsCurrentlyOn_OutOfRange_ReturnsFalse()
        {
            var buffer = new InputStateBuffer(1);
            buffer.Publish(new[] { true });

            Assert.That(buffer.IsCurrentlyOn(-1), Is.False);
            Assert.That(buffer.IsCurrentlyOn(1), Is.False);
        }

        /// <summary>Checks that a press records the timestamp it happened at.</summary>
        [Test]
        public void Publish_RecordsThePressTime()
        {
            var buffer = new InputStateBuffer(2);
            buffer.Publish(new[] { true, false }, 1234);
            buffer.OnPreUpdate();

            var (press, release) = ReadTicks(buffer, 2);

            Assert.That(press[0], Is.EqualTo(1234));
            Assert.That(release[0], Is.Zero);
            Assert.That(press[1], Is.Zero);
        }

        /// <summary>Checks that a pulse between two frame updates keeps its first press and its release time.</summary>
        [Test]
        public void Pulse_KeepsTheFirstPressAndReleaseTime()
        {
            var buffer = new InputStateBuffer(1);
            buffer.Publish(new[] { true }, 4000);
            buffer.Publish(new[] { false }, 4100);

            buffer.OnPreUpdate();
            var (press, release) = ReadTicks(buffer, 1);

            Assert.That(press[0], Is.EqualTo(4000), "the first press of the frame is kept, not the last one");
            Assert.That(release[0], Is.EqualTo(4100));
        }

        /// <summary>Checks that a frame update consumes the press time of the previous frame.</summary>
        [Test]
        public void PreUpdate_ConsumesThePressTime()
        {
            var buffer = new InputStateBuffer(1);
            buffer.Publish(new[] { true }, 5000);
            buffer.OnPreUpdate();

            buffer.Publish(new[] { true }, 6000);
            buffer.OnPreUpdate();
            var (press, _) = ReadTicks(buffer, 1);

            Assert.That(press[0], Is.Zero, "a held channel has no new press time");
        }

        /// <summary>Checks that a disconnect preserves the published snapshot until the next frame.</summary>
        [Test]
        public void Clear_KeepsCapturedEdgesAndTheirTimes()
        {
            var buffer = new InputStateBuffer(2);
            buffer.Publish(new[] { true, true }, 7000);
            buffer.Publish(new[] { false, true }, 7100);
            buffer.OnPreUpdate();

            buffer.Clear(7200);
            buffer.Clear(7300);
            Assert.That(buffer.IsCurrentlyOn(1), Is.False);

            var snapshot = Read(buffer, 2);
            var (press, release) = ReadTicks(buffer, 2);
            Assert.That(snapshot.States, Is.EqualTo(new[] { false, true }));
            Assert.That(snapshot.HadOn, Is.EqualTo(new[] { true, true }));
            Assert.That(snapshot.HadOff, Is.EqualTo(new[] { true, false }));
            Assert.That(press, Is.EqualTo(new long[] { 7000, 7000 }));
            Assert.That(release, Is.EqualTo(new long[] { 7100, 0 }));

            buffer.OnPreUpdate();
            snapshot = Read(buffer, 2);
            (press, release) = ReadTicks(buffer, 2);
            Assert.That(snapshot.States, Is.EqualTo(new[] { false, false }));
            Assert.That(snapshot.HadOn, Is.EqualTo(new[] { false, false }));
            Assert.That(snapshot.HadOff, Is.EqualTo(new[] { true, true }));
            Assert.That(press, Is.EqualTo(new long[] { 0, 0 }));
            Assert.That(release, Is.EqualTo(new long[] { 0, 7200 }));
        }

        /// <summary>Checks that a disconnect preserves pending physical edges and their timestamps.</summary>
        [Test]
        public void Clear_KeepsPendingEdgesAndTheirTimes()
        {
            var buffer = new InputStateBuffer(2);
            buffer.Publish(new[] { true, true }, 7000);
            buffer.Publish(new[] { false, true }, 7100);
            buffer.Publish(new[] { true, true }, 7150);
            buffer.Clear(7200);
            buffer.OnPreUpdate();

            var snapshot = Read(buffer, 2);
            var (press, release) = ReadTicks(buffer, 2);
            Assert.That(snapshot.States, Is.EqualTo(new[] { false, false }));
            Assert.That(snapshot.HadOn, Is.EqualTo(new[] { true, true }));
            Assert.That(snapshot.HadOff, Is.EqualTo(new[] { true, true }));
            Assert.That(press, Is.EqualTo(new long[] { 7000, 7000 }));
            Assert.That(release, Is.EqualTo(new long[] { 7100, 7200 }));
        }

        /// <summary>Checks that copying into edge destinations that are too short is rejected.</summary>
        [Test]
        public void CopyToEdgeTicks_ShortDestination_Throws()
        {
            var buffer = new InputStateBuffer(2);

            Assert.Throws<ArgumentException>(() => buffer.CopyToEdgeTicks(new long[1], new long[2]));
            Assert.Throws<ArgumentException>(() => buffer.CopyToEdgeTicks(new long[2], new long[1]));
        }

        /// <summary>Checks that a per-channel time is used for its own transition and the current time for the others.</summary>
        [Test]
        public void Publish_UsesPerChannelTransitionTimes()
        {
            var buffer = new InputStateBuffer(2);
            var before = InputClock.Now;
            buffer.Publish(new[] { true, true }, new long[] { 4242, 0 });
            var after = InputClock.Now;

            buffer.OnPreUpdate();
            var (press, _) = ReadTicks(buffer, 2);

            Assert.That(press[0], Is.EqualTo(4242));
            Assert.That(press[1], Is.InRange(before, after), "a channel without a time uses the current time");
        }

        /// <summary>Copies a snapshot out of a buffer.</summary>
        /// <param name="buffer">The buffer to read.</param>
        /// <param name="length">The destination length.</param>
        /// <returns>The states and edges.</returns>
        private static (bool[] States, bool[] HadOn, bool[] HadOff) Read(InputStateBuffer buffer, int length)
        {
            var states = new bool[length];
            var hadOn = new bool[length];
            var hadOff = new bool[length];
            buffer.CopyTo(states, hadOn, hadOff);
            return (states, hadOn, hadOff);
        }

        /// <summary>Copies the edge times out of a buffer.</summary>
        /// <param name="buffer">The buffer to read.</param>
        /// <param name="length">The destination length.</param>
        /// <returns>The press and release times.</returns>
        private static (long[] Press, long[] Release) ReadTicks(InputStateBuffer buffer, int length)
        {
            var press = new long[length];
            var release = new long[length];
            buffer.CopyToEdgeTicks(press, release);
            return (press, release);
        }
    }
}
