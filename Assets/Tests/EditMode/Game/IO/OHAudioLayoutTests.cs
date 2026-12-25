using System;
using System.Runtime.InteropServices;
using MajdataPlay.IO.OpenHarmony;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies that the structures passed to the MajAudio library have the layout of <c>maj_audio.h</c>. The library itself is
    /// not needed; its interface is exercised by <c>Tools/Tests/Modules/MajAudioValidation</c>.
    /// </summary>
    public class OHAudioLayoutTests
    {
        /// <summary>Checks the size of every structure on a 64-bit platform.</summary>
        /// <param name="type">The managed structure.</param>
        /// <param name="size">The size that a C compiler gives the declaration in the header.</param>
        [TestCase(typeof(OHAudioEngineConfig), 24)]
        [TestCase(typeof(OHAudioEngineStatus), 80)]
        [TestCase(typeof(OHAudioTrackInfo), 96)]
        [TestCase(typeof(OHAudioChannelConfig), 24)]
        [TestCase(typeof(OHAudioClip), 16)]
        [TestCase(typeof(OHAudioSequenceEvent), 16)]
        [TestCase(typeof(OHAudioSequenceConfig), 48)]
        [TestCase(typeof(OHAudioRecorderStatus), 32)]
        public void Structure_HasNativeSize(Type type, int size)
        {
            Assert.That(IntPtr.Size, Is.EqualTo(8));
            Assert.That(Marshal.SizeOf(type), Is.EqualTo(size));
        }

        /// <summary>Checks the members behind which a wrong type or order would move the others.</summary>
        /// <param name="type">The managed structure.</param>
        /// <param name="member">The member.</param>
        /// <param name="offset">Its offset in the native declaration.</param>
        [TestCase(typeof(OHAudioEngineConfig), nameof(OHAudioEngineConfig.OfflineLatencyFrames), 20)]
        [TestCase(typeof(OHAudioEngineStatus), nameof(OHAudioEngineStatus.LowLatency), 8)]
        [TestCase(typeof(OHAudioEngineStatus), nameof(OHAudioEngineStatus.Starvations), 32)]
        [TestCase(typeof(OHAudioEngineStatus), nameof(OHAudioEngineStatus.MixedFrames), 40)]
        [TestCase(typeof(OHAudioEngineStatus), nameof(OHAudioEngineStatus.LatencySeconds), 56)]
        [TestCase(typeof(OHAudioTrackInfo), nameof(OHAudioTrackInfo.FrameCount), 16)]
        [TestCase(typeof(OHAudioTrackInfo), nameof(OHAudioTrackInfo.DurationSeconds), 24)]
        [TestCase(typeof(OHAudioTrackInfo), nameof(OHAudioTrackInfo.Codec), 32)]
        [TestCase(typeof(OHAudioTrackInfo), nameof(OHAudioTrackInfo.Container), 64)]
        [TestCase(typeof(OHAudioChannelConfig), nameof(OHAudioChannelConfig.PreRollSeconds), 16)]
        [TestCase(typeof(OHAudioClip), nameof(OHAudioClip.Frames), 8)]
        [TestCase(typeof(OHAudioSequenceEvent), nameof(OHAudioSequenceEvent.Clip), 8)]
        [TestCase(typeof(OHAudioSequenceConfig), nameof(OHAudioSequenceConfig.Clips), 8)]
        [TestCase(typeof(OHAudioSequenceConfig), nameof(OHAudioSequenceConfig.Events), 16)]
        [TestCase(typeof(OHAudioSequenceConfig), nameof(OHAudioSequenceConfig.FrameCount), 32)]
        [TestCase(typeof(OHAudioSequenceConfig), nameof(OHAudioSequenceConfig.PreRollSeconds), 40)]
        [TestCase(typeof(OHAudioRecorderStatus), nameof(OHAudioRecorderStatus.DroppedFrames), 8)]
        [TestCase(typeof(OHAudioRecorderStatus), nameof(OHAudioRecorderStatus.PlaybackDelaySeconds), 24)]
        public void Member_HasNativeOffset(Type type, string member, int offset)
        {
            Assert.That(Marshal.OffsetOf(type, member).ToInt32(), Is.EqualTo(offset));
        }
    }
}
