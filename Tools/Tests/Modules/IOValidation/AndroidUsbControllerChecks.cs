#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using UnityEngine;

internal static partial class Program
{
    /// <summary>
    /// Checks the Android USB controller session through the linked production sources on a simulated generic Java
    /// transport: live installation in <see cref="GameDeviceManager"/> beside an existing device, the candidate rules
    /// installed when the session starts, selection and the open plan, a single poll per frame for three views,
    /// Maimoller reports decoded by the shared Dao codec, Dao LED output, and exact restoration on removal.
    /// </summary>
    static void VerifyAndroidUsbController()
    {
        ResetDeviceFactory();
        var ring = new FakeRing();
        typeof(GameDeviceManager).GetProperty("ButtonRing")!.SetValue(null, ring);
        var java = new FakeJavaUsb();
        try
        {
            var republished = 0;
            Action count = () => republished++;
            GameDeviceManager.DevicesRepublished += count;
            var controller = GameDeviceManager.SetAndroidUsbController(java)!;
            Check(controller != null && republished == 1, "Android USB session installs and republishes");
            Check(java.EnableCalls.Count == 0, "Android USB session touches no JNI before its first update");
            Check(ReferenceEquals(GameDeviceManager.ButtonRing, controller!.ButtonRing)
                && ReferenceEquals(GameDeviceManager.TouchPanel, controller.TouchPanel)
                && ReferenceEquals(GameDeviceManager.LedDevice, controller.LedDevice), "Android USB session publishes three views");
            Check(ReferenceEquals(GameDeviceManager.FallbackButtonRing, ring), "Android USB session keeps the previous ring as fallback");

            var attachment = java.Attach(UsbFixtures.Maimoller("/dev/bus/usb/001/002", true, 0, UsbFixtures.Hid(0, null,
                UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3))));
            GameDeviceManager.OnPreUpdate();
            Check(java.EnableCalls.Count == 1 && java.EnableCalls[0].Enabled, "the first update starts the Java session once");
            var rules = java.EnableCalls[0].Rules ?? string.Empty;
            Check(rules.Contains("\"profile\":\"general\"") && rules.Contains("\"profile\":\"dao\"")
                && rules.Contains("\"vendorId\":3727"), "the candidate rules of every registered profile are installed");
            Check(java.Polls == 1, "Android USB session drains Java once per frame");
            Check(java.Selections.Count == 1 && java.Selections[0].Action == (int)AndroidUsbSelectionAction.Open
                && java.Selections[0].Attachment == attachment, "the permitted Maimoller is opened");
            var plan = AndroidUsbJson.Parse(java.Selections[0].Json);
            Check(AndroidUsbJson.String(plan, "profile") == "dao" && AndroidUsbJson.Integer(plan, "attachment") == attachment,
                "the open plan names the profile and the attachment");

            var handle = java.Bind(attachment, 0);
            var press = UsbFixtures.DaoReport(1, 0x80, 0x01);
            var release = UsbFixtures.DaoReport(1, 0, 0);
            java.Hid(0, handle, press);
            java.Hid(0, handle, release);
            var colors = new Color[8];
            colors[2] = new Color(1, 0, 0);
            controller.LedDevice.WriteLeds(colors, 200);
            GameDeviceManager.OnPreUpdate();
            Check(java.Polls == 2, "Android USB session is polled once for three views");
            Check(controller.Driver?.ProfileId == "dao" && controller.BindingGeneration == java.Binding,
                "the batch's binding generation binds the Maimoller driver");
            Check(controller.TouchPanel.SensorClicks[7] == 1 && !controller.TouchPanel.IsSensorCurrentlyOn(7),
                "Maimoller tap inside one batch is one click without held state");
            Check(controller.ButtonRing.ButtonClicks[0] == 1, "Maimoller ring press is one click");
            var encoded = new byte[DaoProtocol.MinOutputReportLength];
            DaoProtocol.EncodeOutput(encoded, 0, colors, 200, 1f);
            var expected = new byte[26];
            DaoAndroidUsbProfile.SizeOutput(encoded, 1, expected);
            var writes = java.Writes(handle);
            Check(writes.Count == 1 && OniimaiFixtures.Same(writes[0], expected),
                "Maimoller lights use the Dao encoder, sized to the descriptor's output report");

            var sensorClicks = new List<long> { 1200 };
            controller.TouchPanel.MergeClicks(7, sensorClicks);
            Check(sensorClicks.Count == 1 && sensorClicks[0] == 1200, "Simultaneous phone and controller taps count once");
            var pressTicks = new long[AndroidControllerFrame.TransportSlotCount];
            var releaseTicks = new long[AndroidControllerFrame.TransportSlotCount];
            pressTicks.AsSpan().Fill(1);
            releaseTicks.AsSpan().Fill(1);
            controller.TouchPanel.ReadTouchPanelEdgeTicks(pressTicks, releaseTicks);
            Check(Array.TrueForAll(pressTicks, t => t == 0) && Array.TrueForAll(releaseTicks, t => t == 0),
                "Android USB touch edges are undated, like other per-frame polled devices");
            controller.ButtonRing.ReadButtonEdgeTicks(pressTicks, releaseTicks);
            Check(pressTicks[0] == 0 && releaseTicks[0] == 0, "Android USB button edges are undated");

            GameDeviceManager.SetAndroidUsbController(null);
            GameDeviceManager.DevicesRepublished -= count;
            Check(republished == 2, "Android USB session removal republishes once");
            Check(GameDeviceManager.AndroidUsbController == null && ReferenceEquals(GameDeviceManager.ButtonRing, ring)
                && GameDeviceManager.TouchPanel == null && GameDeviceManager.LedDevice == null
                && GameDeviceManager.FallbackButtonRing == null, "Android USB session removal restores the previous devices");
            Check(java.EnableCalls.Count == 2 && !java.EnableCalls[1].Enabled && java.EnableCalls[1].Rules is null,
                "Android USB session stops Java once, which runs the prearmed blackout itself");
            GameDeviceManager.OnPreUpdate();
            Check(java.Polls == 2, "Removed Android USB session is not ticked");
        }
        finally
        {
            GameDeviceManager.SetAndroidUsbController(null);
            ResetDeviceFactory();
        }
    }

    /// <summary>
    /// Checks batch semantics end to end: overflow gaps, a bare rebind versus a physical reattachment, closed gameplay
    /// ingress, stale handles, rejected output retried after its delay, channel failures, selection statuses and
    /// text focus.
    /// </summary>
    static void VerifyAndroidUsbOverflowResync()
    {
        var java = new FakeJavaUsb();
        var clock = 0f;
        using var device = new AndroidUsbControllerDevice(java, () => clock, () => false, null, null, false);
        var maimoller = UsbFixtures.Maimoller("/dev/m", true, 0,
            UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3)));
        var attachment = java.Attach(maimoller);
        device.OnPreUpdate();
        var handle = java.Bind(attachment, 0);
        var held = UsbFixtures.DaoReport(1, 0x80, 0x01);
        java.Hid(0, handle, held);
        device.OnPreUpdate();
        Check(device.TouchPanel.IsSensorCurrentlyOn(7) && device.ButtonRing.IsButtonCurrentlyOn(0),
            "Maimoller held sensor and button before the overflow");

        // A gap whose retained report cannot be decoded releases the held state.
        java.Gap(0, handle, 600);
        java.Hid(0, handle, new byte[] { 0, 1 });
        device.OnPreUpdate();
        Check(!device.TouchPanel.IsSensorCurrentlyOn(7) && !device.ButtonRing.IsButtonCurrentlyOn(0),
            "Maimoller overflow with only a short report clears the stale held state");
        device.OnPreUpdate();
        Check(!device.TouchPanel.IsSensorCurrentlyOn(7), "Maimoller stale held state is never republished");

        // A gap with a valid retained report keeps the held state without a new press.
        java.Hid(0, handle, held);
        device.OnPreUpdate();
        java.Gap(0, handle, 600);
        java.Hid(0, handle, held);
        device.OnPreUpdate();
        Check(device.TouchPanel.IsSensorCurrentlyOn(7) && device.TouchPanel.SensorClicks[7] == 0,
            "Maimoller overflow with a valid retained report keeps the held state without a new press");

        // Change-only HID holds through an empty batch; closed ingress releases and awaits a neutral report.
        device.OnPreUpdate();
        Check(device.TouchPanel.IsSensorCurrentlyOn(7), "a change-only report holds through an empty batch");
        java.InputOpen = false;
        device.OnPreUpdate();
        Check(!device.TouchPanel.IsSensorCurrentlyOn(7), "closed gameplay ingress releases every control");
        java.InputOpen = true;
        java.Hid(0, handle, held);
        device.OnPreUpdate();
        Check(!device.TouchPanel.IsSensorCurrentlyOn(7), "focus return ignores a held report until a neutral one");
        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0));
        java.Hid(0, handle, held);
        device.OnPreUpdate();
        Check(device.TouchPanel.IsSensorCurrentlyOn(7) && device.TouchPanel.SensorClicks[7] == 1,
            "after a neutral report presses count again");

        // Records of a retired handle are ignored.
        java.Hid(0, handle + 100, UsbFixtures.DaoReport(1, 0, 0));
        device.OnPreUpdate();
        Check(device.TouchPanel.IsSensorCurrentlyOn(7), "a stale handle's report changes nothing");

        // A bare rebind of the same attachment accepts a held report; a physical reattachment awaits neutral.
        java.Unbind();
        device.OnPreUpdate();
        Check(device.Driver is null && !device.TouchPanel.IsSensorCurrentlyOn(7), "a lost binding drops the driver and input");
        java.Publish(FakeJavaUsb.WithAttachment(maimoller, attachment));
        device.OnPreUpdate();
        handle = java.Bind(attachment, 0);
        java.Hid(0, handle, held);
        device.OnPreUpdate();
        Check(device.TouchPanel.IsSensorCurrentlyOn(7), "a bare rebind accepts the held report");
        java.Unbind();
        device.OnPreUpdate();
        var reattached = java.Attach(maimoller);
        device.OnPreUpdate();
        handle = java.Bind(reattached, 0, true);
        java.Hid(0, handle, held);
        device.OnPreUpdate();
        Check(!device.TouchPanel.IsSensorCurrentlyOn(7), "a physical reattachment waits for a neutral report");

        // Rejected output is retried only after its delay; a write failure reports a lamp error without touching input.
        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0));
        java.AcceptWrites = false;
        device.LedDevice.WriteLeds(new Color[8], 10);
        device.OnPreUpdate();
        var attempts = java.Submits.Count;
        Check(attempts == 1, "a rejected lighting report was submitted once");
        device.OnPreUpdate();
        Check(java.Submits.Count == attempts, "a rejected report waits for its retry delay");
        java.AcceptWrites = true;
        clock += AndroidUsbControllerDevice.LightingRejectedRetryDelay;
        device.OnPreUpdate();
        Check(java.Submits.Count == attempts + 1 && device.IsLedConnected, "after the delay the report is accepted");
        java.Completed(0, handle, java.Submits[java.Submits.Count - 1].Operation, 1);
        java.Dashboard = 9;
        device.OnPreUpdate();
        Check(!device.IsLedConnected && device.Status == AndroidUsbControllerDevice.StatusLedError
            && device.IsTouchConnected, "a failed write is a lamp error while input stays connected");
        Check(java.LastDiagnostics?.Status == AndroidUsbControllerDevice.StatusLedError, "the dashboard sees the lamp error");

        // Selections without a plan report their status to Java.
        java.Unbind();
        java.Publish(UsbFixtures.Maimoller("/dev/z", false, 0));
        device.OnPreUpdate();
        var last = java.Selections[java.Selections.Count - 1];
        Check(last.Action == (int)AndroidUsbSelectionAction.RequestPermission
            && AndroidUsbJson.Integer(AndroidUsbJson.Parse(last.Json), "status") == (int)AndroidUsbSelectionStatus.PermissionRequired,
            "a candidate without the permission is asked for it with its status");
        java.Publish(UsbFixtures.Device("/dev/q", 3235, 33, null, null, true, new List<AndroidUsbInterfaceDescriptor>()));
        device.OnPreUpdate();
        last = java.Selections[java.Selections.Count - 1];
        Check(last.Action == (int)AndroidUsbSelectionAction.Unsupported, "an unsupported candidate is reported");
        var selections = java.Selections.Count;
        device.OnPreUpdate();
        Check(java.Selections.Count == selections, "one selection per catalogue revision");
    }

    /// <summary>
    /// Checks the onii-mai session: the touch stream and IO4 sources, the managed LED worker handshake and frames over
    /// <c>submitUsb</c>/<c>waitUsbIo</c>, LED failure isolation, a malformed IO4 report failing its channel, owned key
    /// events in keyboard mode, and the dashboard diagnostics with P1.
    /// </summary>
    static void VerifyAndroidUsbOniimaiSession()
    {
        var java = new FakeJavaUsb();
        var clock = 0f;
        var workerMs = 0L;
        using var device = new AndroidUsbControllerDevice(java, () => clock, () => false, null, () => workerMs, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        var plan = AndroidUsbJson.Parse(java.Selections[0].Json);
        var channels = AndroidUsbJson.Array(plan, "channels");
        Check(AndroidUsbJson.String(plan, "profile") == "general" && channels.Count == 3, "onii-mai opens touch, IO4 and LED");
        Check(AndroidUsbJson.Int32(channels[2], "outputPolicy") == (int)AndroidUsbOutputPolicy.Acknowledged
            && AndroidUsbJson.Array(channels[2], "close").Count == 10, "the LED channel prearms the acknowledged blackout");
        Check(AndroidUsbJson.Property(plan, "keyboard") is null, "IO4 mode routes no key and leaves IF1 unclaimed");

        var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
        var led = java.Open(GeneralAndroidUsbBinding.LedSlot);
        java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
        device.OnPreUpdate();
        Check(device.Driver?.ProfileId == "general" && device.AcknowledgedWorker is not null,
            "the LED channel's opening starts the managed output worker");
        var frame = OniimaiFixtures.TouchFrame(1L << 3);
        java.Stream(0, touch, frame.AsSpan(0, 4).ToArray());
        java.Stream(0, touch, frame.AsSpan(4).ToArray());
        java.Hid(1, io4, OniimaiFixtures.Io4Report(1 << 2, true));
        device.OnPreUpdate();
        Check(device.TouchPanel.IsSensorCurrentlyOn(3) && device.TouchPanel.SensorClicks[3] == 1,
            "a touch frame split across chunks presses its sensor once");
        Check(device.ButtonRing.IsButtonCurrentlyOn(2) && device.ButtonRing.ButtonClicks[2] == 1,
            "an IO4 report presses its ring button");
        Check(device.IsTouchConnected && device.IsButtonConnected, "both sources are live");

        // The worker handshakes on the announced handle and renders the renewed frame between Unity frames.
        var worker = device.AcknowledgedWorker!;
        var colors = new Color[8];
        colors[0] = new Color(1, 0, 0);
        device.LedDevice.WriteLeds(colors, 0);
        device.OnPreUpdate();
        for (var i = 0; i < 40; i++)
        {
            workerMs += 5;
            worker.Pump(0);
        }
        var commands = java.Commands(led);
        Check(commands.Contains(0x7D) && commands.Contains(0xF0), "the worker enables replies and checks the board identity");
        Check(commands.Contains(0x31) && commands.Contains(0x3C) && worker.IsReady && !worker.IsFailed,
            "acknowledged lamp writes and the commit complete without a Unity frame");
        clock += 0.016f;
        device.OnPreUpdate();
        Check(device.IsLedConnected, "the LED board reports connected");

        // A silent board fails the LED channel only; input keeps running.
        java.SilentLed = true;
        colors[0] = new Color(0, 1, 0);
        device.LedDevice.WriteLeds(colors, 0);
        device.OnPreUpdate();
        for (var i = 0; i < 400; i++)
        {
            workerMs += 5;
            worker.Pump(0);
        }
        java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
        device.OnPreUpdate();
        Check(worker.IsFailed && !device.IsLedConnected && device.IsButtonConnected,
            "a missing LED reply retires that handle while input stays connected");
        Check(java.FailedChannels.Contains(led), "the missing reply closes the LED handle without terminal steps");
        java.SilentLed = false;
        for (var i = 0; i < 2000 && !worker.IsReady; i++)
        {
            workerMs += 5;
            worker.Pump(0);
        }
        for (var i = 0; i < 40; i++)
        {
            workerMs += 5;
            worker.Pump(0);
        }
        Check(worker.IsReady && !worker.IsFailed && java.Reopens > 0,
            "the worker reopens the LED channel on its backoff, handshakes and renders again");

        // A pause closes the LED handle in Java; the announced reopening is claimed at once on resume.
        var current = java.LedHandle;
        java.SuspendLed();
        workerMs += 5;
        worker.Pump(0);
        Check(!worker.IsReady && !worker.IsFailed, "a paused LED channel is neither ready nor failed");
        java.ResumeLed();
        for (var i = 0; i < 40; i++)
        {
            workerMs += 5;
            worker.Pump(0);
        }
        Check(worker.IsReady && java.LedHandle != current, "the resumed LED channel handshakes on its new handle");

        // A malformed IO4 report releases the buttons and fails that channel once.
        java.Hid(1, io4, new byte[] { 1, 2, 3 });
        device.OnPreUpdate();
        Check(!device.ButtonRing.IsButtonCurrentlyOn(2) && java.FailedChannels.Contains(io4),
            "a malformed IO4 report releases its buttons and fails the IO4 channel");

        // Diagnostics: published only for a live dashboard token, with every sensor and P1 at slot 9.
        java.Hid(1, io4, OniimaiFixtures.Io4Report(1, true));
        java.Stream(0, touch, OniimaiFixtures.TouchFrame((1L << 34) - 1));
        device.OnPreUpdate();
        Check(java.Diagnostics.Count == 0, "no diagnostics without a dashboard");
        java.Dashboard = 41;
        device.OnPreUpdate();
        var diagnostics = java.LastDiagnostics!;
        Check(java.Diagnostics.Count == 1 && diagnostics.Token == 41 && diagnostics.Binding == java.Binding,
            "an active dashboard receives a full snapshot");
        Check(diagnostics.Touch == (1L << 34) - 1 && (diagnostics.Buttons & 1) != 0
            && (diagnostics.Buttons & (1 << AndroidControllerFrame.P1ButtonIndex)) != 0,
            "all 34 sensors and P1 at slot 9 are published");
        Check((diagnostics.Flags & 3) == 3 && diagnostics.TouchUntil > java.Cutoff, "live flags with a future deadline");
        device.OnPreUpdate();
        Check(java.Diagnostics.Count == 1, "unchanged diagnostics are not published again");
        java.Dashboard = 42;
        device.OnPreUpdate();
        Check(java.Diagnostics.Count == 2 && java.LastDiagnostics!.Token == 42, "a recreated dashboard receives a replay");
        java.Cutoff += AndroidUsbControllerDevice.DiagnosticsRefreshMs;
        java.Stream(0, touch, OniimaiFixtures.TouchFrame((1L << 34) - 1));
        java.Hid(1, io4, OniimaiFixtures.Io4Report(1, true));
        device.OnPreUpdate();
        Check(java.Diagnostics.Count == 3, "diagnostics are renewed before their deadline");
        java.Dashboard = 0;
        device.OnPreUpdate();
        Check(java.Diagnostics.Count == 3, "nothing is published after the dashboard closed");

        // Keyboard mode: a named variant without IO4 routes its keyboard through owned key events.
        var keyboardDevice = new List<AndroidUsbInterfaceDescriptor>
        {
            UsbFixtures.Hid(1, "onii-mai Keyboard", null, UsbFixtures.In(3)),
            UsbFixtures.Cdc(3, "onii-mai Touch", 4),
            UsbFixtures.Data(4),
        };
        var keyboardJava = new FakeJavaUsb();
        using var keyboard = new AndroidUsbControllerDevice(keyboardJava, () => 0f, () => false, null, null, false);
        var keyed = keyboardJava.Attach(UsbFixtures.Device("/dev/k", 0x1234, 0x5678, null, "onii-mai pad", true, keyboardDevice));
        keyboard.OnPreUpdate();
        var keyPlan = AndroidUsbJson.Parse(keyboardJava.Selections[0].Json);
        var routes = AndroidUsbJson.Array(AndroidUsbJson.Property(keyPlan, "keyboard"), "keys");
        Check(AndroidUsbJson.Int32(AndroidUsbJson.Property(keyPlan, "keyboard"), "interface") == 1 && routes.Count == 12,
            "keyboard mode installs the routes of its plan");
        var keyTouch = keyboardJava.Bind(keyed, 0);
        keyboardJava.Stream(0, keyTouch, OniimaiFixtures.TouchFrame(0));
        keyboardJava.Key(0, true);
        keyboardJava.Key(0, false);
        keyboardJava.Key(AndroidControllerFrame.P1ButtonIndex, true);
        keyboard.OnPreUpdate();
        Check(keyboard.ButtonRing.ButtonClicks[0] == 1 && !keyboard.ButtonRing.IsButtonCurrentlyOn(0),
            "a quick key tap is one click");
        Check(keyboard.Input.ButtonStates[AndroidControllerFrame.P1ButtonIndex] && keyboard.IsButtonConnected,
            "an owned P1 key holds slot 9");
    }

    /// <summary>
    /// Checks the JSON documents both languages exchange: the snapshot Java's <c>UsbCatalogue</c> writes (the same
    /// literal as <c>UsbDiscoveryPlanTest.SNAPSHOT</c>) parses into the C# model, and the open plans and candidate
    /// rules C# writes carry every member Java's <c>UsbOpenPlan</c> and <c>UsbCandidateRules</c> read.
    /// </summary>
    static void VerifyAndroidUsbSnapshotInterop()
    {
        const string javaSnapshot = "{\"revision\":4,\"pendingPermission\":0,\"devices\":[{\"attachment\":1,"
            + "\"path\":\"/dev/bus/usb/001/004\",\"vendorId\":3235,\"productId\":33,\"manufacturer\":null,"
            + "\"product\":\"onii-mai \\\"cab\\\"\",\"permitted\":true,\"denied\":false,\"interfaces\":["
            + "{\"id\":0,\"alternate\":0,\"class\":3,\"subclass\":0,\"protocol\":0,\"name\":\"I/O CONTROL BD;15257;\","
            + "\"cdcData\":-1,\"hid\":{\"numbered\":true,\"input\":[{\"id\":1,\"size\":63}],\"output\":[{\"id\":16,\"size\":63}]},"
            + "\"endpoints\":[{\"address\":129,\"type\":3,\"maxPacket\":64},{\"address\":1,\"type\":3,\"maxPacket\":64}]},"
            + "{\"id\":2,\"alternate\":0,\"class\":2,\"subclass\":2,\"protocol\":1,\"name\":\"onii-mai Touch\","
            + "\"cdcData\":3,\"hid\":null,\"endpoints\":[{\"address\":130,\"type\":3,\"maxPacket\":8}]},"
            + "{\"id\":3,\"alternate\":0,\"class\":10,\"subclass\":0,\"protocol\":0,\"name\":null,\"cdcData\":-1,"
            + "\"hid\":null,\"endpoints\":[{\"address\":131,\"type\":2,\"maxPacket\":64},{\"address\":2,\"type\":2,"
            + "\"maxPacket\":64}]}]}]}";
        var snapshot = AndroidUsbDescriptorSnapshot.Parse(javaSnapshot);
        var device = snapshot.Devices[0];
        Check(snapshot.Revision == 4 && snapshot.PendingPermission == 0 && device.Attachment == 1
            && device.Product == "onii-mai \"cab\"" && device.Manufacturer is null && device.IsPermitted && !device.IsDenied,
            "the Java snapshot parses with escapes, protected strings and permission state");
        var io4 = device.Interfaces[0];
        Check(io4.IsHid && io4.HidReports!.IsNumbered && io4.HidReports.OutputReports[0].ReportId == 16
            && io4.HidReports.MaxInputReportLength == 64 && io4.FindEndpoint(3, true)!.Address == 0x81,
            "HID report sizes and endpoint directions survive the round trip");
        Check(device.Interfaces[1].CdcDataInterface == 3 && device.Interfaces[1].InterfaceProtocol == 1,
            "the CDC union and the interface protocol survive the round trip");
        var named = AndroidUsbProfileRegistry.Shared.Match(device).Binding as GeneralAndroidUsbBinding;
        Check(named is not null && named.Io4!.Id == 0 && named.Keyboard is null,
            "a 3235:33 pair named onii-mai without its keyboard IF1 takes its buttons from the IF0 IO4 board");
        var unnamed = AndroidUsbDescriptorSnapshot.Parse(javaSnapshot.Replace("onii-mai ", "")).Devices[0];
        Check(unnamed.Product == "\"cab\"" && AndroidUsbProfileRegistry.Shared.Match(unnamed).Kind == AndroidUsbMatchKind.Unsupported,
            "an unnamed 3235:33 pair without the IF0 IO4 / IF1 keyboard composite layout is not a General controller");

        var oniimai = (GeneralAndroidUsbBinding)AndroidUsbProfileRegistry.Shared.Match(UsbFixtures.Oniimai("/dev/o", true, true)).Binding!;
        var plan = oniimai.CreateOpenPlan().ToJson();
        foreach (var member in new[] { "\"version\":1", "\"profile\":", "\"attachment\":", "\"channels\":", "\"slot\":",
            "\"kind\":", "\"interface\":", "\"alternate\":", "\"dataInterface\":", "\"in\":", "\"out\":", "\"requiredInput\":",
            "\"outputPolicy\":", "\"retryFirstMs\":", "\"retryMaxMs\":", "\"baud\":", "\"dataBits\":", "\"stopBits\":",
            "\"parity\":", "\"dtr\":", "\"rts\":", "\"startup\":[", "\"closing\":[", "\"hidNumbered\":", "\"hidInputLength\":",
            "\"hidInputId\":", "\"hidInputMinPayload\":", "\"hidOutputId\":", "\"hidOutputLength\":", "\"pause\":[", "\"close\":[", "\"payload\":[", "\"reply\":",
            "\"deadlineMs\":", "\"keyboard\":" })
        {
            Check(plan.Contains(member), "the open plan carries the member Java reads: " + member);
        }
        var rules = AndroidUsbProfileRegistry.Shared.CandidateRulesJson;
        foreach (var member in new[] { "\"version\":1", "\"rules\":[", "\"vendorId\":", "\"productId\":", "\"names\":[" })
        {
            Check(rules.Contains(member), "the candidate rules carry the member Java reads: " + member);
        }
    }

    /// <summary>A ring that is never connected, standing in for the configured mobile ring.</summary>
    sealed class FakeRing : IButtonRingDevice
    {
        /// <inheritdoc/>
        public bool IsConnected
        {
            get
            {
                return false;
            }
        }
        /// <inheritdoc/>
        public void OnPreUpdate()
        {
        }
        /// <inheritdoc/>
        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
        }
        /// <inheritdoc/>
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
        }
        /// <inheritdoc/>
        public bool IsButtonCurrentlyOn(int index)
        {
            return false;
        }
    }
}

