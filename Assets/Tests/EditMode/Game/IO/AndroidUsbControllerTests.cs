#nullable enable
using System;
using System.Collections.Generic;
using MajdataPlay.i18n;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using MajdataPlay.Settings;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies the Android USB controller device and its integration: one poll per frame shared by the three capability
    /// views, Oniimai frames and Maimoller HID reports through the shared Dao codec, independent channel retries, live
    /// installation in <see cref="GameDeviceManager"/>, the OFF path, and the three IO settings.
    /// </summary>
    public class AndroidUsbControllerTests
    {
        /// <summary>The capabilities published before a test installs a controller session.</summary>
        private (IButtonRingDevice? Ring, ITouchPanelDevice? Touch, ILedDevice? Led) _published;

        /// <summary>Records the published capabilities so that every test can restore them.</summary>
        [SetUp]
        public void RecordPublishedDevices()
        {
            GameDeviceManager.SetAndroidUsbController(null);
            _published = (GameDeviceManager.ButtonRing, GameDeviceManager.TouchPanel, GameDeviceManager.LedDevice);
        }

        /// <summary>Removes any controller session a test installed.</summary>
        [TearDown]
        public void RemoveControllerSession()
        {
            GameDeviceManager.SetAndroidUsbController(null);
        }

        /// <summary>Checks that the feature is off by default and that the OFF path installs nothing and calls no transport.</summary>
        [Test]
        public void Off_ByDefault_NoSessionNoBridgeNoLights()
        {
            var options = new IOOptions();
            Assert.That(options.AndroidUsbControllerEnabled, Is.False);
            Assert.That(GameDeviceManager.AndroidUsbController, Is.Null);
            Assert.That(GameDeviceManager.FallbackButtonRing, Is.Null);
            Assert.That(InputManager.IsAndroidUsbControllerEnabled, Is.False);
            var generation = GameDeviceManager.Generation;
            Assert.That(GameDeviceManager.SetAndroidUsbController(null), Is.Null);
            Assert.That(GameDeviceManager.Generation, Is.EqualTo(generation), "removing nothing republishes nothing");
            GameDeviceManager.ApplyAndroidUsbControllerSetting();
            Assert.That(GameDeviceManager.AndroidUsbController, Is.Null, "only the Android player creates a session");
        }

        /// <summary>
        /// Checks live enable and disable: the session publishes its three views, keeps the previous ring as fallback,
        /// is ticked once, and removing it stops Java and restores exactly the previous capabilities.
        /// </summary>
        [Test]
        public void LiveEnableDisable_PublishesViewsAndRestoresPreviousDevices()
        {
            var transport = new FakeTransport();
            var generation = GameDeviceManager.Generation;
            var controller = GameDeviceManager.SetAndroidUsbController(transport)!;

            Assert.That(controller, Is.Not.Null);
            Assert.That(GameDeviceManager.Generation, Is.Not.EqualTo(generation));
            Assert.That(GameDeviceManager.ButtonRing, Is.SameAs(controller.ButtonRing));
            Assert.That(GameDeviceManager.TouchPanel, Is.SameAs(controller.TouchPanel));
            Assert.That(GameDeviceManager.LedDevice, Is.SameAs(controller.LedDevice));
            Assert.That(GameDeviceManager.FallbackButtonRing, Is.SameAs(_published.Ring));
            Assert.That(InputManager.IsAndroidUsbControllerEnabled, Is.True);
            Assert.That(GameDeviceManager.SetAndroidUsbController(new FakeTransport()), Is.SameAs(controller),
                "enabling twice keeps the running session");

            GameDeviceManager.OnPreUpdate();
            Assert.That(transport.EnableCalls, Is.EqualTo(new[] { true }));
            Assert.That(transport.InputPolls, Is.EqualTo(1), "three views, one poll");

            GameDeviceManager.SetAndroidUsbController(null);
            Assert.That(transport.EnableCalls, Is.EqualTo(new[] { true, false }));
            Assert.That(GameDeviceManager.AndroidUsbController, Is.Null);
            Assert.That(GameDeviceManager.ButtonRing, Is.SameAs(_published.Ring));
            Assert.That(GameDeviceManager.TouchPanel, Is.SameAs(_published.Touch));
            Assert.That(GameDeviceManager.LedDevice, Is.SameAs(_published.Led));
            Assert.That(GameDeviceManager.FallbackButtonRing, Is.Null);

            var polls = transport.InputPolls;
            GameDeviceManager.OnPreUpdate();
            Assert.That(transport.InputPolls, Is.EqualTo(polls), "a removed session is never ticked again");
        }

        /// <summary>
        /// Checks the Oniimai frame path: held state, a complete press and release between frames, P1 at index 9, the
        /// connection flags, and that the views read without consuming.
        /// </summary>
        [Test]
        public void Oniimai_FrameDrivesViews()
        {
            var transport = new FakeTransport { Profile = "oniimai" };
            using var device = new AndroidUsbControllerDevice(transport, () => 0f, () => false);
            transport.Frames.Enqueue(Frame(heldButtons: 1L << AndroidControllerFrame.P1Bit, heldTouch: 1L << 3,
                buttonEdges: 1L << 0, touchEdges: 1L << 3, status: 3));
            device.OnPreUpdate();

            var states = new bool[35];
            var hadOn = new bool[35];
            var hadOff = new bool[35];
            device.TouchPanel.ReadTouchPanel(states, hadOn, hadOff);
            Assert.That(states[3], Is.True);
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(3), Is.True);
            Assert.That(device.TouchPanel.SensorClicks[3], Is.EqualTo(1));
            device.ButtonRing.ReadButtons(states, hadOn, hadOff);
            Assert.That(states[0], Is.False, "A1 was pressed and released before the frame");
            Assert.That(hadOn[0], Is.True);
            Assert.That(device.ButtonRing.ButtonClicks[0], Is.EqualTo(1));
            Assert.That(states[AndroidControllerFrame.P1ButtonIndex], Is.True);
            Assert.That(device.IsTouchConnected && device.IsButtonConnected, Is.True);

            device.ButtonRing.ReadButtons(states, hadOn, hadOff);
            Assert.That(hadOn[0], Is.True, "reading a view does not consume the frame");
            Assert.That(transport.InputPolls, Is.EqualTo(1));
        }

        /// <summary>
        /// Checks the Maimoller path: Android HID reports are decoded with <see cref="DaoProtocol.TryDecodeInput"/>, every
        /// report of a batch counts, and lights are encoded with <see cref="DaoProtocol.EncodeOutput"/> and sent once.
        /// </summary>
        [Test]
        public void Maimoller_HidReportsAndLightsUseDaoProtocol()
        {
            var transport = new FakeTransport { Profile = AndroidUsbControllerDevice.MaimollerProfileId, Status = AndroidUsbControllerDevice.StatusConnected };
            using var device = new AndroidUsbControllerDevice(transport, () => 0f, () => false);
            var pressed = DaoReport(sensorA: 0x01, ring: 0x02);
            var released = DaoReport(sensorA: 0x00, ring: 0x00);
            var held = DaoReport(sensorA: 0x00, ring: 0x00, sensorC: 0x02);
            transport.Batches.Enqueue(Batch(0, pressed, released, held));

            var colors = new Color[8];
            colors[0] = Color.red;
            device.LedDevice.WriteLeds(colors, 128);
            device.OnPreUpdate();

            Assert.That(device.TouchPanel.SensorClicks[0], Is.EqualTo(1), "a tap inside one batch is kept");
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(0), Is.False);
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(AndroidControllerFrame.RawC2Index), Is.True);
            Assert.That(device.ButtonRing.ButtonClicks[1], Is.EqualTo(1));
            Assert.That(device.ButtonRing.IsButtonCurrentlyOn(1), Is.False);
            Assert.That(device.IsTouchConnected, Is.True);
            Assert.That(transport.FramePolls, Is.Zero, "Maimoller input never uses the Java frame");

            Assert.That(transport.HidOutputs.Count, Is.EqualTo(1));
            var expected = new byte[DaoProtocol.MinOutputReportLength];
            DaoProtocol.EncodeOutput(expected, 0, colors, 128, 1f);
            Assert.That(ToBytes(transport.HidOutputs[0]), Is.EqualTo(expected));

            device.OnPreUpdate();
            Assert.That(transport.HidOutputs.Count, Is.EqualTo(1), "unchanged lights are not resent");
        }

        /// <summary>Checks that the Oniimai lighting frame packs eight ring colors and the cabinet grayscale.</summary>
        [Test]
        public void Oniimai_LightsPackRingAndCabinet()
        {
            var transport = new FakeTransport { Profile = "oniimai" };
            using var device = new AndroidUsbControllerDevice(transport, () => 0f, () => false);
            var colors = new Color[8];
            colors[7] = new Color32(1, 2, 3, 255);
            device.LedDevice.WriteLeds(colors, 0x40);
            device.OnPreUpdate();
            Assert.That(transport.Lights.Count, Is.EqualTo(1));
            Assert.That(transport.Lights[0][7], Is.EqualTo(0x010203));
            Assert.That(transport.Lights[0][8], Is.EqualTo(0x404040));

            device.Dispose();
            Assert.That(transport.Lights.Count, Is.EqualTo(2), "shutdown blanks the lights once");
            Assert.That(transport.Lights[1], Is.All.Zero);
            Assert.That(transport.EnableCalls, Is.EqualTo(new[] { true, false }));
        }

        /// <summary>Checks that a failing lighting channel backs off on its own while input keeps working.</summary>
        [Test]
        public void Retry_LightingFailureKeepsInput()
        {
            var now = 0f;
            var transport = new FakeTransport { Profile = "oniimai", FailLights = true };
            using var device = new AndroidUsbControllerDevice(transport, () => now, () => false);
            device.LedDevice.WriteLeds(new Color[8] { Color.white, Color.white, Color.white, Color.white,
                Color.white, Color.white, Color.white, Color.white }, 255);
            transport.Frames.Enqueue(Frame(0, 1L << 1, 0, 1L << 1, 1));
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(1), Is.True);
            Assert.That(transport.LightAttempts, Is.EqualTo(1));

            now = 0.5f;
            transport.Frames.Enqueue(Frame(0, 1L << 2, 0, 1L << 2, 1));
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(2), Is.True, "input continues during the lighting backoff");
            Assert.That(transport.LightAttempts, Is.EqualTo(1), "lighting waits for its backoff");

            now = 1.5f;
            transport.FailLights = false;
            device.OnPreUpdate();
            Assert.That(transport.LightAttempts, Is.EqualTo(2));
            Assert.That(transport.Lights.Count, Is.EqualTo(1));
        }

        /// <summary>Checks that an input failure releases every control and that input recovers after its backoff.</summary>
        [Test]
        public void Retry_InputFailureReleasesAndRecovers()
        {
            var now = 0f;
            var transport = new FakeTransport { Profile = "oniimai" };
            using var device = new AndroidUsbControllerDevice(transport, () => now, () => false);
            transport.Frames.Enqueue(Frame(1, 0, 1, 0, 2));
            device.OnPreUpdate();
            Assert.That(device.ButtonRing.IsButtonCurrentlyOn(0), Is.True);

            transport.FailInput = true;
            now = 0.1f;
            device.OnPreUpdate();
            Assert.That(device.ButtonRing.IsButtonCurrentlyOn(0), Is.False);
            Assert.That(device.IsButtonConnected, Is.False);

            transport.FailInput = false;
            transport.Frames.Enqueue(Frame(1, 0, 0, 0, 2));
            now = 0.5f;
            device.OnPreUpdate();
            Assert.That(device.ButtonRing.IsButtonCurrentlyOn(0), Is.False, "still backing off");
            now = 1.2f;
            device.OnPreUpdate();
            Assert.That(device.ButtonRing.IsButtonCurrentlyOn(0), Is.True);
        }

        /// <summary>Checks that only changes of the text-field focus cross to Java.</summary>
        [Test]
        public void TextFocus_OnlyChangesAreReported()
        {
            var focused = false;
            var transport = new FakeTransport { Profile = "oniimai" };
            using var device = new AndroidUsbControllerDevice(transport, () => 0f, () => focused);
            device.OnPreUpdate();
            device.OnPreUpdate();
            focused = true;
            device.OnPreUpdate();
            Assert.That(transport.FocusCalls, Is.EqualTo(new[] { false, true }));
        }

        /// <summary>Checks the defaults and the Degrees90/Degrees270 mapping of the three IO settings.</summary>
        [Test]
        public void Settings_DefaultsAndRotationDegrees()
        {
            var options = new IOOptions();
            Assert.That(options.AndroidUsbControllerEnabled, Is.EqualTo(SettingDefaults.IO.AndroidUsbControllerEnabled).And.False);
            Assert.That(options.ExternalDisplayOutput, Is.EqualTo(SettingDefaults.IO.ExternalDisplayOutput).And.False);
            Assert.That(options.ExternalDisplayRotation, Is.EqualTo(ExternalDisplayRotationOption.Degrees90));
            Assert.That(IOOptions.ToDegrees(ExternalDisplayRotationOption.Degrees90), Is.EqualTo(90));
            Assert.That(IOOptions.ToDegrees(ExternalDisplayRotationOption.Degrees270), Is.EqualTo(270));
            options.ExternalDisplayRotation = (ExternalDisplayRotationOption)7;
            Assert.That(options.ExternalDisplayRotation, Is.EqualTo(ExternalDisplayRotationOption.Degrees90));
        }

        /// <summary>
        /// Checks Android settings files: omitted entries keep the defaults, saved values round-trip by name, and an
        /// unknown stored rotation falls back to 90 degrees without failing the file.
        /// </summary>
        /// <param name="storedRotation">The stored rotation token.</param>
        /// <param name="expected">The expected rotation.</param>
        [TestCase("\"Degrees270\"", ExternalDisplayRotationOption.Degrees270)]
        [TestCase("\"degrees270\"", ExternalDisplayRotationOption.Degrees270)]
        [TestCase("\"Degrees180\"", ExternalDisplayRotationOption.Degrees90)]
        [TestCase("5", ExternalDisplayRotationOption.Degrees90)]
        [TestCase("null", ExternalDisplayRotationOption.Degrees90)]
        public void Settings_AndroidJsonReadsRotationSafely(string storedRotation, ExternalDisplayRotationOption expected)
        {
            var android = JsonOptions(SettingPlatform.Android);
            var omitted = JsonConvert.DeserializeObject<IOOptions>("{}", android)!;
            Assert.That(omitted.AndroidUsbControllerEnabled, Is.False);
            Assert.That(omitted.ExternalDisplayOutput, Is.False);
            Assert.That(omitted.ExternalDisplayRotation, Is.EqualTo(ExternalDisplayRotationOption.Degrees90));

            var json = "{\"AndroidUsbControllerEnabled\":true,\"ExternalDisplayOutput\":true,\"ExternalDisplayRotation\":"
                + storedRotation + "}";
            var read = JsonConvert.DeserializeObject<IOOptions>(json, android)!;
            Assert.That(read.AndroidUsbControllerEnabled, Is.True);
            Assert.That(read.ExternalDisplayOutput, Is.True);
            Assert.That(read.ExternalDisplayRotation, Is.EqualTo(expected));

            var written = JObject.Parse(JsonConvert.SerializeObject(read, android));
            Assert.That(written["ExternalDisplayRotation"]!.Value<string>(), Is.EqualTo(expected.ToString()));
            Assert.That(written["AndroidUsbControllerEnabled"]!.Value<bool>(), Is.True);
        }

        /// <summary>Checks that desktop and iOS settings files neither read nor write the Android controller options.</summary>
        /// <param name="platform">The non-Android platform.</param>
        [TestCase(SettingPlatform.Windows)]
        [TestCase(SettingPlatform.IOS)]
        public void Settings_OtherPlatformsIgnoreControllerOptions(SettingPlatform platform)
        {
            var options = JsonOptions(platform);
            var read = JsonConvert.DeserializeObject<IOOptions>(
                "{\"AndroidUsbControllerEnabled\":true,\"ExternalDisplayOutput\":true,\"ExternalDisplayRotation\":\"Degrees270\"}",
                options)!;
            Assert.That(read.AndroidUsbControllerEnabled, Is.False);
            Assert.That(read.ExternalDisplayRotation, Is.EqualTo(ExternalDisplayRotationOption.Degrees90));
            var written = JObject.Parse(JsonConvert.SerializeObject(new IOOptions(), options));
            Assert.That(written.ContainsKey("AndroidUsbControllerEnabled"), Is.False);
            Assert.That(written.ContainsKey("ExternalDisplayOutput"), Is.False);
            Assert.That(written.ContainsKey("ExternalDisplayRotation"), Is.False);
        }

        /// <summary>Checks that the IO menu shows the three options and keeps the nested input device options hidden.</summary>
        [Test]
        public void Settings_IOMenuListsOnlyControllerOptions()
        {
            var names = new List<string>();
            foreach (var property in SettingReflectionCache.GetVisibleProperties(typeof(IOOptions)))
            {
                names.Add(property.Name);
            }
            Assert.That(names, Does.Contain(nameof(IOOptions.AndroidUsbControllerEnabled)));
            Assert.That(names, Does.Contain(nameof(IOOptions.ExternalDisplayOutput)));
            Assert.That(names, Does.Contain(nameof(IOOptions.ExternalDisplayRotation)));
            Assert.That(names, Does.Not.Contain(nameof(IOOptions.InputDevice)));
        }

        /// <summary>Checks that every bundled language and the template name the IO menu, the options and their values.</summary>
        /// <param name="code">The language code.</param>
        [TestCase("en-US")]
        [TestCase("ja-JP")]
        [TestCase("zh-CN")]
        [TestCase("zh-TW")]
        public void Settings_TranslatedInEveryBundledLanguage(string code)
        {
            var translations = Localization.Parse(Resources.Load<TextAsset>("Langs/" + code).text)!.GetTranslations();
            var template = JArray.Parse(Resources.Load<TextAsset>("Langs/template.tpl").text).ToObject<string[]>()!;
            foreach (var key in SettingKeys())
            {
                Assert.That(translations.ContainsKey(key), Is.True, $"{code} {key}");
                Assert.That(template, Does.Contain(key), key);
            }
        }

        /// <summary>Gets the localization keys of the three IO settings.</summary>
        /// <returns>The keys.</returns>
        private static IEnumerable<string> SettingKeys()
        {
            yield return "MAJSETTING_CATEGORY_IO";
            foreach (var name in new[] { "AndroidUsbControllerEnabled", "ExternalDisplayOutput", "ExternalDisplayRotation" })
            {
                yield return "MAJSETTING_PROPERTY_" + name;
                yield return "MAJSETTING_PROPERTY_" + name + "_DESC";
            }
            yield return "MAJSETTING_PROPERTY_ExternalDisplayRotation_OPTION_Degrees90";
            yield return "MAJSETTING_PROPERTY_ExternalDisplayRotation_OPTION_Degrees270";
            yield return "MAJSETTING_ANDROID_CONTROLLER_OPTION_True";
            yield return "MAJSETTING_ANDROID_CONTROLLER_OPTION_False";
        }

        /// <summary>Creates settings reader options for a fixed platform, like the game's settings reader.</summary>
        /// <param name="platform">The platform whose exclusions apply.</param>
        /// <returns>The serializer settings.</returns>
        private static JsonSerializerSettings JsonOptions(SettingPlatform platform)
        {
            return new JsonSerializerSettings
            {
                ObjectCreationHandling = ObjectCreationHandling.Replace,
                ContractResolver = new SettingContractResolver(platform),
                Converters = { new StringEnumConverter() }
            };
        }

        /// <summary>Builds a Java input frame.</summary>
        /// <param name="heldButtons">The buttons held now.</param>
        /// <param name="heldTouch">The physical touch held now.</param>
        /// <param name="buttonEdges">The button rising edges.</param>
        /// <param name="touchEdges">The touch rising edges.</param>
        /// <param name="status">The status flags.</param>
        /// <returns>The frame.</returns>
        private static long[] Frame(long heldButtons, long heldTouch, long buttonEdges, long touchEdges, long status)
        {
            return new[]
            {
                heldButtons | buttonEdges, heldTouch | touchEdges, buttonEdges, touchEdges, status, heldButtons, heldTouch
            };
        }

        /// <summary>Builds a normalized Dao input report.</summary>
        /// <param name="sensorA">The A sensor bits.</param>
        /// <param name="ring">The ring button bits.</param>
        /// <param name="sensorC">The C1 and C2 bits.</param>
        /// <returns>The report, starting with report ID 1.</returns>
        private static byte[] DaoReport(byte sensorA, byte ring, byte sensorC = 0)
        {
            var report = new byte[DaoProtocol.MinInputReportLength];
            report[0] = 1;
            report[1] = sensorA;
            report[3] = sensorC;
            report[6] = ring;
            return report;
        }

        /// <summary>Builds a Java HID report batch.</summary>
        /// <param name="flags">The batch flags.</param>
        /// <param name="reports">The reports in arrival order.</param>
        /// <returns>The batch as the generated wrapper returns it.</returns>
        private static sbyte[] Batch(byte flags, params byte[][] reports)
        {
            var bytes = new List<byte> { flags };
            foreach (var report in reports)
            {
                bytes.Add((byte)report.Length);
                bytes.AddRange(report);
            }
            var batch = new sbyte[bytes.Count];
            for (var i = 0; i < batch.Length; i++)
            {
                batch[i] = unchecked((sbyte)bytes[i]);
            }
            return batch;
        }

        /// <summary>Converts a wrapper byte array back to bytes.</summary>
        /// <param name="value">The signed bytes.</param>
        /// <returns>The unsigned bytes.</returns>
        private static byte[] ToBytes(sbyte[] value)
        {
            var bytes = new byte[value.Length];
            for (var i = 0; i < value.Length; i++)
            {
                bytes[i] = unchecked((byte)value[i]);
            }
            return bytes;
        }

        /// <summary>Records the calls the device makes to Java and replays scripted input.</summary>
        private sealed class FakeTransport : IAndroidUsbControllerTransport
        {
            /// <summary>Gets or sets the bound profile.</summary>
            public string Profile { get; set; } = string.Empty;
            /// <summary>Gets or sets the controller status code.</summary>
            public int Status { get; set; }
            /// <summary>Gets or sets whether input reads throw.</summary>
            public bool FailInput { get; set; }
            /// <summary>Gets or sets whether lighting writes throw.</summary>
            public bool FailLights { get; set; }
            /// <summary>Gets the Java frames returned by the next input reads.</summary>
            public Queue<long[]> Frames { get; } = new();
            /// <summary>Gets the HID batches returned by the next report reads.</summary>
            public Queue<sbyte[]> Batches { get; } = new();
            /// <summary>Gets the session switch calls.</summary>
            public List<bool> EnableCalls { get; } = new();
            /// <summary>Gets the text-focus calls.</summary>
            public List<bool> FocusCalls { get; } = new();
            /// <summary>Gets the delivered Java lighting frames.</summary>
            public List<int[]> Lights { get; } = new();
            /// <summary>Gets the delivered HID output reports.</summary>
            public List<sbyte[]> HidOutputs { get; } = new();
            /// <summary>Gets the number of input reads of either kind.</summary>
            public int InputPolls { get; private set; }
            /// <summary>Gets the number of Java frame reads.</summary>
            public int FramePolls { get; private set; }
            /// <summary>Gets the number of lighting attempts, failed or not.</summary>
            public int LightAttempts { get; private set; }

            /// <inheritdoc/>
            public void SetEnabled(bool enabled)
            {
                EnableCalls.Add(enabled);
            }

            /// <inheritdoc/>
            public long[]? PollInput()
            {
                InputPolls++;
                FramePolls++;
                if (FailInput)
                {
                    throw new InvalidOperationException("input failed");
                }
                return Frames.Count > 0 ? Frames.Dequeue() : new long[AndroidControllerFrame.FrameLength];
            }

            /// <inheritdoc/>
            public sbyte[]? PollHidReports()
            {
                InputPolls++;
                if (FailInput)
                {
                    throw new InvalidOperationException("input failed");
                }
                return Batches.Count > 0 ? Batches.Dequeue() : Array.Empty<sbyte>();
            }

            /// <inheritdoc/>
            public bool SubmitHidOutput(sbyte[] report)
            {
                HidOutputs.Add((sbyte[])report.Clone());
                return true;
            }

            /// <inheritdoc/>
            public void SubmitLights(int[] rgb)
            {
                LightAttempts++;
                if (FailLights)
                {
                    throw new InvalidOperationException("lights failed");
                }
                Lights.Add((int[])rgb.Clone());
            }

            /// <inheritdoc/>
            public int ControllerStatus()
            {
                return Status;
            }

            /// <inheritdoc/>
            public string ControllerProfile()
            {
                return Profile;
            }

            /// <inheritdoc/>
            public bool LightsConnected()
            {
                return Lights.Count > 0;
            }

            /// <inheritdoc/>
            public void SetTextInputFocused(bool focused)
            {
                FocusCalls.Add(focused);
            }
        }
    }
}
