#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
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
    /// Verifies the Android USB controller device on the generic Java transport, simulated by
    /// <see cref="FakeJavaUsbTransport"/>: the candidate rules and selection, one poll per frame shared by the three
    /// capability views, onii-mai touch, IO4 and keyboard records and Maimoller HID reports through the shared Dao codec,
    /// gaps, reconnects and the neutral gate, independent channel retries and lamp failures, the acknowledged LED worker,
    /// the dashboard diagnostics, live installation in <see cref="GameDeviceManager"/> with the live handover of the
    /// input facade, the OFF path, and the three IO settings.
    /// </summary>
    public class AndroidUsbControllerTests
    {
        /// <summary>The capabilities published before a test installs a controller session.</summary>
        private (IButtonRingDevice? Ring, ITouchPanelDevice? Touch, ILedDevice? Led) _published;

        /// <summary>The facade and device-manager bindings before the test.</summary>
        private FacadeSnapshot _facades = null!;

        /// <summary>Records the published capabilities and facade bindings so that every test can restore them.</summary>
        [SetUp]
        public void RecordPublishedDevices()
        {
            GameDeviceManager.SetAndroidUsbController(null);
            _published = (GameDeviceManager.ButtonRing, GameDeviceManager.TouchPanel, GameDeviceManager.LedDevice);
            _facades = new FacadeSnapshot();
        }

        /// <summary>Removes any controller session a test installed and restores the facade bindings.</summary>
        [TearDown]
        public void RemoveControllerSession()
        {
            GameDeviceManager.SetAndroidUsbController(null);
            _facades.Restore();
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
            var republished = 0;
            Action count = () => republished++;
            GameDeviceManager.DevicesRepublished += count;
            try
            {
                Assert.That(GameDeviceManager.SetAndroidUsbController(null), Is.Null);
                GameDeviceManager.ApplyAndroidUsbControllerSetting();
            }
            finally
            {
                GameDeviceManager.DevicesRepublished -= count;
            }
            Assert.That(republished, Is.Zero, "removing nothing republishes nothing");
            Assert.That(GameDeviceManager.AndroidUsbController, Is.Null, "only the Android player creates a session");
        }

        /// <summary>
        /// Checks live enable and disable: the session publishes its three views, keeps the previous ring as fallback,
        /// makes no JNI call before its first update, then installs the candidate rules once and drains one batch per
        /// frame; removing it stops Java and restores exactly the previous capabilities.
        /// </summary>
        [Test]
        public void LiveEnableDisable_PublishesViewsAndRestoresPreviousDevices()
        {
            var java = new FakeJavaUsbTransport();
            var republished = 0;
            Action count = () => republished++;
            GameDeviceManager.DevicesRepublished += count;
            var controller = GameDeviceManager.SetAndroidUsbController(java)!;

            Assert.That(controller, Is.Not.Null);
            Assert.That(republished, Is.EqualTo(1), "initialized facades read the new devices");
            Assert.That(GameDeviceManager.ButtonRing, Is.SameAs(controller.ButtonRing));
            Assert.That(GameDeviceManager.TouchPanel, Is.SameAs(controller.TouchPanel));
            Assert.That(GameDeviceManager.LedDevice, Is.SameAs(controller.LedDevice));
            Assert.That(GameDeviceManager.FallbackButtonRing, Is.SameAs(_published.Ring));
            Assert.That(InputManager.IsAndroidUsbControllerEnabled, Is.True);
            Assert.That(GameDeviceManager.SetAndroidUsbController(new FakeJavaUsbTransport()), Is.SameAs(controller),
                "enabling twice keeps the running session");
            Assert.That(java.EnableCalls, Is.Empty, "no JNI call before the first update");

            GameDeviceManager.OnPreUpdate();
            Assert.That(java.EnableCalls.Count, Is.EqualTo(1));
            Assert.That(java.EnableCalls[0].Enabled, Is.True);
            Assert.That(java.EnableCalls[0].Rules, Does.Contain("\"profile\":\"rosen\"").And.Contain("\"profile\":\"dao\""),
                "the candidate rules are installed with the session");
            Assert.That(java.Polls, Is.EqualTo(1), "three views, one poll");

            GameDeviceManager.SetAndroidUsbController(null);
            Assert.That(java.EnableCalls.Count, Is.EqualTo(2));
            Assert.That(java.EnableCalls[1].Enabled, Is.False);
            Assert.That(GameDeviceManager.AndroidUsbController, Is.Null);
            Assert.That(GameDeviceManager.ButtonRing, Is.SameAs(_published.Ring));
            Assert.That(GameDeviceManager.TouchPanel, Is.SameAs(_published.Touch));
            Assert.That(GameDeviceManager.LedDevice, Is.SameAs(_published.Led));
            Assert.That(GameDeviceManager.FallbackButtonRing, Is.Null);
            GameDeviceManager.DevicesRepublished -= count;
            Assert.That(republished, Is.EqualTo(2), "removing the session republishes the previous devices once");

            var polls = java.Polls;
            GameDeviceManager.OnPreUpdate();
            Assert.That(java.Polls, Is.EqualTo(polls), "a removed session is never ticked again");
        }

        /// <summary>
        /// Checks the onii-mai path end to end: selection and the open plan, then a touch frame split across chunks, an
        /// IO4 report with P1 at slot 9, held state, and one poll shared by the views.
        /// </summary>
        [Test]
        public void Oniimai_TouchAndIo4DriveViews()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var (touch, io4, _) = BindOniimai(java, device);
            var frame = OniimaiFixtures.TouchFrame(1L << 3);
            java.Stream(0, touch, frame.AsSpan(0, 3).ToArray());
            java.Stream(0, touch, frame.AsSpan(3).ToArray());
            java.Hid(1, io4, OniimaiFixtures.Io4Report(1, true));
            device.OnPreUpdate();

            Assert.That(device.Driver?.ProfileId, Is.EqualTo(RosenAndroidUsbProfile.ProfileId));
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(3), Is.True);
            Assert.That(device.TouchPanel.SensorClicks[3], Is.EqualTo(1));
            Assert.That(device.ButtonRing.IsButtonCurrentlyOn(0), Is.True);
            Assert.That(device.Input.ButtonStates[AndroidControllerFrame.P1ButtonIndex], Is.True, "P1 is slot 9");
            Assert.That(device.IsTouchConnected && device.IsButtonConnected, Is.True);
            Assert.That(java.Polls, Is.EqualTo(3), "one poll per update");
        }

        /// <summary>
        /// Checks the center-click count across interleaved reports between two frames: <c>C1 → both → C2</c> is one
        /// click and <c>C1 → released → C2</c> is two, like the former Java input snapshot.
        /// </summary>
        /// <param name="released">Whether both C sensors are released between C1 and C2.</param>
        /// <param name="expected">The expected center clicks.</param>
        [TestCase(false, 1)]
        [TestCase(true, 2)]
        public void Oniimai_CenterClicksCountRisingC(bool released, int expected)
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var (touch, io4, _) = BindOniimai(java, device);
            java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
            java.Stream(0, touch, OniimaiFixtures.TouchFrame(1L << 16));
            java.Stream(0, touch, OniimaiFixtures.TouchFrame(released ? 0 : (1L << 16) | (1L << 17)));
            java.Stream(0, touch, OniimaiFixtures.TouchFrame(1L << 17));
            device.OnPreUpdate();
            var center = new List<long>();
            device.TouchPanel.MergeClicks(AndroidControllerFrame.RawC1Index, center);
            Assert.That(center.Count, Is.EqualTo(expected));
        }

        /// <summary>Checks the Maimoller path: selection, Dao input and Dao output sized to the descriptor.</summary>
        [Test]
        public void Maimoller_HidReportsAndLightsUseDaoProtocol()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var handle = BindMaimoller(java, device);
            var colors = new Color[8];
            colors[1] = new Color(0, 0, 1);
            device.LedDevice.WriteLeds(colors, 128);
            java.Hid(0, handle, DaoReport(0x80, 0x01));
            java.Hid(0, handle, DaoReport(0, 0));
            device.OnPreUpdate();

            Assert.That(device.TouchPanel.SensorClicks[7], Is.EqualTo(1), "a tap within one batch is one click");
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.False);
            Assert.That(device.ButtonRing.ButtonClicks[0], Is.EqualTo(1));
            var encoded = new byte[DaoProtocol.MinOutputReportLength];
            DaoProtocol.EncodeOutput(encoded, 0, colors, 128, 1f);
            var expected = new byte[26];
            DaoAndroidUsbProfile.SizeOutput(encoded, 1, expected);
            var writes = java.Writes(handle);
            Assert.That(writes.Count, Is.EqualTo(1));
            Assert.That(writes[0], Is.EqualTo(expected), "Dao output with the descriptor's report ID");
            device.OnPreUpdate();
            Assert.That(java.Writes(handle).Count, Is.EqualTo(1), "unchanged lights are not written again");
        }

        /// <summary>
        /// Checks gaps: a gap whose retained report cannot be decoded releases the held state, and a gap with a valid
        /// retained report keeps the held state without a new press.
        /// </summary>
        [Test]
        public void Maimoller_GapResynchronizesFromRetainedReport()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var handle = BindMaimoller(java, device);
            java.Hid(0, handle, DaoReport(0x80, 0x01));
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.True);

            java.Gap(0, handle, 600);
            java.Hid(0, handle, new byte[] { 1, 1 });
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.False, "nothing decodable: released");

            java.Hid(0, handle, DaoReport(0x80, 0x01));
            device.OnPreUpdate();
            java.Gap(0, handle, 600);
            java.Hid(0, handle, DaoReport(0x80, 0x01));
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.True);
            Assert.That(device.TouchPanel.SensorClicks[7], Is.Zero, "the retained report manufactures no press");
        }

        /// <summary>
        /// Checks reconnect semantics: a bare rebind of the same attachment accepts a held report, a physical
        /// reattachment and a focus return wait for a neutral report, and a stale handle changes nothing.
        /// </summary>
        [Test]
        public void Maimoller_ReattachAndFocusReturnWaitForNeutral()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var handle = BindMaimoller(java, device);
            var held = DaoReport(0x80, 0x01);
            java.Hid(0, handle, held);
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.True);

            java.Hid(0, handle + 50, DaoReport(0, 0));
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.True, "a stale handle changes nothing");

            java.InputOpen = false;
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.False, "closed ingress releases");
            java.InputOpen = true;
            java.Hid(0, handle, held);
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.False, "focus return waits for neutral");

            java.Unbind();
            device.OnPreUpdate();
            Assert.That(device.Driver, Is.Null);
            java.Publish(FakeJavaUsbTransport.WithAttachment(MaimollerDevice(), java.Selections[0].Attachment));
            device.OnPreUpdate();
            handle = java.Bind(java.Selections[0].Attachment, 0);
            java.Hid(0, handle, held);
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.True, "a bare rebind accepts a held report");

            java.Unbind();
            device.OnPreUpdate();
            var reattached = java.Attach(MaimollerDevice());
            device.OnPreUpdate();
            handle = java.Bind(reattached, 0, true);
            java.Hid(0, handle, held);
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.False, "a physical reattachment waits for neutral");
        }

        /// <summary>Checks that a failing batch read releases input and recovers on its own backoff.</summary>
        [Test]
        public void Retry_InputFailureReleasesAndRecovers()
        {
            var now = 0f;
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => now, () => false, null, null, false);
            var handle = BindMaimoller(java, device);
            java.Hid(0, handle, DaoReport(0x80, 0x01));
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.True);

            java.FailPoll = true;
            device.OnPreUpdate();
            Assert.That(device.TouchPanel.IsSensorCurrentlyOn(7), Is.False);
            Assert.That(device.IsTouchConnected, Is.False);
            var polls = java.Polls;
            device.OnPreUpdate();
            Assert.That(java.Polls, Is.EqualTo(polls), "the read waits for its backoff");
            java.FailPoll = false;
            now += 1f;
            java.Hid(0, handle, DaoReport(0x80, 0x01));
            device.OnPreUpdate();
            Assert.That(device.IsTouchConnected, Is.True, "input recovers");
        }

        /// <summary>
        /// Checks latest-frame lighting: a rejected report waits for its retry delay, then is accepted; a failed write
        /// is a lamp error that never disconnects input, and the dashboard sees it.
        /// </summary>
        [Test]
        public void Lighting_RejectedRetriedAndFailureIsolated()
        {
            var now = 0f;
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => now, () => false, null, null, false);
            var handle = BindMaimoller(java, device);
            java.AcceptWrites = false;
            device.LedDevice.WriteLeds(new Color[8], 10);
            device.OnPreUpdate();
            Assert.That(java.Submits.Count, Is.EqualTo(1));
            device.OnPreUpdate();
            Assert.That(java.Submits.Count, Is.EqualTo(1), "a rejected report waits");
            java.AcceptWrites = true;
            now += AndroidUsbControllerDevice.LightingRejectedRetryDelay;
            device.OnPreUpdate();
            Assert.That(java.Submits.Count, Is.EqualTo(2));
            Assert.That(device.IsLedConnected, Is.True);

            java.Completed(0, handle, java.Submits[1].Operation, 1);
            java.Dashboard = 5;
            device.OnPreUpdate();
            Assert.That(device.IsLedConnected, Is.False);
            Assert.That(device.IsTouchConnected, Is.True, "a lamp failure keeps input");
            Assert.That(device.Status, Is.EqualTo(AndroidUsbControllerDevice.StatusLedError));
            Assert.That(java.LastDiagnostics?.Status, Is.EqualTo(AndroidUsbControllerDevice.StatusLedError));
        }

        /// <summary>Checks that a steady color renews the driver's desired lighting every 400 ms without a game change.</summary>
        [Test]
        public void Lighting_SteadyColorIsRenewed()
        {
            var now = 0f;
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => now, () => false, null, null, false);
            BindOniimai(java, device);
            var colors = new Color[8];
            colors[0] = new Color(1, 0, 0);
            device.LedDevice.WriteLeds(colors, 255);
            device.OnPreUpdate();
            var driver = (RosenAndroidUsbDriver)device.Driver!;
            var first = driver.LightingRenewedMs;
            now += 0.2f;
            device.OnPreUpdate();
            Assert.That(driver.LightingRenewedMs, Is.EqualTo(first), "no renewal before 400 ms");
            now += 0.25f;
            device.OnPreUpdate();
            Assert.That(driver.LightingRenewedMs, Is.GreaterThan(first), "a steady color is renewed");
        }

        /// <summary>
        /// Checks the acknowledged LED worker: it handshakes on the announced handle and renders between frames over
        /// <c>submitUsb</c>/<c>waitUsbIo</c>; a silent board fails only the LED channel; a pause and resume reconnect.
        /// </summary>
        [Test]
        public void Oniimai_AcknowledgedLedWorker()
        {
            var workerMs = 0L;
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => workerMs, false);
            var (_, io4, led) = BindOniimai(java, device);
            var worker = device.AcknowledgedWorker!;
            Assert.That(worker, Is.Not.Null);
            var red = new Color(1, 0, 0);
            device.LedDevice.WriteLeds(new[] { red, red, red, red, red, red, red, red }, 0);
            device.OnPreUpdate();
            Pump(worker, ref workerMs, 60);
            var commands = java.Commands(led);
            Assert.That(commands, Has.Member(0x7D).And.Member(0xF0).And.Member(0x31).And.Member(0x3C));
            Assert.That(worker.IsReady && !worker.IsFailed, Is.True);

            java.SilentLed = true;
            device.LedDevice.WriteLeds(new Color[8], 0);
            device.OnPreUpdate();
            Pump(worker, ref workerMs, 300);
            java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
            device.OnPreUpdate();
            Assert.That(worker.IsFailed, Is.True);
            Assert.That(device.IsLedConnected, Is.False);
            Assert.That(device.IsButtonConnected, Is.True, "input keeps running");
            Assert.That(java.FailedChannels, Has.Member(led));

            java.SilentLed = false;
            Pump(worker, ref workerMs, 2000);
            Assert.That(worker.IsReady && !worker.IsFailed, Is.True, "the LED channel reconnects on its backoff");
            var current = java.LedHandle;
            java.SuspendLed();
            Pump(worker, ref workerMs, 1);
            Assert.That(worker.IsReady || worker.IsFailed, Is.False, "a paused channel is idle");
            java.ResumeLed();
            Pump(worker, ref workerMs, 60);
            Assert.That(worker.IsReady, Is.True);
            Assert.That(java.LedHandle, Is.Not.EqualTo(current));
        }

        /// <summary>Checks that a malformed IO4 report releases its buttons and fails that channel once.</summary>
        [Test]
        public void Oniimai_MalformedIo4FailsItsChannel()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var (_, io4, _) = BindOniimai(java, device);
            java.Hid(1, io4, OniimaiFixtures.Io4Report(1, false));
            device.OnPreUpdate();
            Assert.That(device.ButtonRing.IsButtonCurrentlyOn(0), Is.True);
            java.Hid(1, io4, new byte[] { 1, 2 });
            device.OnPreUpdate();
            Assert.That(device.ButtonRing.IsButtonCurrentlyOn(0), Is.False);
            Assert.That(java.FailedChannels, Is.EqualTo(new[] { io4 }));
        }

        /// <summary>
        /// Checks the dashboard diagnostics: nothing without a live token, a full snapshot on activation with every
        /// sensor and P1 at slot 9, no republication of unchanged state, a replay for a new token and a renewal before
        /// the deadline.
        /// </summary>
        [Test]
        public void Diagnostics_PublishedOnlyForLiveDashboard()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var (touch, io4, _) = BindOniimai(java, device);
            java.BeforePoll = () =>
            {
                java.Stream(0, touch, OniimaiFixtures.TouchFrame((1L << 34) - 1));
                java.Hid(1, io4, OniimaiFixtures.Io4Report(1, true));
            };
            device.OnPreUpdate();
            Assert.That(java.Diagnostics, Is.Empty);
            java.Dashboard = 7;
            device.OnPreUpdate();
            var published = java.LastDiagnostics!;
            Assert.That(published.Token, Is.EqualTo(7));
            Assert.That(published.Binding, Is.EqualTo(java.Binding));
            Assert.That(published.Touch, Is.EqualTo((1L << 34) - 1));
            Assert.That(published.Buttons & (1 << AndroidControllerFrame.P1ButtonIndex), Is.Not.Zero);
            Assert.That(published.Status, Is.EqualTo(AndroidUsbControllerDevice.StatusConnected));
            // Without a new capture the state and its deadlines are unchanged; a new capture would move the deadline,
            // which is published.
            java.BeforePoll = null;
            device.OnPreUpdate();
            Assert.That(java.Diagnostics.Count, Is.EqualTo(1), "unchanged state is not published again");
            java.Dashboard = 8;
            device.OnPreUpdate();
            Assert.That(java.Diagnostics.Count, Is.EqualTo(2), "a recreated dashboard receives a replay");
            java.Cutoff += AndroidUsbControllerDevice.DiagnosticsRefreshMs;
            device.OnPreUpdate();
            Assert.That(java.Diagnostics.Count, Is.EqualTo(3), "renewed before the deadline");
            java.Dashboard = 0;
            device.OnPreUpdate();
            Assert.That(java.Diagnostics.Count, Is.EqualTo(3));
        }

        /// <summary>Checks keyboard mode: owned key events press buttons, with P1 at slot 9.</summary>
        [Test]
        public void Oniimai_KeyboardModeOwnedKeys()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var attachment = java.Attach(UsbFixtures.Device("/dev/k", 0x1234, 0x5678, null, "onii-mai pad", true,
                new List<AndroidUsbInterfaceDescriptor>
                {
                    UsbFixtures.Hid(1, "onii-mai Keyboard", null, UsbFixtures.In(3)),
                    UsbFixtures.Cdc(3, "onii-mai Touch", 4),
                    UsbFixtures.Data(4),
                }));
            device.OnPreUpdate();
            StringAssert.Contains("\"keyboard\":{\"interface\":1", java.Selections[0].Json);
            var touch = java.Bind(attachment, 0);
            java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
            java.Key(0, true);
            java.Key(0, false);
            java.Key(AndroidControllerFrame.P1ButtonIndex, true);
            device.OnPreUpdate();
            Assert.That(device.ButtonRing.ButtonClicks[0], Is.EqualTo(1));
            Assert.That(device.ButtonRing.IsButtonCurrentlyOn(0), Is.False);
            Assert.That(device.Input.ButtonStates[AndroidControllerFrame.P1ButtonIndex], Is.True);
        }

        /// <summary>
        /// Checks the live handover of the real <see cref="InputManager"/> button ring facade: switching the controller
        /// session off while a key of the mobile ring is held keeps that key released until it is let go, and a fresh
        /// press afterwards counts.
        /// </summary>
        [Test]
        public void Facade_LiveDisableGatesHeldFallbackKeyUntilReleased()
        {
            using var scope = new InputManagerScope();
            var mobile = scope.Device;
            _facades.BindButtonRing(mobile);
            var java = new FakeJavaUsbTransport();
            var device = GameDeviceManager.SetAndroidUsbController(java)!;
            Assert.That(GameDeviceManager.FallbackButtonRing, Is.SameAs(mobile));

            var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
            InputManager.OnPreUpdate();
            var touch = java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(RosenAndroidUsbBinding.Io4Slot);
            java.BeforePoll = () =>
            {
                java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
                java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
            };
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.True);
            mobile.Buttons[0] = true;
            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.False,
                "the connected controller ring is the source");

            GameDeviceManager.SetAndroidUsbController(null);
            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.False,
                "a key held across the handover waits for its release");
            InputManager.OnPreUpdate();
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A1), Is.False);

            mobile.Buttons[0] = false;
            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.False);

            mobile.Buttons[0] = true;
            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.True, "a fresh press counts");
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A1), Is.True);
        }

        /// <summary>
        /// Checks the handover from the Android USB controller ring to the fallback ring when the controller is unplugged
        /// right after a complete A1 tap that Unity had not polled yet: the final batch still applies the tap, the facade
        /// publishes the replaced ring's final press once although the fallback is the source of that frame, and a
        /// fallback key held across the handover stays gated until it is released.
        /// </summary>
        [Test]
        public void Facade_FinalUsbTapCountsWhenTheFallbackTakesOver()
        {
            using var scope = new InputManagerScope();
            var mobile = scope.Device;
            _facades.BindButtonRing(mobile);
            var java = new FakeJavaUsbTransport();
            var device = GameDeviceManager.SetAndroidUsbController(java)!;
            var attachment = java.Attach(MaimollerDevice());
            InputManager.OnPreUpdate();
            var handle = java.Bind(attachment, DaoAndroidUsbBinding.HidSlot);
            java.Hid(0, handle, DaoReport(0, 0));
            InputManager.OnPreUpdate();
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.True, "the controller ring is the source");
            mobile.Buttons[1] = true;
            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A2, SwitchStatus.On), Is.False);

            java.Hid(0, handle, DaoReport(0, 0x01));
            java.Hid(0, handle, DaoReport(0, 0));
            java.Unbind();
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.False, "the fallback takes over in the frame of the final batch");
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A1), Is.True,
                "the final USB tap counts once although the source switched");