/// <summary>
/// Simulates the generic Java USB transport for the device checks: it publishes descriptor snapshots, binds plans,
/// queues channel records into batches in the production format, acknowledges LED commands like the board, and
/// records every call.
/// </summary>
internal sealed class FakeJavaUsb : IAndroidUsbControllerTransport
{
    /// <summary>One recorded selection.</summary>
    internal readonly struct Selection
    {
        /// <summary>Creates a selection.</summary>
        /// <param name="revision">The revision.</param>
        /// <param name="attachment">The attachment.</param>
        /// <param name="action">The action.</param>
        /// <param name="json">The plan or status JSON.</param>
        internal Selection(long revision, long attachment, int action, string json)
        {
            Revision = revision;
            Attachment = attachment;
            Action = action;
            Json = json;
        }

        /// <summary>Gets the revision.</summary>
        internal long Revision { get; }
        /// <summary>Gets the attachment.</summary>
        internal long Attachment { get; }
        /// <summary>Gets the action.</summary>
        internal int Action { get; }
        /// <summary>Gets the plan or status JSON.</summary>
        internal string Json { get; }
    }

    /// <summary>One recorded submission.</summary>
    internal readonly struct Submit
    {
        /// <summary>Creates a submission.</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="operation">The operation.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="payload">The payload.</param>
        internal Submit(long handle, long operation, int kind, byte[] payload)
            : this(handle, operation, kind, payload, Array.Empty<byte>(), -1)
        {
        }

        /// <summary>Creates a submission whose framing Java strips before the write.</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="operation">The operation.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="payload">The bytes Java writes, without the framing.</param>
        /// <param name="expectedReply">The expected reply of a command, or empty.</param>
        /// <param name="renewedAtMs">The renewal time of a frame, or -1.</param>
        internal Submit(long handle, long operation, int kind, byte[] payload, byte[] expectedReply, long renewedAtMs)
        {
            Handle = handle;
            Operation = operation;
            Kind = kind;
            Payload = payload;
            ExpectedReply = expectedReply;
            RenewedAtMs = renewedAtMs;
        }

        /// <summary>Gets the handle.</summary>
        internal long Handle { get; }
        /// <summary>Gets the operation.</summary>
        internal long Operation { get; }
        /// <summary>Gets the kind.</summary>
        internal int Kind { get; }
        /// <summary>Gets the payload.</summary>
        internal byte[] Payload { get; }
        /// <summary>Gets the expected reply of a command, or empty.</summary>
        internal byte[] ExpectedReply { get; }
        /// <summary>Gets the renewal time of a frame, or -1.</summary>
        internal long RenewedAtMs { get; }
        /// <summary>Gets whether the submission writes its payload.</summary>
        internal bool IsWrite => Kind == (int)AndroidUsbSubmitKind.Write || Kind == (int)AndroidUsbSubmitKind.Frame
            || Kind == (int)AndroidUsbSubmitKind.Command;
    }

