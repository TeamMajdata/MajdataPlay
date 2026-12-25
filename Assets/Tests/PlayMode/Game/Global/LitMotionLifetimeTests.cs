using LitMotion;
using NUnit.Framework;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Game.Global.PlayMode
{
    /// <summary>
    /// Exercises the native allocations that LitMotion retains across UI scene changes.
    /// Run with -CheckNativeLeaks to check their release after the Editor exits.
    /// </summary>
    public class LitMotionLifetimeTests
    {
        /// <summary>Ensures a failed assertion cannot leave test motions running.</summary>
        [TearDown]
        public void TearDown()
        {
            MotionDispatcher.Clear();
        }

        /// <summary>Verifies that clearing motion handles keeps the same native storage usable for the next scene.</summary>
        [Test]
        public void SceneCleanup_AllowsUiMotionsToReuseNativeStorage()
        {
            var first = StartUiMotions();
            MotionDispatcher.Clear();
            foreach (var handle in first)
            {
                Assert.That(handle.IsActive(), Is.False);
            }

            var second = StartUiMotions();
            for (var i = 0; i < first.Length; i++)
            {
                Assert.That(second[i].StorageId, Is.EqualTo(first[i].StorageId));
            }
        }

        /// <summary>Schedules the five combinations of value type and update timing used by the UI.</summary>
        /// <returns>The active handles for the transition, cover, radar and score animations.</returns>
        private static MotionHandle[] StartUiMotions()
        {
            var curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            var progress = 0f;
            var mask = LMotion.Create(0f, 1f, 1f).WithEase(curve).Bind(value => progress = value);
            var scale = LMotion.Create(Vector3.zero, Vector3.one, 1f).RunWithoutBinding();
            var cover = LMotion.Create(0f, 1f, 1f).WithScheduler(MotionScheduler.PostLateUpdate).RunWithoutBinding();
            var radar = LMotion.Create(Color.clear, Color.white, 1f).RunWithoutBinding();
            var score = LMotion.Create(0d, 1d, 1f).RunWithoutBinding();

            // Seeking samples a native curve, so merely keeping a stale storage ID cannot pass.
            mask.Time = 0.5d;
            Assert.That(progress, Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(mask.StorageId, Is.Not.EqualTo(cover.StorageId));
            return new[] { mask, scale, cover, radar, score };
        }
    }
}
