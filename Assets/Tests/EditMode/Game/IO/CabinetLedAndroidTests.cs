#if UNITY_ANDROID
using System;
using System.Collections.Generic;
using MajdataPlay;
using MajdataPlay.IO;
using MajdataPlay.Timer;
using NUnit.Framework;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies that the Android USB controller session switches the static <see cref="CabinetLed"/> like an enabled
    /// standalone cabinet: enabling starts the ring and the cabinet light white at full brightness, the game's levels
    /// then reach the output, and disabling turns every light black. The light setters are conditional on the player
    /// platforms, so the Editor calls them through reflection.
    /// </summary>
    public class CabinetLedAndroidTests
    {
        /// <summary>The static array fields of <see cref="CabinetLed"/> restored after each test.</summary>
        private static readonly string[] s_arrayFields = { "_ledColors", "_ledRingDevices", "_ledCommFuncs", "_ledLinearFuncs", "_ledSineFuncs" };

        /// <summary>The nested LED facade type of the output manager.</summary>
        private static readonly Type s_ledDeviceType = typeof(OutputManager).GetNestedType("LedDevice", System.Reflection.BindingFlags.NonPublic)!;

        /// <summary>The copies of the static arrays before the test.</summary>
        private readonly Dictionary<string, Array> _savedArrays = new();

        /// <summary>The cabinet light before the test.</summary>
        private object? _savedCabinetLight;

        /// <summary>The enabled flag before the test.</summary>
        private bool _savedEnabled;

        /// <summary>The last update time before the test.</summary>
        private TimeSpan _savedLastUpdate;

        /// <summary>The output device before the test.</summary>
        private object? _savedOutputDevice;

        /// <summary>The time provider before the test.</summary>
        private ITimeProvider _savedTimeProvider = null!;

        /// <summary>The manual clock driving the effects.</summary>
        private ManualTimeProvider _clock = null!;

        /// <summary>The scripted device receiving the output.</summary>
        private FakeInputDevice _output = null!;

        /// <summary>The LED preview colors before the test.</summary>
        private Color[] _savedPreview = Array.Empty<Color>();

        /// <summary>Saves the static state, installs the clock and the output device, and resets the lights.</summary>
        [SetUp]
        public void SetUp()
        {
            foreach (var name in s_arrayFields)
            {
                _savedArrays[name] = (Array)PrivateMember.GetStaticField<Array>(typeof(CabinetLed), name).Clone();
            }
            _savedCabinetLight = PrivateMember.GetStaticField<object?>(typeof(CabinetLed), "_cabinetLight");
            _savedEnabled = CabinetLed.IsEnabled;
            _savedLastUpdate = PrivateMember.GetStaticField<TimeSpan>(typeof(CabinetLed), "_lastUpdateTime");
            _savedOutputDevice = PrivateMember.GetStaticField<object?>(s_ledDeviceType, "_device");
            _savedTimeProvider = MajTimeline.TimeProvider;
            _savedPreview = (Color[])Preview().Clone();

            _clock = new ManualTimeProvider { Ticks = TimeSpan.FromSeconds(10).Ticks };
            MajTimeline.TimeProvider = _clock;
            _output = new FakeInputDevice();
            PrivateMember.SetStaticField(s_ledDeviceType, "_device", _output);
            // Init runs automatically before the first scene load; on Android it leaves every light black and disabled.
            PrivateMember.InvokeStatic(typeof(CabinetLed), "Init");
        }

        /// <summary>Restores the static state.</summary>
        [TearDown]
        public void TearDown()
        {
            foreach (var pair in _savedArrays)
            {
                Array.Copy(pair.Value, PrivateMember.GetStaticField<Array>(typeof(CabinetLed), pair.Key), pair.Value.Length);
            }
            PrivateMember.SetStaticField(typeof(CabinetLed), "_cabinetLight", _savedCabinetLight);
            PrivateMember.SetStaticProperty(typeof(CabinetLed), nameof(CabinetLed.IsEnabled), _savedEnabled);
            PrivateMember.SetStaticField(typeof(CabinetLed), "_lastUpdateTime", _savedLastUpdate);
            PrivateMember.SetStaticField(s_ledDeviceType, "_device", _savedOutputDevice);
            MajTimeline.TimeProvider = _savedTimeProvider;
            Array.Copy(_savedPreview, Preview(), _savedPreview.Length);
        }

        /// <summary>Checks that a new controller session starts white like an enabled standalone cabinet.</summary>
        [Test]
        public void Enabling_StartsWhiteLikeAStandaloneCabinet()
        {
            Assert.That(CabinetLed.IsEnabled, Is.False, "Android starts without a controller session");

            CabinetLed.SetAndroidUsbControllerEnabled(true);
            Pump(TimeSpan.FromMilliseconds(16));

            Assert.That(CabinetLed.IsEnabled, Is.True);
            Assert.That(_output.LastColors, Is.All.EqualTo(Color.white));
            Assert.That(_output.LastCabinetBrightness, Is.EqualTo(255),
                "the cabinet light is on before the next scene sets it");
        }

        /// <summary>Checks that the game's ring colors and cabinet level reach the output during a session.</summary>
        [Test]
        public void Enabled_PublishesTheGameLevels()
        {
            CabinetLed.SetAndroidUsbControllerEnabled(true);

            PrivateMember.InvokeStatic(typeof(CabinetLed), nameof(CabinetLed.SetAllLight), Color.red);
            PrivateMember.InvokeStatic(typeof(CabinetLed), nameof(CabinetLed.SetCabinetLight), 0.5f);
            Pump(TimeSpan.Zero);

            Assert.That(_output.LastColors, Is.All.EqualTo(Color.red));
            Assert.That((int)_output.LastCabinetBrightness, Is.InRange(127, 128));
        }

        /// <summary>
        /// Checks that ending a session turns every light black and that the next session starts white again instead of
        /// keeping the previous session's levels.
        /// </summary>
        [Test]
        public void Disabling_TurnsEveryLightBlackAndTheNextSessionStartsWhite()
        {
            CabinetLed.SetAndroidUsbControllerEnabled(true);
            PrivateMember.InvokeStatic(typeof(CabinetLed), nameof(CabinetLed.SetAllLight), Color.red);
            PrivateMember.InvokeStatic(typeof(CabinetLed), nameof(CabinetLed.SetCabinetLight), 0.25f);
            Pump(TimeSpan.Zero);

            CabinetLed.SetAndroidUsbControllerEnabled(false);
            Assert.That(CabinetLed.IsEnabled, Is.False);
            var lights = PrivateMember.GetStaticField<Array>(typeof(CabinetLed), "_ledRingDevices");
            var cabinet = PrivateMember.GetStaticField<object>(typeof(CabinetLed), "_cabinetLight");
            foreach (var light in lights)
            {
                Assert.That(Current(light!), Is.EqualTo(Color.black), "a disabled ring lamp is black");
            }
            Assert.That(Current(cabinet), Is.EqualTo(Color.black), "a disabled cabinet light is black");

            CabinetLed.SetAndroidUsbControllerEnabled(true);
            Pump(TimeSpan.FromMilliseconds(16));

            Assert.That(_output.LastColors, Is.All.EqualTo(Color.white));
            Assert.That(_output.LastCabinetBrightness, Is.EqualTo(255));
        }

        /// <summary>
        /// Codex case: a timed red ring effect still runs when the session ends. Disabling clears the preview to black,
        /// and the first update of the next session publishes white instead of the leftover red.
        /// </summary>
        [Test]
        public void Disabling_EndsATimedEffectAndClearsThePreview()
        {
            CabinetLed.SetAndroidUsbControllerEnabled(true);
            Pump(TimeSpan.FromMilliseconds(16));
            Assert.That(_output.LastColors, Is.All.EqualTo(Color.white), "the first session starts white");

            for (var i = 0; i < 8; i++)
            {
                PrivateMember.InvokeStatic(typeof(CabinetLed), nameof(CabinetLed.SetButtonLightWithTimeout), Color.red, i,
                    TimeSpan.FromSeconds(5));
            }
            Pump(TimeSpan.FromMilliseconds(16));
            Assert.That(_output.LastColors, Is.All.EqualTo(Color.red), "the timed red effect runs");
            Assert.That(Preview(), Is.All.EqualTo(Color.red), "the preview shows the timed red effect");

            CabinetLed.SetAndroidUsbControllerEnabled(false);
            Assert.That(Preview(), Is.All.EqualTo(Color.black), "disabling clears the preview");

            CabinetLed.SetAndroidUsbControllerEnabled(true);
            Pump(TimeSpan.FromMilliseconds(16));
            Assert.That(_output.LastColors, Is.All.EqualTo(Color.white),
                "the first update of the next session publishes white, not the leftover red");
            Assert.That(Preview(), Is.All.EqualTo(Color.white), "the preview follows the new session");
        }

        /// <summary>Returns the ring colors the LED preview shows.</summary>
        /// <returns>The preview's static color buffer.</returns>
        private static Color[] Preview()
        {
            return PrivateMember.GetStaticField<Color[]>(typeof(DummyLedRenderer), "_ledRingColors");
        }

        /// <summary>Advances the clock and runs one LED frame.</summary>
        /// <param name="elapsed">The time to advance first.</param>
        private void Pump(TimeSpan elapsed)
        {
            _clock.Advance(elapsed);
            PrivateMember.InvokeStatic(typeof(CabinetLed), nameof(CabinetLed.OnLateUpdate));
        }

        /// <summary>Returns the color a light shows after its effect is updated once without elapsed time.</summary>
        /// <param name="light">A private <c>CabinetLed.Led</c>.</param>
        /// <returns>The light's current color.</returns>
        private static Color Current(object light)
        {
            var function = PrivateMember.GetProperty<ILedUpdateFunction>(light, "UpdateFunction");
            function.Update(0f);
            return function.Current;
        }
    }
}
#endif