#if UNITY_ANDROID
            Assert.That(InputManager.ClicksInThisFrame.GetButtonClicks(0).Count, Is.EqualTo(1), "one tap, one click");
#endif
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A2, SwitchStatus.On), Is.False,
                "a fallback key held across the handover is gated");

            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.False, "the tap is published once");
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A2, SwitchStatus.On), Is.False);
            mobile.Buttons[1] = false;
            InputManager.OnPreUpdate();
            mobile.Buttons[1] = true;
            InputManager.OnPreUpdate();
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A2), Is.True, "a fresh fallback press counts");
        }

        /// <summary>
        /// Checks the handover from the fallback ring to the Android USB controller ring when the controller's first live
        /// batch holds a fresh neutral report followed by a complete A1 tap: the tap after the confirmed neutral counts
        /// once in the frame of the handover, with the controller's click.
        /// </summary>
        [Test]
        public void Facade_TapAfterFreshNeutralCountsOnTheSwitchToUsb()
        {
            using var scope = new InputManagerScope();
            var mobile = scope.Device;
            _facades.BindButtonRing(mobile);
            var java = new FakeJavaUsbTransport();
            var device = GameDeviceManager.SetAndroidUsbController(java)!;
            var attachment = java.Attach(MaimollerDevice());
            InputManager.OnPreUpdate();
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.False, "the fallback is the source");

            var handle = java.Bind(attachment, DaoAndroidUsbBinding.HidSlot);
            java.Hid(0, handle, DaoReport(0, 0));
            java.Hid(0, handle, DaoReport(0, 0x01));
            java.Hid(0, handle, DaoReport(0, 0));
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.True, "the controller ring takes over in this frame");
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A1), Is.True,
                "a tap after the fresh neutral report counts in the frame of the handover");
            Assert.That(MergedEdgeClicks(0), Is.EqualTo(1), "the merge keeps one click");
