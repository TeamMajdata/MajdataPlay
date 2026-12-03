#nullable enable
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;

internal static partial class Program
{
    /// <summary>
    /// Checks the final batch of an unplugged controller through the production device, drivers and dispatcher: a
    /// complete tap queued right before the unplug still counts in the next frame while nothing stays held, a press held
    /// at the unplug is released at once, the batch after it drops the driver, a reattachment keeps its own neutral
    /// gate, and the presses the controller saw after a release are told apart from presses it saw first.
    /// </summary>
    static void VerifyAndroidUsbUnplugFinalBatch()
    {
        VerifyDaoTapBeforeUnplug();
        VerifyDaoHeldAtUnplug();
        VerifyGeneralTapBeforeUnplug();
        VerifyPressesAfterRelease();
    }

    /// <summary>Binds a Maimoller and drains one neutral report.</summary>
    /// <param name="java">The fake transport.</param>
    /// <param name="device">The device.</param>
    /// <param name="reattached">Whether Java binds it as a physical reattachment.</param>
    /// <returns>The HID handle.</returns>
    static long BindNeutralMaimoller(FakeJavaUsb java, AndroidUsbControllerDevice device, bool reattached = false)
    {
        var attachment = java.Attach(UsbFixtures.Maimoller("/dev/m", true, 0,
            UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3))));
        device.OnPreUpdate();
        var handle = java.Bind(attachment, 0, reattached);
        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0));
        device.OnPreUpdate();
        return handle;
    }

    /// <summary>Codex's check: an A1 press and release queued, then the unplug before Unity polls.</summary>
    static void VerifyDaoTapBeforeUnplug()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var handle = BindNeutralMaimoller(java, device);
        var generation = device.BindingGeneration;
        Check(device.IsButtonConnected && device.Driver is not null, "unplug: the Maimoller is bound and neutral");

        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0x80, 0x01));
        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0));
        java.Unbind();
        device.OnPreUpdate();
        Check(device.ButtonRing.ButtonClicks[0] == 1 && device.Input.ButtonHadOn[0],
            "unplug: an A1 tap completed right before the unplug still counts");
        Check(device.TouchPanel.SensorClicks[7] == 1, "unplug: so does the sensor tapped with it");
        Check(!device.ButtonRing.IsButtonCurrentlyOn(0) && !device.Input.ButtonStates[0]
            && !device.TouchPanel.IsSensorCurrentlyOn(7), "unplug: nothing is held after the final batch");
        Check(device.BindingGeneration == generation && !device.IsButtonConnected && !device.IsTouchConnected
            && !device.IsLedConnected, "unplug: the ended binding's driver applied it and reports disconnected");

        device.OnPreUpdate();
        Check(device.Driver is null && device.BindingGeneration == 0, "unplug: the next batch drops the driver");
        Check(device.ButtonRing.ButtonClicks[0] == 0 && !device.Input.ButtonHadOn[0],
            "unplug: the final tap is published once");
    }

    /// <summary>A press held at the unplug is delivered and released in the same frame.</summary>
    static void VerifyDaoHeldAtUnplug()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var handle = BindNeutralMaimoller(java, device);
        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0x02));
        java.Unbind();
        device.OnPreUpdate();
        Check(device.ButtonRing.ButtonClicks[1] == 1 && device.Input.ButtonHadOn[1] && device.Input.ButtonHadOff[1]
            && !device.ButtonRing.IsButtonCurrentlyOn(1), "unplug: a press held at the unplug counts and is released");

        // Unity selects the reattached controller after the final batch; Java binds it awaiting neutral.
        device.OnPreUpdate();
        var reattached = java.Attach(UsbFixtures.Maimoller("/dev/m", true, 0,
            UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3))));
        device.OnPreUpdate();
        handle = java.Bind(reattached, 0, true);
        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0x02));
        device.OnPreUpdate();
        Check(device.Driver is not null && !device.ButtonRing.IsButtonCurrentlyOn(1) && device.ButtonRing.ButtonClicks[1] == 0,
            "unplug: the reattachment keeps its neutral gate for a press held across it");
        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0));
        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0x02));
        device.OnPreUpdate();
        Check(device.ButtonRing.IsButtonCurrentlyOn(1) && device.ButtonRing.ButtonClicks[1] == 1,
            "unplug: after a neutral report the reattached controller presses again");
    }

    /// <summary>The General driver: a touch and an IO4 tap queued before the unplug still count.</summary>
    static void VerifyGeneralTapBeforeUnplug()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
        java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
        device.OnPreUpdate();
        Check(device.IsButtonConnected && device.IsTouchConnected, "unplug: the onii-mai is bound and neutral");

        java.Stream(0, touch, OniimaiFixtures.TouchFrame(1L << 3));
        java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(1, io4, OniimaiFixtures.Io4Report(1 << 4, false));
        java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
        java.Hid(1, io4, OniimaiFixtures.Io4Report(1 << 5, false));
        java.Unbind();
        device.OnPreUpdate();
        Check(device.TouchPanel.SensorClicks[3] == 1 && device.ButtonRing.ButtonClicks[4] == 1
            && device.ButtonRing.ButtonClicks[5] == 1, "unplug: the onii-mai's final touch and ring taps count");
        Check(!device.ButtonRing.IsButtonCurrentlyOn(5) && !device.TouchPanel.IsSensorCurrentlyOn(3),
            "unplug: the onii-mai holds nothing after its final batch");
        device.OnPreUpdate();
        Check(device.Driver is null && device.ButtonRing.ButtonClicks[4] == 0, "unplug: the onii-mai driver is dropped");
    }

    /// <summary>
    /// Checks <see cref="AndroidControllerInputState.ButtonPressedAfterRelease"/> through both drivers: a press after a
    /// neutral report, also one the neutral gate armed on within the same batch, is a press after a release; a press
    /// the controller saw first, such as one held while it connected, is not.
    /// </summary>
    static void VerifyPressesAfterRelease()
    {
        var java = new FakeJavaUsb();
        using (var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false))
        {
            var attachment = java.Attach(UsbFixtures.Maimoller("/dev/m", true, 0,
                UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3))));
            device.OnPreUpdate();
            var handle = java.Bind(attachment, 0);
            java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0x01));
            device.OnPreUpdate();
            Check(device.ButtonRing.ButtonClicks[0] == 1 && !device.ButtonRing.IsPressedAfterRelease(0),
                "a press the Maimoller saw first counts as a click but not as a press after a release");
            java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0));
            java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0x01));
            java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0));
            device.OnPreUpdate();
            Check(device.ButtonRing.ButtonClicks[0] == 1 && device.ButtonRing.IsPressedAfterRelease(0),
                "a tap after a neutral report is a press after a release");
            device.OnPreUpdate();
            Check(!device.ButtonRing.IsPressedAfterRelease(0), "a press after a release is reported for its frame only");
        }

        java = new FakeJavaUsb();
        using (var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false))
        {
            var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
            device.OnPreUpdate();
            var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
            // The neutral gate of a new onii-mai binding arms on the neutral reports, then A3 is tapped in one batch.
            java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
            java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
            java.Hid(1, io4, OniimaiFixtures.Io4Report(1 << 2, false));
            java.Hid(1, io4, OniimaiFixtures.Io4Report(0, false));
            device.OnPreUpdate();
            Check(device.ButtonRing.ButtonClicks[2] == 1 && !device.ButtonRing.IsButtonCurrentlyOn(2)
                && device.ButtonRing.IsPressedAfterRelease(2), "a tap after the gate armed is a press after a release");
        }
    }
}
