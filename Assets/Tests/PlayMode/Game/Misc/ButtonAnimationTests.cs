using System;
using System.Collections;
using MajdataPlay.Behaviours.UI;
using MajdataPlay.IO;
using MajdataPlay.Tests;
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

        /// <summary>Creates the object tracker.</summary>
        [SetUp]
        public void SetUp()
        {
            _objects = new TestObjects();
            SetState("_buttonControlStates", (int)ButtonZone.A1, false, false, false);
            SetState("_sensorControlStates", (int)SensorArea.A1, false, false, false);
        }

        /// <summary>Destroys every object created by the test and clears the simulated input.</summary>
        [TearDown]
        public void TearDown()
        {
            _objects.Dispose();
            SetState("_buttonControlStates", (int)ButtonZone.A1, false, false, false);
            SetState("_sensorControlStates", (int)SensorArea.A1, false, false, false);
        }

        /// <summary>Writes one simulated control state.</summary>
        /// <param name="field">The input manager state array name.</param>
        /// <param name="index">The button or sensor index.</param>
        /// <param name="isPressed">Whether the control is held.</param>
        /// <param name="pressedThisFrame">Whether the control was pressed in this frame.</param>
        /// <param name="releasedThisFrame">Whether the control was released in this frame.</param>
        private static void SetState(string field, int index, bool isPressed, bool pressedThisFrame, bool releasedThisFrame)
        {
            var states = PrivateMember.GetStaticField<Array>(typeof(InputManager), field);
            var state = Activator.CreateInstance(states.GetType().GetElementType()!)!;
            PrivateMember.SetProperty(state, "IsPressed", isPressed);
            PrivateMember.SetProperty(state, "PressedThisFrame", pressedThisFrame);
            PrivateMember.SetProperty(state, "ReleasedThisFrame", releasedThisFrame);
            states.SetValue(state, index);
        }

        /// <summary>Simulates the A1 button.</summary>
        /// <param name="isPressed">Whether the button is held.</param>
        /// <param name="pressedThisFrame">Whether it was pressed in this frame.</param>
        /// <param name="releasedThisFrame">Whether it was released in this frame.</param>
        private static void SetButton(bool isPressed, bool pressedThisFrame, bool releasedThisFrame)
        {
            SetState("_buttonControlStates", (int)ButtonZone.A1, isPressed, pressedThisFrame, releasedThisFrame);
        }

        /// <summary>Simulates the A1 sensor.</summary>
        /// <param name="isPressed">Whether the sensor is held.</param>
        /// <param name="pressedThisFrame">Whether it was pressed in this frame.</param>
        /// <param name="releasedThisFrame">Whether it was released in this frame.</param>
        private static void SetSensor(bool isPressed, bool pressedThisFrame, bool releasedThisFrame)
        {
            SetState("_sensorControlStates", (int)SensorArea.A1, isPressed, pressedThisFrame, releasedThisFrame);
        }

        /// <summary>Creates an animated button bound to the A1 button and sensor with a hold circle.</summary>
        /// <param name="holdTriggerTime">The hold time, or zero for a click.</param>
        /// <returns>The animation component and its hold circle.</returns>
        private (ButtonAnimation Animation, Image Circle) CreateButton(float holdTriggerTime)
        {
            var circle = _objects.Add<Image>("Circle");
            var animation = _objects.Add<ButtonAnimation>("Button");
            PrivateMember.SetField(animation, "_bindButton", new[] { ButtonZone.A1 });
            PrivateMember.SetField(animation, "_bindSensor", new[] { SensorArea.A1 });
            PrivateMember.SetField(animation, "_holdCircle", circle);
            PrivateMember.SetField(animation, "_holdTriggerTime", holdTriggerTime);
            PrivateMember.SetField(animation, "_animationDuration", 0.05f);
            PrivateMember.SetField(animation, "_startColor", Color.white);
            PrivateMember.SetField(animation, "_endColor", Color.green);
            return (animation, circle);
        }

        /// <summary>Slows the animation down so the tests can observe it halfway.</summary>
        /// <param name="animation">The animation to slow down.</param>
        private static void UseSlowAnimation(ButtonAnimation animation)
        {
            PrivateMember.SetField(animation, "_animationDuration", 0.2f);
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
            SetSensor(true, false, false);
            yield return new WaitForSeconds(0.25f);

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
            SetButton(true, false, false);
            yield return new WaitForSeconds(0.3f);
            Assert.That(circle.fillAmount, Is.GreaterThan(0f));

            SetButton(false, false, true);
            yield return null;
            SetButton(false, false, false);
            yield return new WaitForSeconds(0.4f);

            Assert.That(circle.fillAmount, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(animation.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f));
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
            SetButton(true, false, false);
            yield return new WaitForSeconds(0.1f);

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
            yield return null;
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
            yield return null;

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
            yield return null;

            animation.SetActive(false);
            yield return new WaitForSeconds(0.08f);
            var retractedScale = animation.transform.localScale.x;
            Assert.That(retractedScale, Is.GreaterThan(0f).And.LessThan(1f));

            animation.SetActive(true);

            yield return new WaitForSeconds(0.05f);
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
            yield return null;

            animation.SetActive(false);
            yield return new WaitForSeconds(0.4f);

            animation.SetActive(true);
            yield return new WaitForSeconds(0.08f);
            var extendedScale = animation.transform.localScale.x;
            Assert.That(extendedScale, Is.GreaterThan(0f).And.LessThan(1f));

            animation.SetActive(false);

            yield return new WaitForSeconds(0.05f);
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
            yield return null;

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
