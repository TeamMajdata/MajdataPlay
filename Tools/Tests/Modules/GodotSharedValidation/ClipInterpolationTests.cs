#nullable enable
using Godot;
using MajdataPlay.GodotPlayer;
using NUnit.Framework;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Covers the evaluation of converted Unity clips between their samples.</summary>
    [TestFixture]
    public sealed class ClipInterpolationTests
    {
        /// <summary>The position is split into two samples and the last sample is never exceeded.</summary>
        [Test]
        public void ClipFrame_LocatesTheTimeBetweenTwoSamples()
        {
            var middle = new ClipFrame(1.25f, 2f, 4);
            var last = new ClipFrame(1.75f, 2f, 4);

            Assert.That((middle.Index, middle.Next, middle.Weight), Is.EqualTo((2, 3, 0.5f)));
            Assert.That((last.Index, last.Next, last.Weight), Is.EqualTo((3, 3, 0.5f)));
        }

        /// <summary>Scale, alpha and brightness change continuously, but renderers switch at their key.</summary>
        [Test]
        public void ResultClip_InterpolatesCurvesAndStepsRenderers()
        {
            var field = new Node();
            try
            {
                field.SetMeta("clip_rate", 10f);
                field.SetMeta("clip_frames", new[] { new Vector4(1, 0, 1, 1), new Vector4(3, 1, 1, 2), new Vector4(3, 1, 1, 2) });
                field.SetMeta("clip_visible", new[] { 3, 1, 0 });
                var clip = new ResultClip(field, "clip");

                Assert.That(clip.TrySample(0.075f, out var first), Is.True);
                Assert.That(clip.TrySample(0.15f, out var second), Is.True);
                Assert.That(clip.TrySample(0.25f, out var third), Is.True);
                Assert.That(clip.TrySample(0.31f, out _), Is.False);

                Assert.That(first.IsEqualApprox(new Vector4(2.5f, 0.75f, 1, 1.75f)), Is.True, first.ToString());
                Assert.That(second, Is.EqualTo(new Vector4(3, 1, 0, 2)));
                Assert.That(third, Is.EqualTo(new Vector4(3, 0, 0, 2)));
            }
            finally
            {
                field.Free();
            }
        }

        /// <summary>A renderer is blended with its own next pose, even when others appear or disappear.</summary>
        [Test]
        public void HitClip_FollowsTheSameRenderer()
        {
            var source = new Resource();
            source.SetMeta("clip_rate", 60f);
            source.SetMeta("clip_frames", new[] { 0, 2, 4 });
            source.SetMeta("clip_indices", new[] { 0, 0, 0, 0 });
            source.SetMeta("clip_sources", new[] { 7, 8, 9, 8 });
            source.SetMeta("clip_samples", new[]
            {
                new Vector2(1, 0), new Vector2(0, 1), new Vector2(5, 5),
                new Vector2(1, 0), new Vector2(0, 1), new Vector2(0, 0),
                new Vector2(1, 0), new Vector2(0, 1), new Vector2(9, 9),
                new Vector2(3, 0), new Vector2(0, 3), new Vector2(4, 8)
            });
            source.SetMeta("clip_colors", new Godot.Color[] { Colors.White, new Godot.Color(1, 1, 1, 0), Colors.White, Colors.White });
            source.SetMeta("clip_textures", new Godot.Collections.Array { new PlaceholderTexture2D() });
            source.SetMeta("clip_materials", new[] { string.Empty });
            var clip = new HitClip(source, "clip");

            var (removed, _) = clip.Sample(0, 0.25f);
            var (moved, color) = clip.Sample(1, 0.25f);

            Assert.That(removed.Origin, Is.EqualTo(new Vector2(5, 5)));
            Assert.That(moved, Is.EqualTo(new Transform2D(new Vector2(1.5f, 0), new Vector2(0, 1.5f), new Vector2(1, 2))));
            Assert.That(color.A, Is.EqualTo(0.25f));
        }
    }
}