    /// <summary>One recorded diagnostics publication.</summary>
    internal sealed class Published
    {
        /// <summary>Gets or sets the dashboard token.</summary>
        internal long Token { get; set; }
        /// <summary>Gets or sets the binding.</summary>
        internal long Binding { get; set; }
        /// <summary>Gets or sets the touch state.</summary>
        internal long Touch { get; set; }
        /// <summary>Gets or sets the buttons.</summary>
        internal int Buttons { get; set; }
        /// <summary>Gets or sets the flags.</summary>
        internal int Flags { get; set; }
        /// <summary>Gets or sets the status.</summary>
        internal int Status { get; set; }
        /// <summary>Gets or sets the touch deadline.</summary>
        internal long TouchUntil { get; set; }
        /// <summary>Gets or sets the button deadline.</summary>
        internal long ButtonsUntil { get; set; }
    }

    /// <summary>The source of attachment tokens.</summary>
    private long _nextAttachment;
    /// <summary>The source of binding generations.</summary>
    private long _nextBinding;
    /// <summary>The source of handles.</summary>
    private long _nextHandle = 20;
    /// <summary>The records of the next batch.</summary>
    private AndroidUsbBatchWriter _records = new();
    /// <summary>The I/O records of the LED channel.</summary>
    private AndroidUsbBatchWriter _io = new();
    /// <summary>The pending batch flags.</summary>
    private AndroidUsbBatchFlags _flags;
    /// <summary>Whether <see cref="_records"/> holds an input record: a report, stream bytes, a key or a gap.</summary>
    private bool _recordsHaveInput;
    /// <summary>The records of the binding the latest <see cref="Unbind"/> ended, kept for one final batch, or null.</summary>
    private AndroidUsbBatchWriter? _finalRecords;
    /// <summary>The flags of the ended binding's final batch.</summary>
    private AndroidUsbBatchFlags _finalFlags;
    /// <summary>The attachment of the ended binding.</summary>
    private long _finalAttachment;
    /// <summary>The generation of the ended binding.</summary>
    private long _finalBinding;
    /// <summary>The plan ID of the ended binding.</summary>
    private long _finalPlan;
    /// <summary>The snapshots by revision.</summary>
    private readonly Dictionary<long, string> _snapshots = new();
    /// <summary>The next record sequence.</summary>
    private long _sequence;
    /// <summary>The newest LED incarnation, also one whose open failed.</summary>
    private long _ledNewest;
    /// <summary>The LED incarnation before <see cref="_ledNewest"/>.</summary>
    private long _ledPrevious;
    /// <summary>The plan ID of the newest open plan Java accepted, by attachment.</summary>
    private readonly Dictionary<long, long> _acceptedPlans = new();

