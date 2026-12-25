using System.Collections;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
using MajdataPlay.Tests.Game.GamePlay.PlayMode.Support;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.GamePlay.PlayMode
{
    /// <summary>Checks how the end-of-track prompt consumes the scene's published touch presses.</summary>
    public class SkipButtonPlayModeTests
    {
        /// <summary>Tracks the temporary prompts.</summary>
        private TestObjects _objects = null!;

        /// <summary>Restores the settings after each test.</summary>
        private GamePlaySettingsScope _settings = null!;

        /// <summary>Input publisher isolated from the device manager.</summary>
        private GamePlayInputFrames _input = null!;

        /// <summary>Installs default settings and a fresh input publisher.</summary>
        [SetUp]
        public void SetUp()
        {
            _objects = new TestObjects();
            _settings = new GamePlaySettingsScope();
            _input = new GamePlayInputFrames();
        }

        /// <summary>Destroys the prompts and restores the settings.</summary>
        [TearDown]
        public void TearDown()
        {
            _objects.Dispose();
            _settings.Dispose();
        }

        /// <summary>Checks that the prompt accepts a fresh press on each rotated sensor.</summary>
        /// <param name="rotation">Gameplay display rotation.</param>
        /// <param name="first">First physical B area.</param>
        /// <param name="second">Second physical B area.</param>
        /// <param name="edge">Physical E area.</param>
        [TestCase(GameplayScreenRotationAngleOption.Zero, SensorArea.B4, SensorArea.B5, SensorArea.E5)]
        [TestCase(GameplayScreenRotationAngleOption._90, SensorArea.B6, SensorArea.B7, SensorArea.E7)]
        [TestCase(GameplayScreenRotationAngleOption._180, SensorArea.B8, SensorArea.B1, SensorArea.E1)]
        [TestCase(GameplayScreenRotationAngleOption._270, SensorArea.B2, SensorArea.B3, SensorArea.E3)]
        public void Awake_RotatesTheBoundSensors(GameplayScreenRotationAngleOption rotation,
            SensorArea first, SensorArea second, SensorArea edge)
        {
            _settings.SystemSettings.Rendering.GameplayScreenRotationAngle = rotation;
            foreach (var sensor in new[] { first, second, edge })
            {
                var button = CreateReadyButton();
                Assert.That(Press(button, SensorArea.C), Is.False);
                Assert.That(Press(button, sensor), Is.True);
            }
        }

        /// <summary>Checks that holding through the delay or releasing cannot trigger the prompt.</summary>
        /// <returns>The coroutine waiting for the prompt to become ready.</returns>
        [UnityTest]
        public IEnumerator OnEnable_RequiresANewPressAfterTheDelay()
        {
            var button = _objects.Add<SkipButton>();
            Assert.That(Press(button, SensorArea.B4), Is.False);
            yield return new WaitForSeconds(1.1f);
            Assert.That(Press(button, SensorArea.B4), Is.False);
            Assert.That(Press(button, null), Is.False);
            Assert.That(Press(button, SensorArea.B4), Is.True);
        }

        /// <summary>Checks that disabling a prompt prevents handling and re-enabling restarts its delay.</summary>
        [Test]
        public void OnDisable_StopsConsumptionAndReactivationWaitsAgain()
        {
            var button = CreateReadyButton();
            button.gameObject.SetActive(false);
            Assert.That(Press(button, SensorArea.B4), Is.False);
            button.gameObject.SetActive(true);
            Assert.That(Press(button, SensorArea.B5), Is.False);
        }

        /// <summary>Checks that a blocked press never leaks through and another eligible press can win only once.</summary>
        [Test]
        public void TryConsume_RespectsNoteClaimsAndTriggersOnlyOnce()
        {
            var button = CreateReadyButton();
            Assert.That(Press(button, SensorArea.B4, blocked: true), Is.False);
            Assert.That(Press(button, SensorArea.B4), Is.False);
            Assert.That(Press(button, SensorArea.E5), Is.True);
            Assert.That(Press(button, SensorArea.B5), Is.False);
        }

        /// <summary>Creates an active prompt with its initial delay already elapsed.</summary>
        /// <returns>A ready skip prompt.</returns>
        private SkipButton CreateReadyButton()
        {
            var button = _objects.Add<SkipButton>();
            PrivateMember.SetField(button, "_readyAt", -1d);
            return button;
        }

        /// <summary>Publishes one touch or a neutral frame and verifies the resulting ownership.</summary>
        /// <param name="button">The prompt under test.</param>
        /// <param name="area">The held sensor, or null to release all sensors.</param>
        /// <param name="blocked">Whether the note layer has reserved this area.</param>
        /// <returns>Whether the prompt accepted a new press.</returns>
        private bool Press(SkipButton button, SensorArea? area, bool blocked = false)
        {
            var mask = area.HasValue ? UiInputSource.From(area.Value).Bit : 0UL;
            var context = new UiInputContext(_input.Publish(mask));
            if (blocked)
            {
                context.BlockSources(mask);
            }
            var triggered = button.TryConsume(ref context);
            Assert.That(context.Consumed, Is.EqualTo(blocked || triggered ? mask : 0UL));
            return triggered;
        }
    }
}