#if UNITY_ANDROID
            Assert.That(InputManager.ClicksInThisFrame.GetButtonClicks(0).Count, Is.EqualTo(1), "one tap, one click");
#endif
            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.False, "the tap is released");
        }

        /// <summary>
        /// Checks that a controller button held while the controller took over from the fallback ring stays gated until
        /// it is released, while another button that the controller saw released and then pressed in the same batch
        /// counts.
        /// </summary>
        [Test]
        public void Facade_UsbButtonHeldAcrossTheSwitchIsGated()
        {
            using var scope = new InputManagerScope();
            _facades.BindButtonRing(scope.Device);
            var java = new FakeJavaUsbTransport();
            var device = GameDeviceManager.SetAndroidUsbController(java)!;
            var attachment = java.Attach(MaimollerDevice());
            InputManager.OnPreUpdate();

            var handle = java.Bind(attachment, DaoAndroidUsbBinding.HidSlot);
            java.Hid(0, handle, DaoReport(0, 0x02));
            java.Hid(0, handle, DaoReport(0, 0x03));
            java.Hid(0, handle, DaoReport(0, 0x02));
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.True);
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A2, SwitchStatus.On), Is.False,
                "A2, held while the controller connected, is gated");
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A1), Is.True,
                "A1, seen released before its press, counts");