    /// <summary>Gets the session switch calls.</summary>
    internal List<(bool Enabled, string? Rules)> EnableCalls { get; } = new();
    /// <summary>Gets the selections.</summary>
    internal List<Selection> Selections { get; } = new();
    /// <summary>Gets the submissions.</summary>
    internal List<Submit> Submits { get; } = new();
    /// <summary>Gets the failed channel handles.</summary>
    internal List<long> FailedChannels { get; } = new();
    /// <summary>Gets the diagnostics publications.</summary>
    internal List<Published> Diagnostics { get; } = new();
    /// <summary>Gets the reported text focus values.</summary>
    internal List<bool> TextFocus { get; } = new();
    /// <summary>Gets the number of batch reads.</summary>
    internal int Polls { get; private set; }
    /// <summary>Gets the latest revision.</summary>
    internal long Revision { get; private set; }
    /// <summary>Gets the bound attachment.</summary>
    internal long Attachment { get; private set; }
    /// <summary>Gets the binding generation.</summary>
    internal long Binding { get; private set; }
    /// <summary>Gets the plan ID Java reports for the binding generation, or zero.</summary>
    internal long BindingPlan { get; private set; }
    /// <summary>Gets or sets the dashboard token.</summary>
    internal long Dashboard { get; set; }
    /// <summary>Gets or sets the capture cutoff.</summary>
    internal long Cutoff { get; set; } = 1000;
    /// <summary>Gets or sets whether gameplay ingress is open.</summary>
    internal bool InputOpen { get; set; } = true;
    /// <summary>Gets or sets whether latest-frame writes are accepted.</summary>
    internal bool AcceptWrites { get; set; } = true;
    /// <summary>Gets or sets whether the LED board stays silent.</summary>
    internal bool SilentLed { get; set; }
    /// <summary>Gets the current LED handle, or zero.</summary>
    internal long LedHandle { get; private set; }
    /// <summary>Gets the number of LED reopen requests.</summary>
    internal int Reopens { get; private set; }
    /// <summary>Gets or sets the number of LED reopen requests that fail before one succeeds.</summary>
    internal int FailReopens { get; set; }
    /// <summary>Gets the LED reopen requests Java rejected because they named a retired handle.</summary>
    internal int StaleReopens { get; private set; }
    /// <summary>Gets the worker times of the LED reopen requests, when <see cref="ReopenClock"/> is set.</summary>
    internal List<long> ReopenTimes { get; } = new();
    /// <summary>Gets or sets the clock recorded with each LED reopen request.</summary>
    internal Func<long>? ReopenClock { get; set; }
    /// <summary>Gets the number of settled submissions Java accepted.</summary>
    internal int Settles { get; private set; }
    /// <summary>Gets the latest diagnostics publication.</summary>
    internal Published? LastDiagnostics => Diagnostics.Count == 0 ? null : Diagnostics[Diagnostics.Count - 1];

