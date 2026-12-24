using System.Collections;
using MajdataPlay.Scenes.Result.Components.Indicators;
using MajdataPlay.Tests.Game.Scenes.PlayMode.Support;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes.PlayMode.ResultScene
{
    /// <summary>Checks which result statuses share the line and how they fade between turns.</summary>
    public sealed class ResultIndicatorCarouselTests : SceneTestBase
    {
        /// <summary>Rotation driven by the same unscaled clock as the result screen.</summary>
        private ResultIndicatorCarousel _carousel = null!;

        /// <summary>First available status in the scene order.</summary>
        private CanvasGroup _first = null!;

        /// <summary>Unavailable status between the other two.</summary>
        private CanvasGroup _inactive = null!;

        /// <summary>Status that can become available after the screen opens.</summary>
        private CanvasGroup _last = null!;

        /// <summary>Configures the carousel without advancing a frame.</summary>
        [SetUp]
        public void SetUp()
        {
            _carousel = AddInactiveUi<ResultIndicatorCarousel>();
            _first = Objects.Add<CanvasGroup>("First", _carousel.transform);
            _inactive = AddInactiveUi<CanvasGroup>("Inactive", _carousel.transform);
            _last = Objects.Add<CanvasGroup>("Last", _carousel.transform);
            PrivateMember.SetField(_carousel, "_indicators", new[] { _first, _inactive, _last });
            Activate(_carousel);
        }

        /// <summary>Checks that an empty line stays hidden and a single late status remains fully visible.</summary>
        [Test]
        public void Advance_OnlyOneAvailable_NeverFadesOrReservesAnEmptyTurn()
        {
            _first.gameObject.SetActive(false);
            _last.gameObject.SetActive(false);
            _carousel.Advance(0f);
            Assert.That(_first.alpha, Is.Zero);
            Assert.That(_last.alpha, Is.Zero);

            Activate(_last);
            _carousel.Advance(0f);
            _carousel.Advance(10f);
            Assert.That(_last.alpha, Is.EqualTo(1f));
            Assert.That(_inactive.alpha, Is.Zero);

            Activate(_first);
            _carousel.Advance(0.25f);
            Assert.That(_last.alpha, Is.InRange(0.01f, 0.99f));
            Assert.That(_first.alpha, Is.Zero);
        }

        /// <summary>Checks both directions of the loop, including the fully transparent handoff.</summary>
        [Test]
        public void Advance_MultipleAvailable_FadesInSequenceAndWraps()
        {
            _carousel.Advance(0f);
            AssertTransition(_first, _last);
            AssertTransition(_last, _first);
            Assert.That(_inactive.alpha, Is.Zero);
        }

        /// <summary>Checks the hold and both halves of one transition.</summary>
        /// <param name="current">The status that is currently readable.</param>
        /// <param name="next">The status to fade in after the current one disappears.</param>
        private void AssertTransition(CanvasGroup current, CanvasGroup next)
        {
            _carousel.Advance(2.5f);
            Assert.That(current.alpha, Is.EqualTo(1f));
            Assert.That(next.alpha, Is.Zero);
            _carousel.Advance(0.375f);
            Assert.That(current.alpha, Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(next.alpha, Is.Zero);
            _carousel.Advance(0.375f);
            Assert.That(current.alpha, Is.Zero);
            Assert.That(next.alpha, Is.Zero);
            _carousel.Advance(0.375f);
            Assert.That(current.alpha, Is.Zero);
            Assert.That(next.alpha, Is.EqualTo(0.5f).Within(0.001f));
            _carousel.Advance(0.375f);
            Assert.That(next.alpha, Is.EqualTo(1f));
        }

        /// <summary>Checks that a disappearing target cannot leave the remaining status invisible.</summary>
        [Test]
        public void Advance_TargetDisappearsDuringFade_RestoresRemainingStatus()
        {
            _carousel.Advance(0f);
            _carousel.Advance(2.5f);
            _carousel.Advance(0.3f);
            _last.gameObject.SetActive(false);
            _carousel.Advance(0.4f);
            Assert.That(_first.alpha, Is.EqualTo(1f));
            Assert.That(_last.alpha, Is.Zero);
        }

        /// <summary>Checks that a notice arriving on the outgoing status gets time to be read.</summary>
        [Test]
        public void RequestTurn_WhileFadingOut_RestoresTheCurrentStatusAndResumesRotation()
        {
            _carousel.Advance(0f);
            _carousel.Advance(2.5f);
            _carousel.Advance(0.375f);
            _carousel.RequestTurn(_first);
            _carousel.Advance(0.375f);
            Assert.That(_first.alpha, Is.EqualTo(1f));
            Assert.That(_last.alpha, Is.Zero);
            AssertTransition(_first, _last);
        }

        /// <summary>Checks that prioritizing a notice changes only the next turn, with no overlapping text.</summary>
        [Test]
        public void RequestTurn_HiddenNotice_FadesSequentiallyAndResumesInOrder()
        {
            Activate(_inactive);
            _carousel.Advance(0f);
            _carousel.RequestTurn(_last);
            _carousel.Advance(0.375f);
            Assert.That(_first.alpha, Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(_last.alpha, Is.Zero);
            _carousel.Advance(0.375f);
            _carousel.Advance(0.75f);
            Assert.That(_first.alpha, Is.Zero);
            Assert.That(_last.alpha, Is.EqualTo(1f));
            AssertTransition(_last, _first);
            AssertTransition(_first, _inactive);
        }

        /// <summary>Checks that showing the result after feedback uses the newly available statuses.</summary>
        /// <returns>The frames in which Unity updates the carousel.</returns>
        [UnityTest]
        public IEnumerator Reenable_ReevaluatesEligibilityWithoutOverridingThePanelFade()
        {
            var panel = _carousel.gameObject.AddComponent<CanvasGroup>();
            panel.alpha = 0.4f;
            yield return null;
            Assert.That(_first.alpha, Is.EqualTo(1f));
            _carousel.gameObject.SetActive(false);
            _first.gameObject.SetActive(false);
            Activate(_carousel);
            yield return null;
            Assert.That(_first.alpha, Is.Zero);
            Assert.That(_last.alpha, Is.EqualTo(1f));
            Assert.That(panel.alpha, Is.EqualTo(0.4f));
        }
    }
}