#if UNITY_ANDROID
            Assert.That(InputManager.ClicksInThisFrame.GetButtonClicks(1), Is.Empty, "the held A2 adds no click");
#endif
            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A2, SwitchStatus.On), Is.False, "A2 stays gated while held");

            java.Hid(0, handle, DaoReport(0, 0));
            InputManager.OnPreUpdate();
            java.Hid(0, handle, DaoReport(0, 0x02));
            InputManager.OnPreUpdate();
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A2), Is.True, "a fresh A2 press counts");
        }

        /// <summary>
        /// Checks Codex's sign-off scenario of a controller that is bound, reports A1 neutral, pressed and released, and
        /// is unbound again before Unity polls, while the fallback ring stays selected on both sides of the poll: no
        /// handover replaces the controller ring, yet its final tap counts once, with one click.
        /// </summary>
        [Test]
        public void Facade_FinalUsbTapCountsWhileTheFallbackStaysSelected()
        {
            using var scope = new InputManagerScope();
            _facades.BindButtonRing(scope.Device);
            var java = new FakeJavaUsbTransport();
            var device = GameDeviceManager.SetAndroidUsbController(java)!;
            var attachment = java.Attach(MaimollerDevice());
            InputManager.OnPreUpdate();
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.False, "the fallback is the source");

            var handle = java.Bind(attachment, DaoAndroidUsbBinding.HidSlot);
            java.Hid(0, handle, DaoReport(0, 0));
            java.Hid(0, handle, DaoReport(0, 0x01));
            java.Hid(0, handle, DaoReport(0, 0));
            java.Unbind();
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.False, "the fallback stays selected in the frame of the final batch");
            Assert.That(device.ButtonRing.HoldsFinalPresses, Is.True);
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A1), Is.True,
                "the final tap of a controller ring that was never selected counts");
            Assert.That(MergedEdgeClicks(0), Is.EqualTo(1), "the merge keeps one click");
