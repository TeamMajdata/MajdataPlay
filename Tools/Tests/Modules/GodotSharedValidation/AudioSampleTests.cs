#nullable enable
using Godot;
using MajdataPlay.GodotPlayer;
using NUnit.Framework;
using System.Collections;
using System.Diagnostics;
using UnityEngine.TestTools;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Covers the transport shared by UnityAudioSample and its engine replacement.</summary>
    [TestFixture]
    public sealed class AudioSampleTests
    {
        /// <summary>A sound that reached its end reports the beginning and restarts there, as an AudioSource does.</summary>
        /// <returns>Yields until the mixer has consumed the sound.</returns>
        [UnityTest]
        public IEnumerator CurrentSec_ReturnsToTheBeginningAtTheNaturalEnd()
        {
            var tree = (SceneTree)Engine.GetMainLoop();
            var sample = new GodotAudioSample(tree.Root, new byte[44100 * 4 / 2]);
            try
            {
                sample.CurrentSec = 0.3;
                Assert.That(sample.CurrentSec, Is.EqualTo(0.3).Within(0.001));
                sample.Play();
                var timeout = Stopwatch.StartNew();
                while (sample.IsPlaying && timeout.ElapsedMilliseconds < 5000)
                {
                    yield return null;
                }

                Assert.That(sample.IsPlaying, Is.False);
                Assert.That(sample.CurrentSec, Is.Zero);
                sample.CurrentSec = 0.2;
                Assert.That(sample.CurrentSec, Is.EqualTo(0.2).Within(0.001));
            }
            finally
            {
                sample.Dispose();
            }
        }
    }
}