    /// <summary>Publishes a catalogue revision with one device.</summary>
    /// <param name="device">The device; its attachment token is replaced by a new one.</param>
    /// <returns>The attachment token.</returns>
    internal long Attach(AndroidUsbDeviceDescriptor device)
    {
        var attachment = ++_nextAttachment;
        Publish(WithAttachment(device, attachment));
        return attachment;
    }

    /// <summary>Copies a device with another attachment token.</summary>
    /// <param name="device">The device.</param>
    /// <param name="attachment">The attachment token.</param>
    /// <returns>The copy.</returns>
    internal static AndroidUsbDeviceDescriptor WithAttachment(AndroidUsbDeviceDescriptor device, long attachment)
    {
        return new AndroidUsbDeviceDescriptor(attachment, device.DevicePath, device.VendorId, device.ProductId,
            device.Manufacturer, device.Product, device.IsPermitted, device.IsDenied, device.Interfaces);
    }

    /// <summary>Publishes a catalogue revision.</summary>
    /// <param name="devices">The devices.</param>
    internal void Publish(params AndroidUsbDeviceDescriptor[] devices)
    {
        Revision++;
        _snapshots[Revision] = SnapshotJson(Revision, devices);
    }

    /// <summary>Binds a plan Unity selected and opens its first channel.</summary>
    /// <param name="attachment">The attachment.</param>
    /// <param name="slot">The first channel slot.</param>
    /// <param name="reattached">Whether this is a physical reattachment.</param>
    /// <param name="planId">
    /// The plan ID of the plan Java binds, or -1 for the newest open plan it accepted for the attachment, zero
    /// without one.
    /// </param>
    /// <returns>The handle of the first channel.</returns>
    internal long Bind(long attachment, int slot, bool reattached = false, long planId = -1)
    {
        Binding = ++_nextBinding + 100;
        var newest = _acceptedPlans.TryGetValue(attachment, out var accepted) ? accepted : 0;
        BindingPlan = planId >= 0 ? planId : newest;
        Attachment = attachment;
        _records = new AndroidUsbBatchWriter();
        _recordsHaveInput = false;
        _flags |= AndroidUsbBatchFlags.Reset | (reattached ? AndroidUsbBatchFlags.AwaitNeutral : 0);
        return Open(slot);
    }