#if UNITY_ANDROID
            Assert.That(InputManager.ClicksInThisFrame.GetButtonClicks(0).Count, Is.EqualTo(1), "one tap, one click");
#endif

            InputManager.OnPreUpdate();
            Assert.That(device.ButtonRing.HoldsFinalPresses, Is.False);
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A1), Is.False, "the tap is published once");
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.False);
        }

        /// <summary>
        /// Checks Codex's sign-off v2 scenario of a controller that is bound, reports a gap and then A1 held, and is
        /// unbound again before Unity polls, while the fallback ring stays selected: the report after the gap only
        /// restores the held state, so the controller accepts no click. A fallback A1 press in the same poll keeps its
        /// one click, and without it the final report adds none.
        /// </summary>
        /// <param name="fallbackPressed">Whether the fallback ring presses A1 in the poll of the final batch.</param>
        /// <param name="expectedClicks">The expected gameplay clicks of A1 in that frame.</param>
        [TestCase(true, 1)]
        [TestCase(false, 0)]
        public void Facade_FinalUsbGapRecoveryReportKeepsOnlyTheFallbackClick(bool fallbackPressed, int expectedClicks)
        {
            using var scope = new InputManagerScope();
            _facades.BindButtonRing(scope.Device);
            var java = new FakeJavaUsbTransport();
            var device = GameDeviceManager.SetAndroidUsbController(java)!;
            var attachment = java.Attach(MaimollerDevice());
            InputManager.OnPreUpdate();
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.False, "the fallback is the source");

            var handle = java.Bind(attachment, DaoAndroidUsbBinding.HidSlot);
            java.Gap(0, handle, 600);
            java.Hid(0, handle, DaoReport(0, 0x01));
            java.Unbind();
            scope.Device.Buttons[0] = fallbackPressed;
            InputManager.OnPreUpdate();
            Assert.That(device.ButtonRing.HoldsFinalPresses, Is.True);
            Assert.That(device.ButtonRing.ButtonClicks[0], Is.Zero, "the report after the gap is no click");
            Assert.That(MergedEdgeClicks(0), Is.EqualTo(expectedClicks));
#if UNITY_ANDROID
            Assert.That(InputManager.ClicksInThisFrame.GetButtonClicks(0).Count, Is.EqualTo(expectedClicks));
#endif
        }

        /// <summary>
        /// Checks Codex's sign-off scenario of a switch to the controller ring whose first A1 report is already held,
        /// after which A1 is released and tapped once in the same batch: the press held before the release continued
        /// one held across the handover, so only the fresh tap counts, with one click although the controller counted two.
        /// </summary>
        [Test]
        public void Facade_HeldThenFreshTapOnTheSwitchToUsbCountsOnce()
        {
            using var scope = new InputManagerScope();
            _facades.BindButtonRing(scope.Device);
            var java = new FakeJavaUsbTransport();
            var device = GameDeviceManager.SetAndroidUsbController(java)!;
            var attachment = java.Attach(MaimollerDevice());
            InputManager.OnPreUpdate();
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.False, "the fallback is the source");

            var handle = java.Bind(attachment, DaoAndroidUsbBinding.HidSlot);
            java.Hid(0, handle, DaoReport(0, 0x01));
            java.Hid(0, handle, DaoReport(0, 0));
            java.Hid(0, handle, DaoReport(0, 0x01));
            java.Hid(0, handle, DaoReport(0, 0));
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected, Is.True, "the controller ring takes over in this frame");
            Assert.That(device.ButtonRing.ButtonClicks[0], Is.EqualTo(2), "the controller counted both presses");
            Assert.That(InputManager.IsButtonClickedInThisFrame(ButtonZone.A1), Is.True, "the fresh tap counts");
            Assert.That(MergedEdgeClicks(0), Is.EqualTo(1), "the held press before the release adds no click");
#if UNITY_ANDROID
            Assert.That(InputManager.ClicksInThisFrame.GetButtonClicks(0).Count, Is.EqualTo(1), "one fresh tap, one click");
