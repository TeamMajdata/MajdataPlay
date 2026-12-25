#nullable enable
using MajdataPlay.GodotPlayer;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Utils;
using NUnit.Framework;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Covers the canvas projection of the depths assigned by NoteHelper.Sorting.</summary>
    [TestFixture]
    public sealed class DepthQueueTests
    {
        /// <summary>Notes sharing the tap layer are interleaved by the sort order of the chart loader.</summary>
        [Test]
        public void Add_DrawsHigherSortOrdersLast()
        {
            var queue = new DepthQueue<string>();
            foreach (var (name, order) in new[] { ("tap", 10), ("hold", 14), ("star", 6), ("late", 6) })
            {
                var sprite = new NoteSprite();
                NoteHelper.Sorting.Apply(sprite, NoteHelper.Sorting.NoteLayer.Tap, order);
                queue.Add(name, sprite.Depth);
            }

            var drawn = new string[queue.Count];
            for (var i = 0; i < drawn.Length; i++)
            {
                drawn[i] = queue[i];
            }

            Assert.That(drawn, Is.EqualTo(new[] { "star", "late", "tap", "hold" }));
        }

        /// <summary>Clearing between frames releases the previous notes.</summary>
        [Test]
        public void Clear_RemovesPreviousFrame()
        {
            var queue = new DepthQueue<string>();
            queue.Add("tap", 1);

            queue.Clear();

            Assert.That(queue.Count, Is.Zero);
        }
    }
}