    /// <summary>
    /// Ends the binding. Like Java, the input records the binding accepted before it ended, with its other records, stay
    /// for one final batch of its generation flagged <see cref="AndroidUsbBatchFlags.Unbound"/>; one ended binding at a time.
    /// </summary>
    internal void Unbind()
    {
        if (Binding != 0 && InputOpen && _finalRecords is null && _recordsHaveInput)
        {
            _finalRecords = _records;
            _finalFlags = _flags;
            _finalAttachment = Attachment;
            _finalBinding = Binding;
            _finalPlan = BindingPlan;
            _flags &= ~AndroidUsbBatchFlags.RecordsDropped;
        }
        Binding = 0;
        BindingPlan = 0;
        Attachment = 0;
        LedHandle = 0;
        _records = new AndroidUsbBatchWriter();
        _recordsHaveInput = false;
        _flags |= AndroidUsbBatchFlags.Reset;
    }

    /// <summary>Opens a channel of the binding.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>The handle.</returns>
    internal long Open(int slot)
    {
        var handle = ++_nextHandle;
        Record(AndroidUsbRecordKind.Opened, slot, handle, Array.Empty<byte>());
        if (slot == GeneralAndroidUsbBinding.LedSlot)
        {
            LedHandle = handle;
            NewLedIncarnation(handle);
            _io.Add(AndroidUsbRecordKind.Opened, slot, handle, ++_sequence, Cutoff, Array.Empty<byte>());
        }
        return handle;
    }

    /// <summary>Fails the first open of an optional channel, as Java reports it: a failure record without an opened one.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>The incarnation of the failed open.</returns>
    internal long FailOpen(int slot)
    {
        var handle = ++_nextHandle;
        Record(AndroidUsbRecordKind.Failed, slot, handle, Array.Empty<byte>());
        if (slot == GeneralAndroidUsbBinding.LedSlot)
        {
            LedHandle = 0;
            NewLedIncarnation(handle);
            _io.Add(AndroidUsbRecordKind.Failed, slot, handle, ++_sequence, Cutoff, Array.Empty<byte>());
        }
        return handle;
    }

    /// <summary>
    /// Records a lifecycle event of the LED channel like Java: in the channel's <c>waitUsbIo</c> records and in the
    /// binding's batch, so the device always learns the newest handle.
    /// </summary>
    /// <param name="kind">The lifecycle kind.</param>
    /// <param name="handle">The handle.</param>
    private void LedEvent(AndroidUsbRecordKind kind, long handle)
    {
        _io.Add(kind, GeneralAndroidUsbBinding.LedSlot, handle, ++_sequence, Cutoff, Array.Empty<byte>());
        Record(kind, GeneralAndroidUsbBinding.LedSlot, handle, Array.Empty<byte>());
    }

    /// <summary>Records a new LED incarnation; only it and the one before it stay addressable, like Java's.</summary>
    /// <param name="handle">The incarnation.</param>
    private void NewLedIncarnation(long handle)
    {
        _ledPrevious = _ledNewest;
        _ledNewest = handle;
    }

    /// <summary>Queues a HID report.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="handle">The handle.</param>
    /// <param name="report">The report.</param>
    internal void Hid(int slot, long handle, byte[] report)
    {
        Record(AndroidUsbRecordKind.HidReport, slot, handle, report);
    }

    /// <summary>Queues stream bytes.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="handle">The handle.</param>
    /// <param name="bytes">The bytes.</param>
    internal void Stream(int slot, long handle, byte[] bytes)
    {
        Record(AndroidUsbRecordKind.StreamData, slot, handle, bytes);
    }

    /// <summary>Queues a gap.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="handle">The handle.</param>
    /// <param name="lost">The lost records.</param>
    internal void Gap(int slot, long handle, int lost)
    {
        Record(AndroidUsbRecordKind.Gap, slot, handle, BitConverter.GetBytes(lost));
        _flags |= AndroidUsbBatchFlags.RecordsDropped;
    }

    /// <summary>Queues an owned key event.</summary>
    /// <param name="buttonSlot">The button slot.</param>
    /// <param name="down">Whether pressed.</param>
    internal void Key(int buttonSlot, bool down)
    {
        Record(AndroidUsbRecordKind.KeyEvent, 255, 0, new[] { (byte)buttonSlot, (byte)(down ? 1 : 0) });
    }

