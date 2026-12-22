using System;
using System.Collections;
using MajdataPlay.Behaviours.UI;
using MajdataPlay.IO;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.Scenes.PlayMode.Support;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.PlayMode
{
    /// <summary>
    /// Covers the press, hold, release, extend and retract animations of <see cref="ButtonAnimation"/> in Play Mode. Input
    /// is simulated by writing the input manager's per-frame control states, which nothing else updates in the test
    /// scene.
    /// </summary>
    public class ButtonAnimationTests
    {
        /// <summary>The layer a shown button ends up on.</summary>
        private static readonly int ShownLayer = LayerMask.NameToLayer("Default");
        /// <summary>The layer a hidden button ends up on.</summary>
        private static readonly int HiddenLayer = LayerMask.NameToLayer("Hidden");

        /// <summary>The objects created by the test.</summary>
        private TestObjects _objects = null!;

        /// <summary>The frame duration before the test replaced it.</summary>
        private float _previousDeltaTime;

        /// <summary>The time provider before the test installed a deterministic clock.</summary>
        private MajdataPlay.Timer.ITimeProvider _previousTimeProvider = null!;

        /// <summary>The timeline's previous frame-time anchor.</summary>
        private TimeSpan _previousLastUpdateTime;

        /// <summary>Creates the object tracker, installs the deterministic clock and clears the simulated input.</summary>
        [SetUp]
        public void SetUp()
        {
            _objects = new TestObjects();
            _previousDeltaTime = MajTimeline.UnscaledDeltaTime;
            _previousTimeProvider = MajTimeline.TimeProvider;
            _previousLastUpdateTime = PrivateMember.GetStaticField<TimeSpan>(typeof(MajTimeline), "_lastUpdateTime");
            MajTimeline.TimeProvider = new FakeTimeProvider { Ticks = TimeSpan.FromSeconds(100).Ticks };
            InputSimulator.Reset();
        }

        /// <summary>Destroys every object created by the test and restores the timeline.</summary>
        [TearDown]
        public void TearDown()
        {
            _objects.Dispose();
            InputSimulator.Reset();
            MajTimeline.TimeProvider = _previousTimeProvider;
            PrivateMember.SetStaticField(typeof(MajTimeline), "_lastUpdateTime", _previousLastUpdateTime);
            PrivateMember.SetStaticProperty(typeof(MajTimeline), nameof(MajTimeline.UnscaledDeltaTime), _previousDeltaTime);
        }

        /// <summary>Publishes the same held controls for several input frames and waits one Unity frame per step.</summary>
        /// <param name="frames">The number of input frames.</param>
        /// <param name="deltaTime">The duration of each input frame.</param>
        /// <returns>The coroutine.</returns>
        private static IEnumerator StepFrames(int frames, float deltaTime = 0.02f)
        {
            for (var i = 0; i < frames; i++)
            {
                InputSimulator.Step(deltaTime);
                yield return null;
            }
        }

        /// <summary>Simulates the A1 button state for one published frame.</summary>
        /// <param name="isPressed">Whether the button is held.</param>
        /// <param name="pressedThisFrame">Ignored; the edge is derived from the previous published state.</param>
        /// <param name="releasedThisFrame">Ignored; the edge is derived from the previous published state.</param>
        private static void SetButton(bool isPressed, bool pressedThisFrame, bool releasedThisFrame)
        {
            InputSimulator.SetButton(ButtonZone.A1, isPressed);
            InputSimulator.Step();
        }

        /// <summary>Simulates the A1 sensor state for one published frame.</summary>
        /// <param name="isPressed">Whether the sensor is held.</param>
        /// <param name="pressedThisFrame">Ignored; the edge is derived from the previous published state.</param>
        /// <param name="releasedThisFrame">Ignored; the edge is derived from the previous published state.</param>
        private static void SetSensor(bool isPressed, bool pressedThisFrame, bool releasedThisFrame)
        {
            InputSimulator.SetSensor(SensorArea.A1, isPressed);
            InputSimulator.Step();
        }

        /// <summary>Creates an animated button bound to the A1 button and sensor with a hold circle.</summary>
        /// <param name="holdTriggerTime">The hold time, or zero for a click.</param>
        /// <returns>The animation component and its hold circle.</returns>
        private (ButtonAnimation Animation, Image Circle) CreateButton(float holdTriggerTime)
        {
            var circle = _objects.Add<Image>("Circle");
            var button = _objects.Create("Button");
            button.SetActive(false);
            var animation = button.AddComponent<ButtonAnimation>();
            PrivateMember.SetField(animation, "_bindButton", new[] { ButtonZone.A1 });
            PrivateMember.SetField(animation, "_bindSensor", new[] { SensorArea.A1 });
            PrivateMember.SetField(animation, "_holdCircle", circle);
            PrivateMember.SetField(animation, "_holdTriggerTime", holdTriggerTime);
            PrivateMember.SetField(animation, "_animationDuration", 0.05f);
            PrivateMember.SetField(animation, "_startColor", Color.white);
            PrivateMember.SetField(animation, "_endColor", Color.green);
            button.SetActive(true);
            return (animation, circle);
        }

        /// <summary>Slows the animation down so the tests can observe it halfway.</summary>
        /// <param name="animation">The animation to slow down.</param>
        private static void UseSlowAnimation(ButtonAnimation animation)
        {
            PrivateMember.SetField(animation, "_animationDuration", 0.2f);
        }

        /// <summary>Checks that an initially active button starts transparent and restores its authored opacity.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Awake_ActiveFadesInFromCollapsedScale()
        {
            var button = _objects.Create("Button");
            button.SetActive(false);
            var group = button.AddComponent<CanvasGroup>();
            group.alpha = 0.6f;
            var animation = button.AddComponent<ButtonAnimation>();
            PrivateMember.SetField(animation, "_collapsedScale", 0.25f);
            UseSlowAnimation(animation);

            button.SetActive(true);

            Assert.That(animation.Active, Is.True);
            Assert.That(button.layer, Is.EqualTo(ShownLayer));
            Assert.That(group.alpha, Is.Zero);
            Assert.That(button.transform.localScale, Is.EqualTo(Vector3.one * 0.25f));
            yield return new WaitForSeconds(0.06f);
            Assert.That(group.alpha, Is.InRange(0.001f, 0.599f));
            Assert.That(button.transform.localScale.x, Is.GreaterThan(0.25f).And.LessThan(1f));
            yield return new WaitForSeconds(0.3f);
            Assert.That(group.alpha, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(button.transform.localScale, Is.EqualTo(Vector3.one));
        }

        /// <summary>Checks that the first enable honors a hidden button until it is explicitly shown.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Awake_InactiveStaysHiddenUntilShown()
        {
            var button = _objects.Create("Button");
            button.SetActive(false);
            var animation = button.AddComponent<ButtonAnimation>();
            animation.Active = false;
            button.SetActive(true);
            var group = button.GetComponent<CanvasGroup>();

            yield return new WaitForSeconds(0.2f);
            Assert.That(animation.Active, Is.False);
            Assert.That(button.layer, Is.EqualTo(HiddenLayer));
            Assert.That(group.alpha, Is.Zero);
            Assert.That(button.transform.localScale, Is.EqualTo(Vector3.zero));

            animation.SetActive(true);
            yield return new WaitForSeconds(0.2f);
            Assert.That(group.alpha, Is.EqualTo(1f));
            Assert.That(button.transform.localScale, Is.EqualTo(Vector3.one));
        }

        /// <summary>Checks that a same-frame hide cancels the entrance and zero-duration transitions settle immediately.</summary>
        [Test]
        public void Awake_ImmediateHideDoesNotFlash()
        {
            var (animation, _) = CreateButton(0f);
            var group = animation.GetComponent<CanvasGroup>();
            animation.SetActive(false);
            Assert.That(animation.gameObject.layer, Is.EqualTo(HiddenLayer));
            Assert.That(group.alpha, Is.Zero);

            PrivateMember.SetField(animation, "_animationDuration", 0f);
            animation.SetActive(true);
            Assert.That(group.alpha, Is.EqualTo(1f));
            Assert.That(animation.transform.localScale, Is.EqualTo(Vector3.one));
            animation.SetActive(false);
            Assert.That(group.alpha, Is.Zero);
            Assert.That(animation.gameObject.layer, Is.EqualTo(HiddenLayer));
        }

        /// <summary>Checks that the hold circle is configured as an empty radial fill on start.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Start_ConfiguresHoldCircle()
        {
            var (_, circle) = CreateButton(1f);
            circle.fillAmount = 0.7f;

            yield return null;

            Assert.That(circle.type, Is.EqualTo(Image.Type.Filled));
            Assert.That(circle.fillMethod, Is.EqualTo(Image.FillMethod.Radial360));
            Assert.That(circle.fillAmount, Is.EqualTo(0f));
            Assert.That(circle.color, Is.EqualTo(Color.white));
        }

        /// <summary>Checks that a click shrinks the button and releases it automatically.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Click_ShrinksAndRestores()
        {
            var (animation, _) = CreateButton(0f);
            yield return null;

            SetButton(true, true, false);
            yield return null;
            SetButton(false, false, false);
            yield return new WaitForSeconds(0.04f);
            Assert.That(animation.transform.localScale.x, Is.LessThan(1f));

            yield return new WaitForSeconds(0.3f);
            Assert.That(animation.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f));
            Assert.That(animation.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f));
        }

        /// <summary>Checks that holding long enough fills the circle completely and releasing restores the scale.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Hold_CompletesCircle()
        {
            var (animation, circle) = CreateButton(0.1f);
            yield return null;

            SetSensor(true, true, false);
            yield return null;
            yield return StepFrames(8, 0.02f);

            Assert.That(circle.fillAmount, Is.EqualTo(1f));
            Assert.That(animation.transform.localScale.x, Is.LessThan(1f));

            SetSensor(false, false, true);
            yield return null;
            SetSensor(false, false, false);
            yield return new WaitForSeconds(0.3f);

            Assert.That(animation.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f));
        }

        /// <summary>Checks that releasing before the hold time drains the circle again.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Hold_ReleasedEarlyDrainsCircle()
        {
            var (animation, circle) = CreateButton(2f);
            yield return null;

            SetButton(true, true, false);
            yield return null;
            yield return StepFrames(10, 0.02f);
            Assert.That(circle.fillAmount, Is.GreaterThan(0f));

            SetButton(false, false, true);
            yield return null;
            SetButton(false, false, false);
            yield return new WaitForSeconds(0.4f);

            Assert.That(circle.fillAmount, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(animation.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f));
        }

        /// <summary>Checks that a second source joining a held action does not reset the first source's hold progress.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Hold_SecondSourcePress_DoesNotResetProgress()
        {
            var (animation, _) = CreateButton(0.2f);
            yield return null;

            SetButton(true, true, false);
            yield return null;
            yield return StepFrames(4, 0.02f);
            var before = PrivateMember.GetField<float>(animation, "_holdTimer");
            Assert.That(before, Is.GreaterThan(0f));

            SetSensor(true, true, false);
            yield return null;

            Assert.That(PrivateMember.GetField<float>(animation, "_holdTimer"), Is.GreaterThan(before));
            Assert.That(PrivateMember.GetField<bool>(animation, "_holdCompleted"), Is.False);
        }

        /// <summary>Checks that re-reading one published frame does not keep advancing the hold timer.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Hold_SamePublishedFrame_DoesNotAdvanceTimer()
        {
            var (animation, _) = CreateButton(0.2f);
            yield return null;

            SetButton(true, true, false);
            yield return null;
            var before = PrivateMember.GetField<float>(animation, "_holdTimer");

            yield return new WaitForSeconds(0.1f);

            Assert.That(PrivateMember.GetField<float>(animation, "_holdTimer"), Is.EqualTo(before).Within(1e-5f));
        }

        /// <summary>Checks that a view-owned action drives feedback without an observer advancing or cancelling it.</summary>
        /// <returns>The button feedback coroutine.</returns>
        [UnityTest]
        public IEnumerator Observe_OnlyDisplaysTheOwnersSample()
        {
            var (animation, _) = CreateButton(1f);
            var action = new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A4);
            animation.Observe(action);
            InputSimulator.SetButton(ButtonZone.A1, true);
            InputSimulator.SetButton(ButtonZone.A4, true);
            InputSimulator.Step();
            yield return null;
            Assert.That(action.TryGetSnapshot(InputManager.CurrentUiFrame, out _), Is.False);
            Assert.That(PrivateMember.GetField<float>(animation, "_holdTimer"), Is.Zero);

            InputSimulator.SetButton(ButtonZone.A4, false);
            InputSimulator.Step();
            action.Sample(InputManager.CurrentUiFrame);
            yield return null;
            InputSimulator.SetButton(ButtonZone.A4, true);
            InputSimulator.Step(0.1f);
            action.Sample(InputManager.CurrentUiFrame);
            yield return null;
            Assert.That(PrivateMember.GetField<float>(animation, "_holdTimer"), Is.GreaterThan(0f));
            animation.enabled = false;
            Assert.That(action.TryGetSnapshot(InputManager.CurrentUiFrame, out var snapshot), Is.True);
            Assert.That(snapshot.IsPressed, Is.True);
            animation.enabled = true;
            InputSimulator.Step();
            yield return null;
            Assert.That(PrivateMember.GetField<float>(animation, "_holdTimer"), Is.Zero);
        }

        /// <summary>Checks that disabling the component resets the circle and the scale.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator OnDisable_ResetsState()
        {
            var (animation, circle) = CreateButton(2f);
            PrivateMember.SetField(animation, "_releasedScale", 1.2f);
            yield return null;
            SetButton(true, true, false);
            yield return null;
            yield return StepFrames(2, 0.02f);

            animation.enabled = false;

            Assert.That(circle.fillAmount, Is.EqualTo(0f));
            Assert.That(circle.color, Is.EqualTo(Color.white));
            Assert.That(animation.transform.localScale, Is.EqualTo(new Vector3(1.2f, 1.2f, 1.2f)));
        }

        /// <summary>Checks that hiding the button retracts it and hides its layer only after the retract finished.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SetActiveFalse_RetractsThenHides()
        {
            var (animation, _) = CreateButton(0f);
            UseSlowAnimation(animation);
            yield return new WaitForSeconds(0.15f);
            var shownLayer = animation.gameObject.layer;

            animation.SetActive(false);

            yield return new WaitForSeconds(0.05f);
            Assert.That(animation.Active, Is.False);
            Assert.That(animation.transform.localScale.x, Is.GreaterThan(0f).And.LessThan(1f));
            Assert.That(animation.gameObject.layer, Is.EqualTo(shownLayer), "a retracting button has to stay rendered");

            yield return new WaitForSeconds(0.4f);
            Assert.That(animation.transform.localScale.x, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(animation.gameObject.layer, Is.EqualTo(HiddenLayer));
        }

        /// <summary>Checks that showing a retracted button extends it back to the released scale.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SetActiveTrue_ExtendsFromCollapsedScale()
        {
            var (animation, _) = CreateButton(0f);
            UseSlowAnimation(animation);
            yield return new WaitForSeconds(0.15f);

            animation.SetActive(false);
            yield return new WaitForSeconds(0.4f);
            Assert.That(animation.gameObject.layer, Is.EqualTo(HiddenLayer));

            animation.SetActive(true);

            yield return new WaitForSeconds(0.05f);
            Assert.That(animation.Active, Is.True);
            Assert.That(animation.transform.localScale.x, Is.GreaterThan(0f).And.LessThan(1f));
            Assert.That(animation.gameObject.layer, Is.EqualTo(ShownLayer));

            yield return new WaitForSeconds(0.4f);
            Assert.That(animation.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f));
        }

        /// <summary>Checks that showing again during a retract reverses the animation and keeps the button visible.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SetActiveTrue_InterruptsRetract()
        {
            var (animation, _) = CreateButton(0f);
            UseSlowAnimation(animation);
            yield return new WaitForSeconds(0.15f);

            animation.SetActive(false);
            yield return new WaitForSeconds(0.08f);
            var group = animation.GetComponent<CanvasGroup>();
            var retractedAlpha = group.alpha;
            Assert.That(retractedAlpha, Is.GreaterThan(0f).And.LessThan(1f));
            var retractedScale = animation.transform.localScale.x;
            Assert.That(retractedScale, Is.GreaterThan(0f).And.LessThan(1f));

            animation.SetActive(true);
            Assert.That(group.alpha, Is.EqualTo(retractedAlpha));
            Assert.That(animation.transform.localScale.x, Is.EqualTo(retractedScale));

            yield return new WaitForSeconds(0.05f);
            Assert.That(group.alpha, Is.GreaterThan(retractedAlpha));
            Assert.That(
                animation.transform.localScale.x,
                Is.GreaterThan(retractedScale),
                "the extend has to continue from where the retract stopped");

            yield return new WaitForSeconds(0.5f);
            Assert.That(animation.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(animation.gameObject.layer, Is.EqualTo(ShownLayer), "an interrupted retract must not hide the button");
        }

        /// <summary>Checks that hiding again during an extend reverses the animation and hides the button.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SetActiveFalse_InterruptsExtend()
        {
            var (animation, _) = CreateButton(0f);
            UseSlowAnimation(animation);
            yield return new WaitForSeconds(0.15f);

            animation.SetActive(false);
            yield return new WaitForSeconds(0.4f);

            animation.SetActive(true);
            yield return new WaitForSeconds(0.08f);
            var group = animation.GetComponent<CanvasGroup>();
            var extendedAlpha = group.alpha;
            Assert.That(extendedAlpha, Is.GreaterThan(0f).And.LessThan(1f));
            var extendedScale = animation.transform.localScale.x;
            Assert.That(extendedScale, Is.GreaterThan(0f).And.LessThan(1f));

            animation.SetActive(false);
            Assert.That(group.alpha, Is.EqualTo(extendedAlpha));
            Assert.That(animation.transform.localScale.x, Is.EqualTo(extendedScale));

            yield return new WaitForSeconds(0.05f);
            Assert.That(group.alpha, Is.LessThan(extendedAlpha));
            Assert.That(animation.transform.localScale.x, Is.LessThan(extendedScale));

            yield return new WaitForSeconds(0.5f);
            Assert.That(animation.transform.localScale.x, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(animation.gameObject.layer, Is.EqualTo(HiddenLayer));
        }

        /// <summary>Checks that a hidden button ignores input and stays retracted.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Hidden_IgnoresInput()
        {
            var (animation, _) = CreateButton(0.1f);
            yield return null;

            animation.SetActive(false);
            yield return new WaitForSeconds(0.4f);

            SetButton(true, true, false);
            yield return null;
            SetButton(true, false, false);
            yield return new WaitForSeconds(0.1f);
            SetButton(false, false, true);
            yield return null;
            SetButton(false, false, false);
            yield return new WaitForSeconds(0.1f);

            Assert.That(animation.transform.localScale.x, Is.EqualTo(0f).Within(1e-3f));
        }

        /// <summary>Checks that activating the GameObject extends a retracted button again.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator OnEnable_ExtendsRetractedButton()
        {
            var (animation, _) = CreateButton(0f);
            UseSlowAnimation(animation);
            yield return new WaitForSeconds(0.15f);

            animation.SetActive(false);
            yield return new WaitForSeconds(0.4f);

            animation.gameObject.SetActive(false);
            animation.gameObject.SetActive(true);

            yield return new WaitForSeconds(0.05f);
            Assert.That(animation.Active, Is.True);
            Assert.That(animation.transform.localScale.x, Is.GreaterThan(0f).And.LessThan(1f));

            yield return new WaitForSeconds(0.4f);
            Assert.That(animation.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f));
        }

#if UNITY_EDITOR
        /// <summary>Checks the editor preview of the click animation and its cancellation.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Preview_PlaysAndStops()
        {
            var (animation, _) = CreateButton(0f);
            PrivateMember.SetField(animation, "_holdCircle", null);
            yield return null;

            animation.PlayClickAnimationPreview();
            yield return new WaitForSeconds(0.03f);
            Assert.That(animation.transform.localScale.x, Is.LessThan(1f));

            animation.StopAnimationPreview(new Vector3(2f, 2f, 2f));
            yield return new WaitForSeconds(0.1f);
            Assert.That(animation.transform.localScale, Is.EqualTo(new Vector3(2f, 2f, 2f)));
        }

        /// <summary>Checks that the extend and retract previews move the scale without changing the shown state.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Preview_ExtendAndRetractKeepShownState()
        {
            var (animation, _) = CreateButton(0f);
            UseSlowAnimation(animation);
            yield return null;
            var shownLayer = animation.gameObject.layer;

            animation.PlayRetractAnimationPreview();
            yield return new WaitForSeconds(0.5f);
            Assert.That(animation.transform.localScale.x, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(animation.Active, Is.True);
            Assert.That(animation.gameObject.layer, Is.EqualTo(shownLayer));

            animation.PlayExtendAnimationPreview();
            yield return new WaitForSeconds(0.5f);
            Assert.That(animation.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(animation.Active, Is.True);
            Assert.That(animation.gameObject.layer, Is.EqualTo(shownLayer));
        }

        /// <summary>Checks that the enabled/disabled preview switches through both states and ends enabled.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Preview_EnabledDisabledSwitchesStates()
        {
            var (animation, _) = CreateButton(0f);
            UseSlowAnimation(animation);
            yield return null;
            var shownLayer = animation.gameObject.layer;

            animation.PlayEnabledDisabledAnimationPreview();

            Assert.That(animation.Active, Is.False, "the preview starts by entering the disabled state");
            yield return new WaitForSeconds(0.1f);
            Assert.That(animation.transform.localScale.x, Is.GreaterThan(0f).And.LessThan(1f));
            Assert.That(animation.gameObject.layer, Is.EqualTo(shownLayer), "a retracting button has to stay rendered");

            yield return new WaitForSeconds(0.15f);
            Assert.That(animation.Active, Is.True, "the preview extends back to the enabled state");
            Assert.That(animation.gameObject.layer, Is.EqualTo(shownLayer));

            yield return new WaitForSeconds(0.25f);
            Assert.That(animation.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f));
        }

        /// <summary>Checks that stopping the enabled/disabled preview restores the shown state, layer and scale.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Preview_EnabledDisabledStopRestoresState()
        {
            var (animation, _) = CreateButton(0f);
            UseSlowAnimation(animation);
            yield return null;
            var restoredScale = new Vector3(2f, 2f, 2f);
            const int restoredLayer = 7;

            animation.PlayEnabledDisabledAnimationPreview();
            yield return new WaitForSeconds(0.05f);

            animation.StopAnimationPreview(restoredScale, false, restoredLayer);
            yield return new WaitForSeconds(0.1f);

            Assert.That(animation.Active, Is.False);
            Assert.That(animation.gameObject.layer, Is.EqualTo(restoredLayer));
            Assert.That(animation.transform.localScale, Is.EqualTo(restoredScale));
        }
#endif
    }
}
