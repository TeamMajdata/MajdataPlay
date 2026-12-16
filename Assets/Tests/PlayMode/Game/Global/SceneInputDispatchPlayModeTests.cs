using System;
using System.Collections;
using System.Reflection;
using System.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Calibrator;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.Scenes.PlayMode.Support;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Global.PlayMode
{
    /// <summary>
    /// Verifies that the real <see cref="GameUpdater"/> publishes the sampled input frame and dispatches it to the enabled
    /// manager of the active menu scene.
    /// </summary>
    public class SceneInputDispatchPlayModeTests : SceneTestBase
    {
        /// <summary>The temporary assets directory without calibration audio.</summary>
        private TemporaryDirectory _assets = null!;

        /// <summary>The fake device feeding the input manager.</summary>
        private FakeSceneInputDevice _device = null!;

        /// <summary>The button-ring device before the test installed the fake one.</summary>
        private object? _previousButtonRing;

        /// <summary>The touch-panel device before the test installed the fake one.</summary>
        private object? _previousTouchPanel;

        /// <summary>Creates the scene services and installs the fake input device.</summary>
        [SetUp]
        public void SetUp()
        {
            _assets = new TemporaryDirectory();
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.AssetsDirectory), _assets.Directory);
            // The frame is driven by the real updater, so the input delays must follow real time.
            MajTimeline.TimeProvider = MajTimeline.BuiltInTimeProviders.Span[0];
            InputSimulator.Reset();
            CreateSceneSwitcherStub();
            CreateAudioManager("bgm_select.mp3");
            _device = new FakeSceneInputDevice();
            var buttonRingType = typeof(InputManager).GetNestedType("ButtonRing", BindingFlags.NonPublic)!;
            _previousButtonRing = PrivateMember.GetStaticField<object?>(buttonRingType, "_device");
            PrivateMember.SetStaticField(buttonRingType, "_device", _device);
#if UNITY_STANDALONE
            var touchPanelType = typeof(InputManager).GetNestedType("TouchPanel", BindingFlags.NonPublic)!;
            _previousTouchPanel = PrivateMember.GetStaticField<object?>(touchPanelType, "_device");
            PrivateMember.SetStaticField(touchPanelType, "_device", _device);
#endif
        }

        /// <summary>Restores the input devices and removes the temporary assets.</summary>
        [TearDown]
        public void TearDown()
        {
            var buttonRingType = typeof(InputManager).GetNestedType("ButtonRing", BindingFlags.NonPublic)!;
            PrivateMember.SetStaticField(buttonRingType, "_device", _previousButtonRing);
#if UNITY_STANDALONE
            var touchPanelType = typeof(InputManager).GetNestedType("TouchPanel", BindingFlags.NonPublic)!;
            PrivateMember.SetStaticField(touchPanelType, "_device", _previousTouchPanel);
#endif
            if (MajdataPlay.Majdata<GameUpdater>.IsSingleton)
            {
                MajdataPlay.Majdata<GameUpdater>.Free();
            }
            if (MajdataPlay.Majdata<DummyLedRenderer>.IsSingleton)
            {
                MajdataPlay.Majdata<DummyLedRenderer>.Free();
            }
            if (MajdataPlay.Majdata<DummyTouchPanelRenderer>.IsSingleton)
            {
                MajdataPlay.Majdata<DummyTouchPanelRenderer>.Free();
            }
            _assets.Dispose();
        }

        /// <summary>Checks that a completed A5 click reaches the enabled calibrator manager through the real updater.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GameUpdater_DispatchesToEnabledSceneManager()
        {
            var canvas = CreateCanvas();
            var manager = AddInactive<CalibratorManager>("Calibrator");
            foreach (var field in new[] { "_avgOffset", "_offset1", "_offset2", "_offset3", "_offset4" })
            {
                PrivateMember.SetField(manager, field, CreateText(field, canvas));
            }
            Activate(manager);

            var ledger = AddInactive<DummyLedRenderer>("DummyLed");
            Activate(ledger);
            var touch = AddInactive<DummyTouchPanelRenderer>("DummyTouch");
            Activate(touch);

            var updaterRoot = InactiveObjects.Create(Objects, "GameUpdater");
            var updater = updaterRoot.AddComponent<GameUpdater>();
            PrivateMember.SetField(updater, "_onlineHeartbeatTask", new TaskCompletionSource<bool>().Task);
            var scene = SceneSwitcher.CurrentScene;
            PrivateMember.SetStaticProperty(typeof(SceneSwitcher), nameof(SceneSwitcher.CurrentScene), MajScenes.Calibrator);
            updaterRoot.SetActive(true);
            ExpectSceneSwitch();
            try
            {
                _device.Buttons[(int)ButtonZone.A5] = true;
                yield return WaitUntil(
                    () => PrivateMember.GetField<bool>(manager, "_isExited"),
                    2f);
                Assert.That(PrivateMember.GetField<bool>(manager, "_isExited"), Is.True);
            }
            finally
            {
                PrivateMember.SetStaticProperty(typeof(SceneSwitcher), nameof(SceneSwitcher.CurrentScene), scene);
                _device.Buttons[(int)ButtonZone.A5] = false;
            }
        }
    }

    /// <summary>Reports scripted button and touch states to the input manager without hardware.</summary>
    internal sealed class FakeSceneInputDevice : IButtonRingDevice, ITouchPanelDevice
    {
        /// <summary>Gets the reported button states.</summary>
        internal bool[] Buttons { get; } = new bool[12];

        /// <summary>Gets the reported thirty-five physical sensor slots.</summary>
        internal bool[] Sensors { get; } = new bool[35];

        /// <inheritdoc/>
        public bool IsConnected => true;

        /// <inheritdoc/>
        public void OnPreUpdate()
        {
        }

        /// <inheritdoc/>
        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            Buttons.AsSpan().CopyTo(states);
            hadOn.Clear();
            hadOff.Clear();
        }

        /// <inheritdoc/>
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            pressTicks.Clear();
            releaseTicks.Clear();
        }

        /// <inheritdoc/>
        public bool IsButtonCurrentlyOn(int index)
        {
            return Buttons[index];
        }

        /// <inheritdoc/>
        public void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            Sensors.AsSpan().CopyTo(states);
            hadOn.Clear();
            hadOff.Clear();
        }

        /// <inheritdoc/>
        public void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            pressTicks.Clear();
            releaseTicks.Clear();
        }

        /// <inheritdoc/>
        public bool IsSensorCurrentlyOn(int index)
        {
            return Sensors[index];
        }
    }
}