    /// <summary>Queues an output completion.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="handle">The handle.</param>
    /// <param name="operation">The operation.</param>
    /// <param name="status">The status.</param>
    internal void Completed(int slot, long handle, long operation, int status)
    {
        var payload = new byte[12];
        BitConverter.GetBytes(operation).CopyTo(payload, 0);
        BitConverter.GetBytes(status).CopyTo(payload, 8);
        Record(AndroidUsbRecordKind.OutputCompleted, slot, handle, payload);
    }

    /// <summary>Closes the LED handle for a pause, as Java does after its pause steps.</summary>
    internal void SuspendLed()
    {
        LedEvent(AndroidUsbRecordKind.Closed, LedHandle);
        LedHandle = 0;
    }

    /// <summary>Reopens the LED channel on resume and announces the new handle.</summary>
    internal void ResumeLed()
    {
        LedHandle = ++_nextHandle;
        NewLedIncarnation(LedHandle);
        LedEvent(AndroidUsbRecordKind.Opened, LedHandle);
    }

    /// <summary>Returns the payloads written to a handle.</summary>
    /// <param name="handle">The handle.</param>
    /// <returns>The payloads.</returns>
    internal List<byte[]> Writes(long handle)
    {
        var writes = new List<byte[]>();
        foreach (var submit in Submits)
        {
            if (submit.Handle == handle && submit.IsWrite)
            {
                writes.Add(submit.Payload);
            }
        }
        return writes;
    }

    /// <summary>Returns the LED command bytes written to every LED handle from a first one.</summary>
    /// <param name="first">The first LED handle.</param>
    /// <returns>The command bytes.</returns>
    internal List<int> Commands(long first)
    {
        var commands = new List<int>();
        foreach (var submit in Submits)
        {
            if (submit.Handle >= first && submit.IsWrite && submit.Payload.Length > 4 && submit.Payload[0] == 0xE0)
            {
                commands.Add(OniimaiFixtures.Decode(submit.Payload)[3]);
            }
        }
        return commands;
    }

    /// <inheritdoc/>
    public void SetEnabled(bool enabled, string? candidateRulesJson)
    {
        EnableCalls.Add((enabled, candidateRulesJson));
    }

    /// <inheritdoc/>
    public sbyte[]? PollUsb()
    {
        Polls++;
        if (TakeFinalBatch() is { } final)
        {
            return final;
        }
        var flags = _flags | (InputOpen ? AndroidUsbBatchFlags.InputOpen : 0);
        _flags = AndroidUsbBatchFlags.None;
        var batch = _records.ToArray(flags, Revision, Attachment, Binding, Dashboard,
            Binding == 0 ? 0 : AndroidUsbControllerDevice.StatusConnected, Cutoff, BindingPlan);
        _records = new AndroidUsbBatchWriter();
        _recordsHaveInput = false;
        Cutoff += 16;
        return ToSigned(batch);
    }

    /// <inheritdoc/>
    public string? UsbDescriptors(long revision)
    {
        return revision == Revision && _snapshots.TryGetValue(revision, out var json) ? json : null;
    }

    /// <inheritdoc/>
    public bool SelectUsb(long revision, long attachment, int action, string planJson)
    {
        Selections.Add(new Selection(revision, attachment, action, planJson));
        if (revision != Revision)
        {
            return false;
        }
        if (action == (int)AndroidUsbSelectionAction.Open)
        {
            _acceptedPlans[attachment] = PlanIdOf(planJson);
        }
        return true;
    }

    /// <summary>Reads the plan ID of a plan JSON as Java parses it.</summary>
    /// <param name="planJson">The plan JSON.</param>
    /// <returns>The plan ID, or zero when the plan names none.</returns>
    internal static long PlanIdOf(string planJson)
    {
        const string name = "\"planId\":";
        var start = planJson.IndexOf(name, StringComparison.Ordinal);
        if (start < 0)
        {
            return 0;
        }
        start += name.Length;
        var end = start;
        while (end < planJson.Length && char.IsDigit(planJson[end]))
        {
            end++;
        }
        var digits = planJson.Substring(start, end - start);
        return long.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public bool SubmitUsb(long binding, long handle, long operation, int kind, sbyte[] payload)
    {
        var bytes = MemoryMarshal.Cast<sbyte, byte>(payload.AsSpan()).ToArray();
        // Like Java, a frame drops its renewal time and a command its expected reply before the write.
        var expectedReply = Array.Empty<byte>();
        var renewedAtMs = -1L;
        if (kind == (int)AndroidUsbSubmitKind.Frame && bytes.Length > sizeof(long))
        {
            renewedAtMs = BinaryPrimitives.ReadInt64LittleEndian(bytes);
            bytes = bytes.AsSpan(sizeof(long)).ToArray();
        }
        else if (kind == (int)AndroidUsbSubmitKind.Command && bytes.Length > 1 + bytes[0])
        {
            expectedReply = bytes.AsSpan(1, bytes[0]).ToArray();
            bytes = bytes.AsSpan(1 + expectedReply.Length).ToArray();
        }
        Submits.Add(new Submit(handle, operation, kind, bytes, expectedReply, renewedAtMs));
        if (binding != Binding)
        {
            return false;
        }
        if (kind == (int)AndroidUsbSubmitKind.Open)
        {
            if (handle != _ledNewest && (LedHandle != 0 || handle != _ledPrevious))
            {
                StaleReopens++;
                return false;
            }
            Reopens++;
            if (ReopenClock is not null)
            {
                ReopenTimes.Add(ReopenClock());
            }
            if (LedHandle != 0)
            {
                LedEvent(AndroidUsbRecordKind.Closed, LedHandle);
                LedHandle = 0;
            }
            var opened = ++_nextHandle;
            NewLedIncarnation(opened);
            if (FailReopens > 0)
            {
                FailReopens--;
                LedEvent(AndroidUsbRecordKind.Failed, opened);
                return false;
            }
            LedHandle = opened;
            LedEvent(AndroidUsbRecordKind.Opened, LedHandle);
            return true;
        }
        if (kind == (int)AndroidUsbSubmitKind.Renew)
        {
            return true;
        }
        if (kind == (int)AndroidUsbSubmitKind.Settled)
        {
            Settles++;
            return true;
        }
        if (handle != LedHandle || LedHandle == 0)
        {
            return AcceptWrites;
        }
        var body = OniimaiFixtures.Decode(bytes);
        var command = body[3];
        if (!SilentLed && command != 0x7D)
        {
            var reply = OniimaiFixtures.Ack(body[0], command, 1, 1,
                command == 0xF0 ? Encoding.ASCII.GetBytes("15070-04xx") : Array.Empty<byte>());
            _io.Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.LedSlot, handle, ++_sequence, Cutoff, reply);
        }
        return true;
    }

    /// <inheritdoc/>
    public sbyte[]? WaitUsbIo(long binding, long handle, int timeoutMs)
    {
        // Like Java, only the newest LED incarnation and the one before it address the channel.
        if (binding != Binding || (handle != _ledNewest && handle != _ledPrevious))
        {
            return null;
        }
        var batch = _io.ToArray(AndroidUsbBatchFlags.None, 0, 0, binding, 0, 0, Cutoff);
        _io = new AndroidUsbBatchWriter();
        return ToSigned(batch);
    }