#endif

            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.False, "the tap is released");
            java.Hid(0, handle, DaoReport(0, 0x01));
            java.Hid(0, handle, DaoReport(0, 0));
            java.Hid(0, handle, DaoReport(0, 0x01));
            java.Hid(0, handle, DaoReport(0, 0));
            InputManager.OnPreUpdate();
            Assert.That(MergedEdgeClicks(0), Is.EqualTo(2), "outside the handover every tap counts");
        }

        /// <summary>
        /// Returns how many gameplay clicks the button ring facade's Android USB merge makes of one undated edge click of
        /// a button in this frame. The input path runs the merge in Android players only; this runs it on any target.
        /// </summary>
        /// <param name="index">The button index, 0 to 7.</param>
        /// <returns>The merged click count.</returns>
        private static int MergedEdgeClicks(int index)
        {
            var clicks = new List<long> { 0L };
            PrivateMember.InvokeStatic(InputManagerScope.ButtonRingType, "MergeControllerClicks", index, true, clicks);
            return clicks.Count;
        }

        /// <summary>
        /// Checks that a facade that was never initialized keeps an injected device while a controller session is
        /// switched on and off, so fixtures that inject fakes are independent of the order in which tests run.
        /// </summary>
        [Test]
        public void Facade_UninitializedFacadesKeepInjectedDevices()
        {
            var ringType = InputManagerScope.ButtonRingType;
            var injected = new FakeInputDevice();
            PrivateMember.SetStaticField(typeof(GameDeviceManager), nameof(GameDeviceManager.DevicesRepublished), null);
            PrivateMember.SetStaticField(ringType, "_followsRepublish", false);
            PrivateMember.SetStaticField(ringType, "_device", injected);
            GameDeviceManager.SetAndroidUsbController(new FakeJavaUsbTransport());
            GameDeviceManager.SetAndroidUsbController(null);
            Assert.That(PrivateMember.GetStaticField<object?>(ringType, "_device"), Is.SameAs(injected));
            Assert.That(PrivateMember.GetStaticField<bool>(ringType, "_awaitNeutral"), Is.False);
        }

#if UNITY_ANDROID
        /// <summary>
        /// Checks the gameplay clicks the real <see cref="InputManager"/> publishes for a live controller session: the
        /// controller's own count replaces the click derived from the ring's press edge, so two taps inside one frame are
        /// two clicks, a held press is not clicked again and a press seeded after lost reports is no click, and every
        /// controller click is undated because the controller is polled once per frame without capture times.
        /// </summary>
        [Test]
        public void Facade_ControllerClicksArePublishedUndatedWithTheControllerCount()
        {
            using var scope = new InputManagerScope();
            _facades.BindButtonRing(scope.Device);
            var java = new FakeJavaUsbTransport();
            var device = GameDeviceManager.SetAndroidUsbController(java)!;
            PrivateMember.SetStaticField(InputManagerScope.TouchPanelType, "_device", device.TouchPanel);
            var attachment = java.Attach(MaimollerDevice());
            InputManager.OnPreUpdate();
            var handle = java.Bind(attachment, DaoAndroidUsbBinding.HidSlot);
            java.Hid(0, handle, DaoReport(0, 0));
            InputManager.OnPreUpdate();
            Assert.That(device.IsButtonConnected && device.IsTouchConnected, Is.True);

            java.Hid(0, handle, DaoReport(0x80, 0x01));
            java.Hid(0, handle, DaoReport(0, 0));
            java.Hid(0, handle, DaoReport(0x80, 0x01));
            InputManager.OnPreUpdate();
            var clicks = InputManager.ClicksInThisFrame;
            Assert.That(clicks.GetButtonClicks(0), Is.EqualTo(new[] { 0L, 0L }), "two taps are two undated clicks");
            Assert.That(clicks.GetSensorClicks(7), Is.EqualTo(new[] { 0L, 0L }));

            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.True);
            Assert.That(InputManager.ClicksInThisFrame.GetButtonClicks(0), Is.Empty, "a held press is not clicked again");
            Assert.That(InputManager.ClicksInThisFrame.GetSensorClicks(7), Is.Empty);

            java.Hid(0, handle, DaoReport(0, 0));
            InputManager.OnPreUpdate();
            java.Gap(0, handle, 600);
            java.Hid(0, handle, DaoReport(0x80, 0x01));
            InputManager.OnPreUpdate();
            Assert.That(InputManager.CheckButtonStatus(ButtonZone.A1, SwitchStatus.On), Is.True);
            Assert.That(InputManager.ClicksInThisFrame.GetButtonClicks(0), Is.Empty,
                "a press seeded after lost reports drops the ring's edge click");
            Assert.That(InputManager.ClicksInThisFrame.GetSensorClicks(7), Is.Empty);
        }
