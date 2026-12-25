#nullable enable
using MajdataPlay.Rendering;
using NUnit.Framework;

namespace MajdataPlay.Tests.Game.Rendering
{
    /// <summary>Checks the engine-neutral edge shared by the main-display clip owners.</summary>
    public sealed class MainDisplayUiClipEdgeTests
    {
        /// <summary>Checks separated, overlapping, mirrored and fully covering sub displays.</summary>
        /// <param name="lower">Height of the first sub-display edge in main-display space.</param>
        /// <param name="upper">Height of the opposite sub-display edge.</param>
        /// <param name="expected">The resulting upper inset.</param>
        [TestCase(930f, 1380f, 0f)]
        [TestCase(540f, 990f, 0f)]
        [TestCase(415f, 955f, 125f)]
        [TestCase(955f, 415f, 125f)]
        [TestCase(-900f, 900f, 1080f)]
        public void GetTopPadding_ClampsTheLowestCornerToTheMainRectangle(float lower, float upper, float expected)
        {
            var padding = MainDisplayUiClipEdge.GetTopPadding(new[] { lower, upper, upper, lower }, 540f, 1080f);

            Assert.That(padding, Is.EqualTo(expected));
        }
    }
}