    /// <inheritdoc/>
    public bool FailUsbChannel(long binding, long handle)
    {
        FailedChannels.Add(handle);
        if (handle == LedHandle)
        {
            LedEvent(AndroidUsbRecordKind.Closed, handle);
            LedHandle = 0;
        }
        return binding == Binding;
    }

    /// <inheritdoc/>
    public void PublishDiagnostics(long dashboard, long binding, long touch34, int buttons12, int flags, int status,
                                   long touchUntilMs, long buttonsUntilMs)
    {
        Diagnostics.Add(new Published
        {
            Token = dashboard,
            Binding = binding,
            Touch = touch34,
            Buttons = buttons12,
            Flags = flags,
            Status = status,
            TouchUntil = touchUntilMs,
            ButtonsUntil = buttonsUntilMs,
        });
    }

    /// <inheritdoc/>
    public void SetTextInputFocused(bool focused)
    {
        TextFocus.Add(focused);
    }

    /// <inheritdoc/>
    public void AttachWorkerThread()
    {
    }

    /// <inheritdoc/>
    public void DetachWorkerThread()
    {
    }

    /// <summary>Writes a snapshot in the format Java publishes.</summary>
    /// <param name="revision">The revision.</param>
    /// <param name="devices">The devices.</param>
    /// <returns>The JSON.</returns>
    internal static string SnapshotJson(long revision, IReadOnlyList<AndroidUsbDeviceDescriptor> devices)
    {
        var builder = new StringBuilder();
        builder.Append("{\"revision\":").Append(revision).Append(",\"pendingPermission\":0,\"devices\":[");
        for (var d = 0; d < devices.Count; d++)
        {
            var device = devices[d];
            builder.Append(d > 0 ? ",{" : "{");
            AndroidUsbJson.WriteProperty(builder, "attachment", device.Attachment, true);
            AndroidUsbJson.WriteProperty(builder, "path", device.DevicePath);
            AndroidUsbJson.WriteProperty(builder, "vendorId", device.VendorId);
            AndroidUsbJson.WriteProperty(builder, "productId", device.ProductId);
            AndroidUsbJson.WriteName(builder, "manufacturer", false);
            WriteString(builder, device.Manufacturer);
            AndroidUsbJson.WriteName(builder, "product", false);
            WriteString(builder, device.Product);
            AndroidUsbJson.WriteProperty(builder, "permitted", device.IsPermitted);
            AndroidUsbJson.WriteProperty(builder, "denied", device.IsDenied);
            builder.Append(",\"interfaces\":[");
            for (var i = 0; i < device.Interfaces.Count; i++)
            {
                var descriptor = device.Interfaces[i];
                builder.Append(i > 0 ? ",{" : "{");
                AndroidUsbJson.WriteProperty(builder, "id", descriptor.Id, true);
                AndroidUsbJson.WriteProperty(builder, "alternate", descriptor.AlternateSetting);
                AndroidUsbJson.WriteProperty(builder, "class", descriptor.InterfaceClass);
                AndroidUsbJson.WriteProperty(builder, "subclass", descriptor.InterfaceSubclass);
                AndroidUsbJson.WriteProperty(builder, "protocol", descriptor.InterfaceProtocol);
                AndroidUsbJson.WriteName(builder, "name", false);
                WriteString(builder, descriptor.Name);
                AndroidUsbJson.WriteProperty(builder, "cdcData", descriptor.CdcDataInterface);
                builder.Append(",\"hid\":");
                if (descriptor.HidReports is null)
                {
                    builder.Append("null");
                }
                else
                {
                    builder.Append("{\"numbered\":").Append(descriptor.HidReports.IsNumbered ? "true" : "false");
                    WriteReports(builder, "input", descriptor.HidReports.InputReports);
                    WriteReports(builder, "output", descriptor.HidReports.OutputReports);
                    builder.Append('}');
                }
                builder.Append(",\"endpoints\":[");
                for (var e = 0; e < descriptor.Endpoints.Count; e++)
                {
                    var endpoint = descriptor.Endpoints[e];
                    builder.Append(e > 0 ? ",{" : "{");
                    AndroidUsbJson.WriteProperty(builder, "address", endpoint.Address, true);
                    AndroidUsbJson.WriteProperty(builder, "type", endpoint.Type);
                    AndroidUsbJson.WriteProperty(builder, "maxPacket", endpoint.MaxPacketSize);
                    builder.Append('}');
                }
                builder.Append("]}");
            }
            builder.Append("]}");
        }
        builder.Append("]}");
        return builder.ToString();
    }

    /// <summary>Appends a string or null.</summary>
    /// <param name="builder">The output.</param>
    /// <param name="value">The value.</param>
    private static void WriteString(StringBuilder builder, string? value)
    {
        if (value is null)
        {
            builder.Append("null");
        }
        else
        {
            AndroidUsbJson.WriteString(builder, value);
        }
    }

    /// <summary>Appends HID reports.</summary>
    /// <param name="builder">The output.</param>
    /// <param name="name">The member name.</param>
    /// <param name="reports">The reports.</param>
    private static void WriteReports(StringBuilder builder, string name, IReadOnlyList<AndroidUsbHidReport> reports)
    {
        builder.Append(",\"").Append(name).Append("\":[");
        for (var i = 0; i < reports.Count; i++)
        {
            builder.Append(i > 0 ? ",{" : "{");
            builder.Append("\"id\":").Append(reports[i].ReportId).Append(",\"size\":").Append(reports[i].PayloadSize).Append('}');
        }
        builder.Append(']');
    }

    /// <summary>Queues a record of the binding.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="handle">The handle.</param>
    /// <param name="payload">The payload.</param>
    private void Record(AndroidUsbRecordKind kind, int slot, long handle, byte[] payload)
    {
        _records.Add(kind, slot, handle, ++_sequence, Cutoff, payload);
        _recordsHaveInput |= kind is AndroidUsbRecordKind.HidReport or AndroidUsbRecordKind.StreamData
            or AndroidUsbRecordKind.KeyEvent or AndroidUsbRecordKind.KeyState or AndroidUsbRecordKind.Gap;
    }

    /// <summary>
    /// Takes the final batch of the binding the latest <see cref="Unbind"/> ended, like Java: it names that binding and no
    /// catalogue revision; a closed gameplay ingress has dropped it.
    /// </summary>
    /// <returns>The final batch, or null when none waits.</returns>
    private sbyte[]? TakeFinalBatch()
    {
        var records = _finalRecords;
        _finalRecords = null;
        if (records is null || !InputOpen)
        {
            return null;
        }
        var flags = _finalFlags | AndroidUsbBatchFlags.Unbound | AndroidUsbBatchFlags.InputOpen;
        var batch = records.ToArray(flags, 0, _finalAttachment, _finalBinding, Dashboard, 0, Cutoff, _finalPlan);
        Cutoff += 16;
        return ToSigned(batch);
    }

    /// <summary>Converts bytes to the wrapper's signed bytes.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The signed bytes.</returns>
    private static sbyte[] ToSigned(byte[] bytes)
    {
        return MemoryMarshal.Cast<byte, sbyte>(bytes.AsSpan()).ToArray();
    }
}