#endif

        /// <summary>Checks that only changes of the text-field focus cross to Java.</summary>
        [Test]
        public void TextFocus_OnlyChangesAreReported()
        {
            var focused = false;
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => focused, null, null, false);
            device.OnPreUpdate();
            device.OnPreUpdate();
            focused = true;
            device.OnPreUpdate();
            Assert.That(java.TextFocus, Is.EqualTo(new[] { false, true }));
        }

        /// <summary>Checks the defaults of the Android IO settings and the Degrees90/Degrees270 mapping.</summary>
        [Test]
        public void Settings_DefaultsAndRotationDegrees()
        {
            var options = new IOOptions();
            Assert.That(options.AndroidUsbControllerEnabled, Is.EqualTo(SettingDefaults.IO.AndroidUsbControllerEnabled).And.False);
            Assert.That(options.ExternalDisplayOutput, Is.EqualTo(SettingDefaults.IO.ExternalDisplayOutput).And.False);
            Assert.That(options.ExternalDisplayRotation, Is.EqualTo(ExternalDisplayRotationOption.Degrees90));
            Assert.That(SettingDefaults.IO.ExternalDisplayRotation, Is.EqualTo(ExternalDisplayRotationOption.Degrees90));
            Assert.That(options.AndroidUsbControllerProfile, Is.EqualTo(AndroidUsbControllerProfileOption.Auto));
            Assert.That(options.AndroidUsbInputMode, Is.EqualTo(AndroidUsbInputModeOption.IO4));
            options.AndroidUsbControllerProfile = (AndroidUsbControllerProfileOption)7;
            options.AndroidUsbInputMode = (AndroidUsbInputModeOption)7;
            Assert.That(options.AndroidUsbControllerProfile, Is.EqualTo(AndroidUsbControllerProfileOption.Auto));
            Assert.That(options.AndroidUsbInputMode, Is.EqualTo(AndroidUsbInputModeOption.IO4));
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

        /// <summary>
        /// Checks Android settings files for the controller type and input mode: omitted entries keep Auto and IO4 and are
        /// written with the 90-degree rotation, saved values round-trip by name ignoring case, and unknown values, such
        /// as the former General controller type, fall back to the defaults without failing the file.
        /// </summary>
        /// <param name="storedProfile">The stored controller type token.</param>
        /// <param name="storedMode">The stored input mode token.</param>
        /// <param name="profile">The expected controller type.</param>
        /// <param name="mode">The expected input mode.</param>
        [TestCase("\"Rosen\"", "\"Key1\"", AndroidUsbControllerProfileOption.Rosen, AndroidUsbInputModeOption.Key1)]
        [TestCase("\"dao\"", "\"key2\"", AndroidUsbControllerProfileOption.Dao, AndroidUsbInputModeOption.Key2)]
        [TestCase("\"Auto\"", "\"IO4\"", AndroidUsbControllerProfileOption.Auto, AndroidUsbInputModeOption.IO4)]
        [TestCase("\"Oniimai\"", "\"Key3\"", AndroidUsbControllerProfileOption.Auto, AndroidUsbInputModeOption.IO4)]
        [TestCase("\"General\"", "\"Key2\"", AndroidUsbControllerProfileOption.Auto, AndroidUsbInputModeOption.Key2)]
        [TestCase("5", "9", AndroidUsbControllerProfileOption.Auto, AndroidUsbInputModeOption.IO4)]
        [TestCase("null", "null", AndroidUsbControllerProfileOption.Auto, AndroidUsbInputModeOption.IO4)]
        public void Settings_AndroidJsonReadsControllerChoicesSafely(string storedProfile, string storedMode,
                                                                     AndroidUsbControllerProfileOption profile,
                                                                     AndroidUsbInputModeOption mode)
        {
            var android = JsonOptions(SettingPlatform.Android);
            var defaults = JObject.Parse(JsonConvert.SerializeObject(JsonConvert.DeserializeObject<IOOptions>("{}", android)!,
                android));
            Assert.That(defaults["AndroidUsbControllerProfile"]!.Value<string>(), Is.EqualTo("Auto"));
            Assert.That(defaults["AndroidUsbInputMode"]!.Value<string>(), Is.EqualTo("IO4"));
            Assert.That(defaults["ExternalDisplayRotation"]!.Value<string>(), Is.EqualTo("Degrees90"));

            var json = "{\"AndroidUsbControllerEnabled\":true,\"AndroidUsbControllerProfile\":" + storedProfile
                + ",\"AndroidUsbInputMode\":" + storedMode + "}";
            var read = JsonConvert.DeserializeObject<IOOptions>(json, android)!;
            Assert.That(read.AndroidUsbControllerProfile, Is.EqualTo(profile));
            Assert.That(read.AndroidUsbInputMode, Is.EqualTo(mode));
            var written = JObject.Parse(JsonConvert.SerializeObject(read, android));
            Assert.That(written["AndroidUsbControllerProfile"]!.Value<string>(), Is.EqualTo(profile.ToString()));
            Assert.That(written["AndroidUsbInputMode"]!.Value<string>(), Is.EqualTo(mode.ToString()));
        }

        /// <summary>Checks that the controller type and input mode are shown only while the USB controller is enabled.</summary>
        [Test]
        public void Settings_ControllerChoicesVisibleOnlyWhileEnabled()
        {
            var options = new IOOptions();
            foreach (var name in new[] { nameof(IOOptions.AndroidUsbControllerProfile), nameof(IOOptions.AndroidUsbInputMode),
                nameof(IOOptions.ExternalDisplayOutput) })
            {
                var visibility = SettingReflectionCache.GetVisibility(typeof(IOOptions).GetProperty(name)!);
                options.AndroidUsbControllerEnabled = false;
                Assert.That(visibility.IsVisible(options), Is.False, name + " while off");
                options.AndroidUsbControllerEnabled = true;
                Assert.That(visibility.IsVisible(options), Is.True, name + " while on");
            }
            var master = SettingReflectionCache.GetVisibility(typeof(IOOptions).GetProperty(nameof(IOOptions.AndroidUsbControllerEnabled))!);
            options.AndroidUsbControllerEnabled = false;
            Assert.That(master.IsVisible(options), Is.True, "the master switch is always shown");
        }

        /// <summary>Checks that desktop and iOS settings files neither read nor write the Android controller options.</summary>
        /// <param name="platform">The non-Android platform.</param>
        [TestCase(SettingPlatform.Windows)]
        [TestCase(SettingPlatform.IOS)]
        public void Settings_OtherPlatformsIgnoreControllerOptions(SettingPlatform platform)
        {
            var options = JsonOptions(platform);
            var read = JsonConvert.DeserializeObject<IOOptions>(
                "{\"AndroidUsbControllerEnabled\":true,\"ExternalDisplayOutput\":true,\"ExternalDisplayRotation\":\"Degrees270\","
                + "\"AndroidUsbControllerProfile\":\"Dao\",\"AndroidUsbInputMode\":\"Key2\"}",
                options)!;
            Assert.That(read.AndroidUsbControllerEnabled, Is.False);
            Assert.That(read.ExternalDisplayRotation, Is.EqualTo(ExternalDisplayRotationOption.Degrees90));
            Assert.That(read.AndroidUsbControllerProfile, Is.EqualTo(AndroidUsbControllerProfileOption.Auto));
            Assert.That(read.AndroidUsbInputMode, Is.EqualTo(AndroidUsbInputModeOption.IO4));
            var written = JObject.Parse(JsonConvert.SerializeObject(new IOOptions(), options));
            Assert.That(written.ContainsKey("AndroidUsbControllerEnabled"), Is.False);
            Assert.That(written.ContainsKey("ExternalDisplayOutput"), Is.False);
            Assert.That(written.ContainsKey("ExternalDisplayRotation"), Is.False);
            Assert.That(written.ContainsKey("AndroidUsbControllerProfile"), Is.False);
            Assert.That(written.ContainsKey("AndroidUsbInputMode"), Is.False);
        }

        /// <summary>Checks that the IO menu shows the Android options and keeps the nested input device options hidden.</summary>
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
            Assert.That(names, Does.Contain(nameof(IOOptions.AndroidUsbControllerProfile)));
            Assert.That(names, Does.Contain(nameof(IOOptions.AndroidUsbInputMode)));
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

        /// <summary>Checks that no Android USB controller setting text of a bundled language names a controller brand.</summary>
        /// <param name="code">The language code.</param>
        [TestCase("en-US")]
        [TestCase("ja-JP")]
        [TestCase("zh-CN")]
        [TestCase("zh-TW")]
        public void Settings_AndroidTextsNameNoControllerBrand(string code)
        {
            var translations = Localization.Parse(Resources.Load<TextAsset>("Langs/" + code).text)!.GetTranslations();
            foreach (var key in SettingKeys())
            {
                var text = translations[key].ToLowerInvariant().Replace("-", string.Empty).Replace(" ", string.Empty)
                    .Replace("_", string.Empty);
                foreach (var brand in new[] { "oniimai", "maimoller", "maipico" })
                {
                    Assert.That(text, Does.Not.Contain(brand), $"{code} {key}");
                }
            }
        }

        /// <summary>Gets the localization keys of the Android IO settings.</summary>
        /// <returns>The keys.</returns>
        private static IEnumerable<string> SettingKeys()
        {
            yield return "MAJSETTING_CATEGORY_IO";
            foreach (var name in new[] { "AndroidUsbControllerEnabled", "AndroidUsbControllerProfile", "AndroidUsbInputMode",
                "ExternalDisplayOutput", "ExternalDisplayRotation" })
            {
                yield return "MAJSETTING_PROPERTY_" + name;
                yield return "MAJSETTING_PROPERTY_" + name + "_DESC";
            }
            yield return "MAJSETTING_PROPERTY_ExternalDisplayRotation_OPTION_Degrees90";
            yield return "MAJSETTING_PROPERTY_ExternalDisplayRotation_OPTION_Degrees270";
            foreach (var option in Enum.GetNames(typeof(AndroidUsbControllerProfileOption)))
            {
                yield return "MAJSETTING_PROPERTY_AndroidUsbControllerProfile_OPTION_" + option;
            }
            foreach (var option in Enum.GetNames(typeof(AndroidUsbInputModeOption)))
            {
                yield return "MAJSETTING_PROPERTY_AndroidUsbInputMode_OPTION_" + option;
            }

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

        /// <summary>Returns the recorded Maimoller with a numbered Dao layout and interrupt OUT.</summary>
        /// <returns>The device.</returns>
        private static AndroidUsbDeviceDescriptor MaimollerDevice()
        {
            return UsbFixtures.Maimoller("/dev/bus/usb/001/002", true, 0,
                UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3)));
        }

        /// <summary>Attaches a Maimoller, lets the device select it and binds the plan.</summary>
        /// <param name="java">The simulated transport.</param>
        /// <param name="device">The device.</param>
        /// <returns>The HID handle.</returns>
        private static long BindMaimoller(FakeJavaUsbTransport java, AndroidUsbControllerDevice device)
        {
            var attachment = java.Attach(MaimollerDevice());
            device.OnPreUpdate();
            Assert.That(java.Selections[java.Selections.Count - 1].Action, Is.EqualTo((int)AndroidUsbSelectionAction.Open));
            StringAssert.Contains("\"profile\":\"dao\"", java.Selections[java.Selections.Count - 1].Json);
            return java.Bind(attachment, DaoAndroidUsbBinding.HidSlot);
        }

        /// <summary>Attaches the recorded onii-mai, lets the device select it, binds the plan and arms its input.</summary>
        /// <param name="java">The simulated transport.</param>
        /// <param name="device">The device.</param>
        /// <returns>The touch, IO4 and LED handles.</returns>
        private static (long Touch, long Io4, long Led) BindOniimai(FakeJavaUsbTransport java, AndroidUsbControllerDevice device)
        {
            var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
            device.OnPreUpdate();
            StringAssert.Contains("\"profile\":\"rosen\"", java.Selections[java.Selections.Count - 1].Json);
            var touch = java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(RosenAndroidUsbBinding.Io4Slot);
            var led = java.Open(RosenAndroidUsbBinding.LedSlot);
            java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
            java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
            device.OnPreUpdate();
            return (touch, io4, led);
        }

        /// <summary>Pumps the acknowledged worker on a simulated clock.</summary>
        /// <param name="worker">The worker.</param>
        /// <param name="nowMs">The simulated worker time, advanced 5 ms per pump.</param>
        /// <param name="count">The number of pumps.</param>
        private static void Pump(AndroidUsbAcknowledgedWorker worker, ref long nowMs, int count)
        {
            for (var i = 0; i < count; i++)
            {
                nowMs += 5;
                worker.Pump(0);
            }
        }

        /// <summary>Builds a numbered Dao input report.</summary>
        /// <param name="sensorA">The A sensor bits.</param>
        /// <param name="ring">The ring button bits.</param>
        /// <returns>The report, starting with report ID 1.</returns>
        private static byte[] DaoReport(byte sensorA, byte ring)
        {
            var report = new byte[DaoProtocol.MinInputReportLength];
            report[0] = 1;
            report[1] = sensorA;
            report[6] = ring;
            return report;
        }

        /// <summary>
        /// Captures the static device bindings of the input and output facades and of <see cref="GameDeviceManager"/>,
        /// including the subscribers of <see cref="GameDeviceManager.DevicesRepublished"/>, and restores them, so that a
        /// test installing a controller session leaves no binding behind for other fixtures.
        /// </summary>
        private sealed class FacadeSnapshot
        {
            /// <summary>The binding flags of static members.</summary>
            private const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

            /// <summary>The captured static fields and their values.</summary>
            private readonly List<(FieldInfo Field, object? Value)> _fields = new();

            /// <summary>Captures the current bindings.</summary>
            public FacadeSnapshot()
            {
                var ledType = typeof(OutputManager).GetNestedType("LedDevice", BindingFlags.NonPublic);
                Capture(InputManagerScope.ButtonRingType, "_device", "_fallback", "_usingFallback", "_followsRepublish", "_awaitNeutral",
                    "_replaced", "_replacedController");
                Capture(InputManagerScope.TouchPanelType, "_device", "_followsRepublish");
                Capture(ledType, "_device", "_followsRepublish");
                Capture(typeof(GameDeviceManager), nameof(GameDeviceManager.DevicesRepublished), "_initialized",
                    "<ButtonRing>k__BackingField", "<TouchPanel>k__BackingField", "<LedDevice>k__BackingField");
            }

            /// <summary>
            /// Publishes a ring in <see cref="GameDeviceManager"/> and initializes the real button ring facade with it, so
            /// that the facade follows later republications.
            /// </summary>
            /// <param name="ring">The ring to publish.</param>
            public void BindButtonRing(IButtonRingDevice ring)
            {
                PrivateMember.SetStaticField(typeof(GameDeviceManager), "_initialized", true);
                PrivateMember.SetStaticProperty(typeof(GameDeviceManager), nameof(GameDeviceManager.ButtonRing), ring);
                PrivateMember.InvokeStatic(InputManagerScope.ButtonRingType, "Init");
            }

            /// <summary>Restores every captured binding.</summary>
            public void Restore()
            {
                foreach (var (field, value) in _fields)
                {
                    field.SetValue(null, value);
                }
            }

            /// <summary>Captures static fields of a type; a facade compiled out on this platform is skipped.</summary>
            /// <param name="type">The type, or null.</param>
            /// <param name="names">The field names.</param>
            private void Capture(Type? type, params string[] names)
            {
                if (type is null)
                {
                    return;
                }
                foreach (var name in names)
                {
                    var field = type.GetField(name, StaticFlags);
                    if (field is not null)
                    {
                        _fields.Add((field, field.GetValue(null)));
                    }
                }
            }
        }
    }
}
