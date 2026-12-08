#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using MajdataPlay.Settings;

// Generated from Assets/Tests/EditMode/Game/IO/RosenAndroidUsbTests.cs, which is the source of truth; the
// language file and generic source checks at the end exist only here.
internal static partial class Program
{
    /// <summary>
    /// Checks the unified Rosen Android USB profile against the onii-mai and mai_pico descriptor layouts in every input
    /// mode, the wire formats against emulations of the whowechina/mai_pico firmware, the controller type and input mode
    /// preferences, their live switching on a connected controller, the Android USB setting texts, and that the generic
    /// Android USB layer names no controller profile.
    /// </summary>
    static void VerifyRosenAndroidUsb()
    {
        Rosen_MaiPicoIo4ModeMatches();
        Rosen_MaiPicoKeyModes();
        Rosen_MaiPicoJoystickKeepsTheBanner();
        Live_MaiPicoJoystickBannerIsWritten();
        Rosen_MissingKeyboardFallsBackToIo4();
        Rosen_OniimaiInputModes();
        Rosen_RolesFromWords();
        Rosen_MaiPicoRejectionsAndPermission();
        Rosen_FirmwareKeyMaps();
        Rosen_Io4FirmwareButtons();
        Rosen_KeyModeIgnoresIo4Input();
        Rosen_MaiPicoTouchPacking();
        Rosen_MaiPicoLedFraming();
        Rosen_BannerReportMatchesFirmware();
        Rosen_PreferencesFilterProfiles();
        Rosen_SettingMapping();
        Live_InputModeReopensTheBoundController();
        Live_ControllerTypeReleasesAndReselects();
        Live_DaoIgnoresInputMode();
        Live_ChoiceChangedWhileOpening();
        Live_DroppedInputModeChangeIsRetried();
        Live_RapidInputModeChangesFollowTheirBindings();
        Live_TransientUnbindKeepsTheKey1Binding();
        Live_LateBindingKeepsItsOwnPlan();
        Live_InheritedExcludedBindingIsReleased();
        Live_ChoiceChangedBeforeBinding();
        RosenSettingTextsAreComplete();
        RosenSettingTextsAreBrandFree();
        RosenSettingDescriptionsAreGeneric();
        GenericAndroidUsbSourcesNameNoProfile();
    }

    /// <summary>The managed slot of the Test switch.</summary>
    const int TestSlot = 8;
    /// <summary>The managed slot of the P1 select switch.</summary>
    const int P1Slot = 9;
    /// <summary>The managed slot of the Service switch.</summary>
    const int ServiceSlot = 10;

    /// <summary>mai_pico in its IO4 firmware mode matches with IF0 IO4, the touch and LED ports, and IF1 unclaimed.</summary>
    static void Rosen_MaiPicoIo4ModeMatches()
    {
        var match = AndroidUsbProfileRegistry.Shared.Match(MaiPicoFixtures.Device("/dev/mp", true, true));
        var binding = match.Binding as RosenAndroidUsbBinding;
        Check(match.Kind == AndroidUsbMatchKind.Match && binding is not null
            && binding.ProfileId == RosenAndroidUsbProfile.ProfileId && binding.ProfileId == "rosen",
            "mai_pico matches the Rosen profile");
        Check(binding!.Io4!.Id == 0 && binding.Keyboard is null && binding.KeyRoutes.Count == 0,
            "IF0 is the IO4 board and the NKRO keyboard stays unclaimed in IO4 mode");
        Check(binding.Touch.Id == 4 && binding.TouchData.Id == 5, "the touch port is IF4 with data IF5");
        Check(binding.Led!.Id == 6 && binding.LedData!.Id == 7, "the LED port is IF6 with data IF7");

        var plan = binding.CreateOpenPlan();
        Check(plan.ProfileId == "rosen" && plan.Channels.Count == 3 && plan.KeyboardInterface == -1
            && plan.RingLightingSlot == RosenAndroidUsbBinding.LedSlot, "three channels without key routes");
        foreach (var channel in plan.Channels)
        {
            Check(channel.InterfaceId != 1 && channel.InterfaceId != 2 && channel.InterfaceId != 8
                && channel.DataInterfaceId != 3 && channel.DataInterfaceId != 9,
                $"slot {channel.Slot} never claims the NKRO, command line or AIME interfaces");
        }
        var touch = plan.FindChannel(RosenAndroidUsbBinding.TouchSlot)!;
        Check(touch.Kind == AndroidUsbTransferKind.CdcAcm && touch.InterfaceId == 4 && touch.DataInterfaceId == 5
            && touch.BaudRate == 9600 && touch.DataBits == 8 && touch.StopBits == 1 && touch.Parity == 0
            && touch.IsRequiredInput && Encoding.ASCII.GetString(touch.StartupBytes) == "{HALT}{RSET}{STAT}"
            && Encoding.ASCII.GetString(touch.ClosingBytes) == "{HALT}", "touch at 9600 8N1 with HALT RSET STAT");
        var io4 = plan.FindChannel(RosenAndroidUsbBinding.Io4Slot)!;
        Check(io4.Kind == AndroidUsbTransferKind.Hid && io4.InterfaceId == 0 && io4.IsRequiredInput && io4.HidNumbered
            && io4.HidInputReportLength == 64 && io4.HidOutputReportId == 0x10 && io4.HidOutputReportLength == 64
            && io4.OutputPolicy == AndroidUsbOutputPolicy.LatestFrame && io4.FrameLifetimeMs == 1000
            && io4.CloseSteps.Count == 1 && io4.PauseSteps.Count == 1, "IO4 input with the 64-byte banner output");
        Check(io4.InEndpoint >= 0, "the IO4 mode reads the IO4 board's interrupt IN endpoint");
        var dark = io4.CloseSteps[0].Payload;
        Check(dark.Length == 64 && dark[0] == 0x10 && dark[1] == 0x41 && dark[2] == 0xFC && dark[4] == 0 && dark[6] == 0
            && dark[8] == 0, "the banner blackout report is prearmed");
        var led = plan.FindChannel(RosenAndroidUsbBinding.LedSlot)!;
        Check(led.InterfaceId == 6 && led.DataInterfaceId == 7 && led.BaudRate == 115200 && !led.IsRequiredInput
            && led.OutputPolicy == AndroidUsbOutputPolicy.Acknowledged, "the LED port is acknowledged output");
        var expected = RosenProtocol.CreateTerminalBlackout(RosenProtocol.LedNode, RosenProtocol.LedBase, true);
        var commands = new List<int>();
        for (var i = 0; i < led.CloseSteps.Count; i++)
        {
            Check(OniimaiFixtures.Same(led.CloseSteps[i].Payload, expected[i].Packet)
                && OniimaiFixtures.Same(led.CloseSteps[i].ExpectedReply!, expected[i].ExpectedReply)
                && OniimaiFixtures.Same(led.PauseSteps[i].Payload, expected[i].Packet), $"blackout step {i}");
            commands.Add(OniimaiFixtures.Decode(led.CloseSteps[i].Payload)[3]);
        }
        Check(commands.Count == 10 && commands.FindAll(command => command == 0x31).Count == 8 && commands[8] == 0x3C
            && commands[9] == 0x39, "the 10-step blackout: eight 0x31 lamps, the 0x3C commit and the 0x39 cabinet light");
    }

    /// <summary>mai_pico's key modes: the joystick IF0 is never opened and the NKRO key maps follow the input mode.</summary>
    static void Rosen_MaiPicoKeyModes()
    {
        var keyFirmware = MaiPicoFixtures.Device("/dev/mp", true, false);
        var fallback = Bind(keyFirmware, AndroidUsbInputMode.Io4);
        Check(fallback.Io4 is null && fallback.Keyboard!.Id == 1 && SameRoutes(fallback.KeyRoutes, false),
            "IO4 mode without an IO4 board falls back to the first-player keyboard");
        Check(fallback.CreateOpenPlan().FindChannel(RosenAndroidUsbBinding.Io4Slot) is null,
            "the joystick that replaces the IO4 board is never opened");
        var key1 = Bind(keyFirmware, AndroidUsbInputMode.Key1);
        Check(key1.Keyboard!.Id == 1 && SameRoutes(key1.KeyRoutes, false), "Key1 routes the first-player map");
        var key2 = Bind(keyFirmware, AndroidUsbInputMode.Key2);
        Check(key2.Keyboard!.Id == 1 && SameRoutes(key2.KeyRoutes, true), "Key2 routes the second-player map");
        var plan = key2.CreateOpenPlan();
        Check(plan.KeyboardInterface == 1 && plan.KeyRoutes.Count == 11 && plan.KeyRoutes[0].KeyCode == 152,
            "the plan routes the keypad of the second-player map");

        var io4Firmware = MaiPicoFixtures.Device("/dev/mp", true, true);
        var keyed = Bind(io4Firmware, AndroidUsbInputMode.Key1);
        var keyedPlan = keyed.CreateOpenPlan();
        var io4 = keyedPlan.FindChannel(RosenAndroidUsbBinding.Io4Slot)!;
        Check(keyed.Io4!.Id == 0 && keyed.Keyboard!.Id == 1 && keyedPlan.KeyboardInterface == 1 && !io4.IsRequiredInput
            && io4.HidOutputReportId == 0x10, "a keyboard mode keeps the IO4 board for the banner only");
        Check(io4.InEndpoint == -1 && io4.HidInputReportLength == 0 && io4.OutEndpoint >= 0,
            "the banner-only IO4 board is output-only HID: no IN endpoint is claimed or read");
        Check(!string.Equals(keyedPlan.ToJson(), Bind(io4Firmware, AndroidUsbInputMode.Io4).CreateOpenPlan().ToJson(),
            StringComparison.Ordinal), "the input mode changes the plan");
    }

    /// <summary>
    /// mai_pico's key modes rename IF0 to <c>Mai Pico Joystick</c> but keep its 64-byte output report 0x10: Key1 and
    /// Key2 open it as output-only banner HID with the pause and close blackout and the one-second frame lifetime.
    /// </summary>
    static void Rosen_MaiPicoJoystickKeepsTheBanner()
    {
        var device = MaiPicoFixtures.KeyModeDeviceWithReports("/dev/mp");
        foreach (var mode in new[] { AndroidUsbInputMode.Key1, AndroidUsbInputMode.Key2, AndroidUsbInputMode.Io4 })
        {
            var binding = Bind(device, mode);
            Check(binding.Io4?.Id == 0 && binding.Keyboard?.Id == 1,
                $"{mode}: the keyboard supplies the buttons and IF0 carries the banner");
            var banner = binding.CreateOpenPlan().FindChannel(RosenAndroidUsbBinding.Io4Slot);
            Check(banner is not null && banner.Kind == AndroidUsbTransferKind.Hid && banner.InterfaceId == 0
                && !banner.IsRequiredInput && banner.HidNumbered && banner.HidOutputReportId == 0x10
                && banner.HidOutputReportLength == 64 && banner.OutputPolicy == AndroidUsbOutputPolicy.LatestFrame
                && banner.FrameLifetimeMs == 1000, $"{mode}: the joystick opens as output-only banner HID");
            Check(banner!.PauseSteps.Count == 1 && banner.CloseSteps.Count == 1, $"{mode}: pause and close black it out");
            // Codex round 12 case: the banner never depends on the joystick's interrupt IN, so Java runs no reader
            // and forwards no IF0 input report.
            Check(banner.InEndpoint == -1 && banner.HidInputReportLength == 0 && banner.OutEndpoint >= 0,
                $"{mode}: the banner claims no IN endpoint and writes its OUT endpoint");
            var json = binding.CreateOpenPlan().ToJson();
            var bannerHead = "\"slot\":1,\"kind\":2,\"interface\":0,\"alternate\":0,\"dataInterface\":-1,"
                + "\"in\":-1,";
            Check(json.IndexOf(bannerHead, StringComparison.Ordinal) >= 0
                && json.IndexOf("\"hidInputLength\":0,", StringComparison.Ordinal) >= 0,
                $"{mode}: the plan JSON names no IN endpoint or input report for the banner");
            foreach (var dark in new[] { banner.PauseSteps[0].Payload, banner.CloseSteps[0].Payload })
            {
                Check(dark.Length == 64 && dark[0] == 0x10 && dark[1] == 0x41 && dark[2] == 0xFC && dark[4] == 0
                    && dark[6] == 0 && dark[8] == 0, $"{mode}: the blackout is the dark banner report");
            }
        }

        var unverified = MaiPicoFixtures.Device("/dev/mp", true, false);
        Check(Bind(unverified, AndroidUsbInputMode.Key1).Io4 is null,
            "a joystick without its report descriptor is never opened");
        var interfaces = MaiPicoFixtures.Interfaces(false, true);
        interfaces[0] = UsbFixtures.Hid(0, "Mai Pico Joystick", new AndroidUsbHidReportLayout(true,
            new[] { new AndroidUsbHidReport(1, 63) }, new[] { new AndroidUsbHidReport(0x11, 63) }),
            UsbFixtures.In(3), UsbFixtures.Out(3));
        Check(Bind(MaiPicoFixtures.Device("/dev/mp", true, interfaces), AndroidUsbInputMode.Key2).Io4 is null,
            "a joystick without the 0x10 ceiling report is never opened");
    }

    /// <summary>
    /// A live mai_pico in a key mode writes the banner through its joystick and blacks it out on close, in Key1 and
    /// Key2.
    /// </summary>
    static void Live_MaiPicoJoystickBannerIsWritten()
    {
        foreach (var mode in new[] { AndroidUsbInputMode.Key1, AndroidUsbInputMode.Key2 })
        {
            var java = new FakeJavaUsb();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            device.Configure(null, mode);
            var attachment = java.Attach(MaiPicoFixtures.KeyModeDeviceWithReports("/dev/mp"));
            device.OnPreUpdate();
            Check(Last(java).Action == (int)AndroidUsbSelectionAction.Open && Keys(Last(java).Json) > 0,
                $"{mode}: the key-mode controller opens with its key routes");
            var touch = java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
            var banner = java.Open(RosenAndroidUsbBinding.Io4Slot);
            java.Stream(RosenAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
            device.OnPreUpdate();
            Check(device.Driver?.ProfileId == "rosen" && device.IsButtonConnected, $"{mode}: the controller is bound");
            var colors = new UnityEngine.Color[8];
            colors[0] = new UnityEngine.Color(1, 0, 0);
            device.LedDevice.WriteLeds(colors, 0);
            device.OnPreUpdate();
            device.OnPreUpdate();
            var writes = java.Writes(banner);
            Check(writes.Count > 0 && writes[writes.Count - 1].Length == 64 && writes[writes.Count - 1][0] == 0x10
                && writes[writes.Count - 1][1] == 0x41 && writes[writes.Count - 1][2] == 0xFC,
                $"{mode}: the banner report is written through the joystick");
        }
    }

    /// <summary>
    /// A named onii-mai controller whose keyboard interface IF1 is missing falls back to the IO4 buttons in Key1 and
    /// Key2; an unnamed 0CA3:0021 device with the same remaining layout stays unsupported.
    /// </summary>
    static void Rosen_MissingKeyboardFallsBackToIo4()
    {
        var interfaces = UsbFixtures.OniimaiInterfaces(true).FindAll(i => i.Id != 1);
        var named = new AndroidUsbDeviceDescriptor(1, "/dev/o", 0x0CA3, 0x0021, "SEGA", "onii-mai controller", true,
            false, interfaces);
        foreach (var mode in new[] { AndroidUsbInputMode.Io4, AndroidUsbInputMode.Key1, AndroidUsbInputMode.Key2 })
        {
            var binding = Bind(named, mode);
            var plan = binding.CreateOpenPlan();
            Check(binding.Io4!.Id == 0 && binding.Keyboard is null && plan.KeyboardInterface == -1
                && plan.FindChannel(RosenAndroidUsbBinding.Io4Slot)!.IsRequiredInput,
                $"{mode}: the named controller without IF1 takes its buttons from the IO4 board");
        }

        var generic = new List<AndroidUsbInterfaceDescriptor>
        {
            UsbFixtures.Hid(0, MaiPicoFixtures.Io4Name, null, UsbFixtures.In(3), UsbFixtures.Out(3)),
            UsbFixtures.Cdc(3, "Touch", 4),
            UsbFixtures.Data(4),
            UsbFixtures.Cdc(5, "LED", 6),
            UsbFixtures.Data(6),
        };
        var unidentified = new AndroidUsbDeviceDescriptor(1, "/dev/g", 0x0CA3, 0x0021, "SEGA", "I/O BOARD", true, false,
            generic);
        foreach (var mode in new[] { AndroidUsbInputMode.Io4, AndroidUsbInputMode.Key1, AndroidUsbInputMode.Key2 })
        {
            Check(AndroidUsbProfileRegistry.Shared.Match(unidentified, new AndroidUsbControllerPreferences(null, mode)).Kind
                == AndroidUsbMatchKind.Unsupported, $"{mode}: an unidentified 0CA3:0021 board stays unsupported");
        }
    }

    /// <summary>onii-mai in every input mode keeps its IO4-mode plan and gains the keyboard modes.</summary>
    static void Rosen_OniimaiInputModes()
    {
        var device = UsbFixtures.Oniimai("/dev/o", true, true);
        var io4 = Bind(device, AndroidUsbInputMode.Io4);
        var io4Plan = io4.CreateOpenPlan();
        Check(io4.Io4!.Id == 0 && io4.Keyboard is null && io4Plan.KeyboardInterface == -1 && io4Plan.Channels.Count == 3
            && io4Plan.FindChannel(RosenAndroidUsbBinding.Io4Slot)!.IsRequiredInput,
            "IO4 mode keeps the onii-mai plan: touch, required IO4 and LED, keyboard unclaimed");
        var key1 = Bind(device, AndroidUsbInputMode.Key1);
        Check(key1.Keyboard!.Id == 1 && SameRoutes(key1.KeyRoutes, false)
            && !key1.CreateOpenPlan().FindChannel(RosenAndroidUsbBinding.Io4Slot)!.IsRequiredInput,
            "Key1 routes the onii-mai keyboard with the first-player map");
        var key2 = Bind(device, AndroidUsbInputMode.Key2);
        Check(key2.Keyboard!.Id == 1 && SameRoutes(key2.KeyRoutes, true), "Key2 routes the second-player map");
    }

    /// <summary>Interface roles come from the words of their names; consoles, card readers and NFC are never opened.</summary>
    static void Rosen_RolesFromWords()
    {
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(4, "Mai Pico Touch Port", 5)) == RosenAndroidUsbProfile.Role.Touch,
            "mai_pico touch port");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(6, "Mai Pico LED Port", 7)) == RosenAndroidUsbProfile.Role.Led,
            "mai_pico LED port");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(2, "Mai Pico Command Line Port", 3)) == RosenAndroidUsbProfile.Role.None,
            "the command line port is never opened");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(8, "Mai Pico AIME Port", 9)) == RosenAndroidUsbProfile.Role.None,
            "the AIME card reader port is never opened");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Hid(1, "Mai Pico NKRO", null)) == RosenAndroidUsbProfile.Role.Keyboard,
            "mai_pico NKRO keyboard");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Hid(0, "Mai Pico Joystick", null)) == RosenAndroidUsbProfile.Role.Joystick,
            "mai_pico joystick without IO4");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Hid(0, MaiPicoFixtures.Io4Name, null)) == RosenAndroidUsbProfile.Role.Io4,
            "the SEGA IO4 identity");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(1, "Vendor Touch LED", 2)) == RosenAndroidUsbProfile.Role.None,
            "a name with both touch and LED is no role");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(1, "Vendor Touch Config", 2)) == RosenAndroidUsbProfile.Role.None,
            "a configuration port is never opened");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Hid(1, "Vendor Card Reader Keyboard", null)) == RosenAndroidUsbProfile.Role.None,
            "a card reader keyboard is never routed");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Hid(1, "Vendor Touch", null)) == RosenAndroidUsbProfile.Role.None,
            "a HID interface is never the serial touch stream");
        Check(RosenAndroidUsbProfile.RoleOf(UsbFixtures.Cdc(1, "touchscreen", 2)) == RosenAndroidUsbProfile.Role.None,
            "roles need whole words");
    }

    /// <summary>mai_pico layouts that cannot be assigned, or are not Rosen controllers, never open.</summary>
    static void Rosen_MaiPicoRejectionsAndPermission()
    {
        var registry = AndroidUsbProfileRegistry.Shared;
        var noTouch = MaiPicoFixtures.Interfaces(true, true);
        noTouch[4] = UsbFixtures.Cdc(4, "Mai Pico Spare Port", 5);
        Check(registry.Match(MaiPicoFixtures.Device("/dev/mp", true, noTouch)).Kind == AndroidUsbMatchKind.Unsupported,
            "without the touch port the device is unsupported");
        var twoLeds = MaiPicoFixtures.Interfaces(true, true);
        twoLeds[8] = UsbFixtures.Cdc(8, "Mai Pico LED Port 2", 9);
        Check(registry.Match(MaiPicoFixtures.Device("/dev/mp", true, twoLeds)).Kind == AndroidUsbMatchKind.Ambiguous,
            "two LED ports are ambiguous");
        var noKeyboard = MaiPicoFixtures.Interfaces(true, true);
        noKeyboard[1] = UsbFixtures.Hid(1, "Mai Pico Gamepad", null, UsbFixtures.In(3));
        Check(registry.Match(MaiPicoFixtures.Device("/dev/mp", true, noKeyboard)).Kind == AndroidUsbMatchKind.Unsupported,
            "the SEGA pair needs IF1 to be the controller keyboard");
        var aimeFirst = MaiPicoFixtures.Interfaces(true, true);
        aimeFirst[0] = UsbFixtures.Hid(0, "Mai Pico AIME", null, UsbFixtures.In(3));
        Check(registry.Match(MaiPicoFixtures.Device("/dev/mp", true, aimeFirst)).Kind == AndroidUsbMatchKind.Unsupported,
            "the SEGA pair needs IF0 to be the IO4 board or its joystick");
        var unnamed = new AndroidUsbDeviceDescriptor(1, "/dev/mp", 0x0CA3, 0x0021, null, null, false, false,
            MaiPicoFixtures.Interfaces(true, false));
        Check(registry.IsCandidate(unnamed) && registry.Match(unnamed).Kind == AndroidUsbMatchKind.AwaitingPermission,
            "mai_pico without strings awaits the permission");
        var cached = new AndroidUsbDeviceDescriptor(1, "/dev/mp", 0x0CA3, 0x0021, null, null, false, false,
            MaiPicoFixtures.Interfaces(true, true));
        Check(registry.Match(cached).Kind == AndroidUsbMatchKind.Match, "cached interface names identify mai_pico");
    }

    /// <summary>The key maps are the firmware's BUTTON_NKRO_MAP_P1 / _P2 and route through Android's key codes.</summary>
    static void Rosen_FirmwareKeyMaps()
    {
        Check(OniimaiFixtures.Same(RosenProtocol.Key1Usages.ToArray(),
            Encoding.ASCII.GetBytes("\x1a\x08\x07\x06\x1b\x1d\x04\x14\x20\x3a\x3b\x3c")), "BUTTON_NKRO_MAP_P1");
        Check(OniimaiFixtures.Same(RosenProtocol.Key2Usages.ToArray(),
            Encoding.ASCII.GetBytes("\x60\x61\x5e\x5b\x5a\x59\x5c\x5f\x55\x3a\x3b\x3c")), "BUTTON_NKRO_MAP_P2");
        int[] usages = { 0x1A, 0x08, 0x07, 0x06, 0x1B, 0x1D, 0x04, 0x14, 0x20, 0x3A, 0x3B, 0x3C, 0x60, 0x61, 0x5E, 0x5B, 0x5A,
            0x59, 0x5C, 0x5F, 0x55, 0x62, 0x27, 0x1E, 0x45, 0x00, 0x2C, 0x63 };
        int[] codes = { 51, 33, 32, 31, 52, 54, 29, 45, 10, 131, 132, 133, 152, 153, 150, 147, 146, 145, 148, 151, 155, 144,
            7, 8, 142, -1, -1, -1 };
        for (var i = 0; i < usages.Length; i++)
        {
            Check(RosenProtocol.AndroidKeyCodeOfUsage(usages[i]) == codes[i], $"usage 0x{usages[i]:X2} is key code {codes[i]}");
        }
        Check(SameRoutes(RosenAndroidUsbProfile.CreateKeyRoutes(false), false)
            && SameRoutes(RosenAndroidUsbProfile.CreateKeyRoutes(true), true), "both maps route their buttons");
        Check(!HasKey(RosenAndroidUsbProfile.CreateKeyRoutes(false), 133)
            && !HasKey(RosenAndroidUsbProfile.CreateKeyRoutes(true), 133), "the coin key F3 is never routed");
    }

    /// <summary>IO4 reports built like the firmware's native_to_io4 decode every button, Test, Service and Select.</summary>
    static void Rosen_Io4FirmwareButtons()
    {
        var expected = new[]
        {
            1, 2, 4, 8, 16, 32, 64, 128, 1 << RosenProtocol.Io4TestBit, 1 << RosenProtocol.Io4ServiceBit,
            1 << RosenProtocol.Io4P1Bit,
        };
        Check(RosenProtocol.TryDecodeIo4(MaiPicoFixtures.Io4Report(0), 0, out var idle) && idle == 0, "idle report");
        for (var native = 0; native < expected.Length; native++)
        {
            Check(RosenProtocol.TryDecodeIo4(MaiPicoFixtures.Io4Report(1 << native), 0, out var buttons)
                && buttons == expected[native], $"firmware button {native}");
        }
        Check(RosenProtocol.TryDecodeIo4(MaiPicoFixtures.Io4Report(0x7FF), 0, out var all) && all == 0x7FF,
            "every button at once");
        Check(RosenProtocol.TryDecodeIo4(MaiPicoFixtures.Io4Report(0x7FF), 1, out var bank1)
            && bank1 == 1 << RosenProtocol.Io4P1Bit, "the idle player-two bank reads only P1, which is bank independent");
        Check(RosenProtocol.TryDecodeIo4(MaiPicoFixtures.Io4Report(1 << 11), 0, out var coin) && coin == 0,
            "the coin button is not a game button");

        var rig = new DriverRig(new RosenAndroidUsbDriver(true, false));
        rig.OpenChannels((RosenAndroidUsbBinding.TouchSlot, 1), (RosenAndroidUsbBinding.Io4Slot, 2));
        rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 1, 0, OniimaiFixtures.TouchFrame(0))
            .Add(AndroidUsbRecordKind.HidReport, 1, 2, 1, 0, MaiPicoFixtures.Io4Report(0)), DriverRig.Binding, 0);
        rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 2, 10,
            MaiPicoFixtures.Io4Report((1 << 8) | (1 << 9) | (1 << 10) | 1)), DriverRig.Binding, 10);
        Check(rig.Input.ButtonStates[0] && rig.Input.ButtonStates[TestSlot] && rig.Input.ButtonStates[ServiceSlot]
            && rig.Input.ButtonStates[P1Slot], "the driver publishes A1, Test, Service and P1");
    }

    /// <summary>While the keyboard supplies the buttons, IO4 reports never press and only carry the banner light.</summary>
    static void Rosen_KeyModeIgnoresIo4Input()
    {
        var driver = new RosenAndroidUsbDriver(true, true);
        var rig = new DriverRig(driver);
        rig.OpenChannels((RosenAndroidUsbBinding.TouchSlot, 1), (RosenAndroidUsbBinding.Io4Slot, 2));
        rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 1, 0, OniimaiFixtures.TouchFrame(0))
            .Add(AndroidUsbRecordKind.HidReport, 1, 2, 1, 0, MaiPicoFixtures.Io4Report(0x7FF)), DriverRig.Binding, 0);
        Check(!rig.Input.ButtonStates[0] && !rig.Input.ButtonStates[TestSlot] && driver.IsButtonConnected,
            "IO4 presses are ignored and the keyboard is the button source");
        rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.HidReport, 1, 2, 2, 5, new byte[] { 1, 2, 3 }),
            DriverRig.Binding, 5);
        Check(!driver.TryTakeChannelFailure(out _, out _), "a malformed IO4 report is no failure while unused");
        rig.Apply(DriverRig.Open(), w => w.Add(AndroidUsbRecordKind.KeyEvent, 255, 0, 3, 8, new byte[] { 2, 1 })
            .Add(AndroidUsbRecordKind.KeyEvent, 255, 0, 4, 8, new byte[] { TestSlot, 1 }), DriverRig.Binding, 8);
        Check(rig.Input.ButtonStates[2] && rig.Input.ButtonStates[TestSlot], "owned keys press A3 and Test");

        var sink = new RecordingSink();
        driver.SetLighting(new[]
        {
            new UnityEngine.Color(1, 0, 0), new UnityEngine.Color(1, 0, 0), new UnityEngine.Color(1, 0, 0),
            new UnityEngine.Color(1, 0, 0), new UnityEngine.Color(1, 0, 0), new UnityEngine.Color(1, 0, 0),
            new UnityEngine.Color(1, 0, 0), new UnityEngine.Color(1, 0, 0),
        }, 255, 8);
        driver.FlushOutput(8, sink);
        Check(sink.Slots.Count == 1 && sink.Slots[0] == RosenAndroidUsbBinding.Io4Slot && sink.Handles[0] == 2
            && sink.Payloads[0][0] == 0x10 && sink.Payloads[0][4] == 255, "the banner follows the lighting in a key mode");
    }

    /// <summary>Touch frames packed like the firmware's send_touch decode all 34 sensors A1 to E8.</summary>
    static void Rosen_MaiPicoTouchPacking()
    {
        var maps = new List<long> { 0, RosenProtocol.TouchSensorMask, 0x2AAAAAAAAL, 0x155555555L, (1L << 16) | (1L << 17) };
        for (var sensor = 0; sensor < RosenProtocol.TouchSensorCount; sensor++)
        {
            maps.Add(1L << sensor);
        }
        var random = new Random(34);
        for (var i = 0; i < 64; i++)
        {
            maps.Add(((long)random.Next() << 31 | (uint)random.Next()) & RosenProtocol.TouchSensorMask);
        }
        foreach (var map in maps)
        {
            var parser = new RosenTouchStreamParser();
            ReadOnlySpan<byte> frame = MaiPicoFixtures.TouchReport(map);
            Check(frame.Length == 9 && parser.TryRead(ref frame, out var sensors) && sensors == map,
                $"firmware touch frame {map:X9}");
        }
    }

    /// <summary>LED commands and replies interoperate with the firmware's assemble_cmd and led_write byte for byte.</summary>
    static void Rosen_MaiPicoLedFraming()
    {
        int[] commands = { 0x31, 0x3C, 0x39, 0x10, 0x7D };
        foreach (var command in commands)
        {
            var reply = MaiPicoFixtures.LedReply(RosenProtocol.LedNode, command, Array.Empty<byte>());
            Check(OniimaiFixtures.Same(reply, RosenProtocol.EncodeLedReply(RosenProtocol.LedNode, command,
                RosenProtocol.LedStatusOk, RosenProtocol.LedReportOk, ReadOnlySpan<byte>.Empty)),
                $"the firmware ACK of 0x{command:X2} is the expected reply");
        }
        var info = MaiPicoFixtures.LedReply(RosenProtocol.LedNode, RosenProtocol.LedBoardInfoCommand,
            new byte[] { 0x31, 0x35, 0x30, 0x37, 0x30, 0x2D, 0x30, 0x34, 0xFF, 0x90 });
        var parser = new RosenLedReplyParser();
        ReadOnlySpan<byte> chunk = info;
        Check(parser.TryRead(ref chunk, out var parsed) && parsed.IsSuccess && parsed.Source == RosenProtocol.LedNode
            && parsed.Command == RosenProtocol.LedBoardInfoCommand && RosenProtocol.IsLedBoardIdentity(parser.Payload),
            "the firmware board information identifies a 15070-04 board");

        foreach (var step in RosenProtocol.CreateTerminalBlackout(RosenProtocol.LedNode, RosenProtocol.LedBase, true))
        {
            Check(MaiPicoFixtures.TryAssemble(step.Packet, out var cmd, out _) && cmd == step.Command,
                $"the firmware accepts blackout command 0x{step.Command:X2}");
        }
        Span<byte> color = stackalloc byte[RosenProtocol.LedColorPayloadLength];
        RosenProtocol.EncodeLedColor(7, 0xE0D0CF, color);
        var escaped = RosenProtocol.EncodeLedCommand(RosenProtocol.LedNode, RosenProtocol.LedSetColorCommand, color);
        Check(MaiPicoFixtures.TryAssemble(escaped, out var colorCommand, out var payload) && colorCommand == 0x31
            && payload.Length == 4 && payload[0] == 7 && payload[1] == 0xE0 && payload[2] == 0xD0 && payload[3] == 0xCF,
            "escaped sync and escape bytes reach the firmware unchanged");
    }

    /// <summary>The ceiling report is the firmware's 64-byte banner output report: ID 16, 0x41, LED 0xFC, r1 g1 b1.</summary>
    static void Rosen_BannerReportMatchesFirmware()
    {
        var report = new byte[RosenProtocol.CeilingReportLength];
        RosenProtocol.EncodeCeilingReport(0x123456, report);
        Check(report.Length == 1 + 63 && report[0] == 16 && report[1] == 0x41 && report[2] == 0xFC,
            "report ID 16, RGB light command, banner LED");
        Check(report[4] == 0x12 && report[6] == 0x34 && report[8] == 0x56, "the firmware reads r1, g1 and b1");
        Check(report[5] == 0x12 && report[7] == 0x34 && report[9] == 0x56, "r2, g2 and b2 carry the same color");
    }

    /// <summary>Preferences exclude every other profile; the Dao plan ignores the input mode.</summary>
    static void Rosen_PreferencesFilterProfiles()
    {
        var registry = AndroidUsbProfileRegistry.Shared;
        var rosen = MaiPicoFixtures.Device("/dev/mp", true, true);
        var dao = UsbFixtures.Maimoller("/dev/m", true, UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true),
            UsbFixtures.In(3), UsbFixtures.Out(3)));
        var onlyRosen = new AndroidUsbControllerPreferences("rosen", AndroidUsbInputMode.Io4);
        var onlyDao = new AndroidUsbControllerPreferences("dao", AndroidUsbInputMode.Io4);
        Check(registry.Match(rosen, onlyRosen).Kind == AndroidUsbMatchKind.Match
            && registry.Match(rosen, onlyDao).Kind == AndroidUsbMatchKind.Unsupported, "Dao excludes a Rosen controller");
        Check(registry.Match(dao, onlyDao).Kind == AndroidUsbMatchKind.Match
            && registry.Match(dao, onlyRosen).Kind == AndroidUsbMatchKind.Unsupported, "Rosen excludes a Dao controller");
        Check(registry.Match(rosen).Binding!.ProfileId == "rosen" && registry.Match(dao).Binding!.ProfileId == "dao",
            "automatic recognition accepts both");
        var selection = registry.Select(new[] { rosen }, 0, 0, onlyDao);
        Check(selection.Action == AndroidUsbSelectionAction.Unsupported
            && selection.Status == AndroidUsbSelectionStatus.UnsupportedDevice, "an excluded controller is reported");
        var plans = new HashSet<string>();
        foreach (var mode in new[] { AndroidUsbInputMode.Io4, AndroidUsbInputMode.Key1, AndroidUsbInputMode.Key2 })
        {
            plans.Add(registry.Match(dao, new AndroidUsbControllerPreferences(null, mode)).Binding!.CreateOpenPlan().ToJson());
        }
        Check(plans.Count == 1, "the Dao plan is the same in every input mode");
        Check(AndroidUsbControllerPreferences.Default.Equals(new AndroidUsbControllerPreferences(null, AndroidUsbInputMode.Io4))
            && !onlyDao.Equals(onlyRosen) && onlyDao.GetHashCode() == new AndroidUsbControllerPreferences("dao",
                AndroidUsbInputMode.Io4).GetHashCode(), "preferences compare by value");
    }

    /// <summary>The settings map to the generic preferred profile identifier and input mode.</summary>
    static void Rosen_SettingMapping()
    {
        Check(GameDeviceManager.ToPreferredProfileId(AndroidUsbControllerProfileOption.Auto) is null
            && GameDeviceManager.ToPreferredProfileId(AndroidUsbControllerProfileOption.Rosen) == "rosen"
            && GameDeviceManager.ToPreferredProfileId(AndroidUsbControllerProfileOption.Dao) == "dao"
            && GameDeviceManager.ToPreferredProfileId((AndroidUsbControllerProfileOption)7) is null,
            "Auto, Rosen and Dao select no, the Rosen and the Dao profile");
        Check(GameDeviceManager.ToInputMode(AndroidUsbInputModeOption.IO4) == AndroidUsbInputMode.Io4
            && GameDeviceManager.ToInputMode(AndroidUsbInputModeOption.Key1) == AndroidUsbInputMode.Key1
            && GameDeviceManager.ToInputMode(AndroidUsbInputModeOption.Key2) == AndroidUsbInputMode.Key2
            && GameDeviceManager.ToInputMode((AndroidUsbInputModeOption)9) == AndroidUsbInputMode.Io4,
            "IO4, Key1 and Key2 select the matching input mode");
    }

    /// <summary>Switching IO4, Key1 and Key2 live reopens the bound controller with each new plan and re-arms neutrally.</summary>
    static void Live_InputModeReopensTheBoundController()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var (attachment, _, _) = BindRosen(java, device, MaiPicoFixtures.Device("/dev/mp", true, true));
        var selections = java.Selections.Count;
        device.OnPreUpdate();
        Check(java.Selections.Count == selections, "nothing reopens without a change");
        device.Configure(null, AndroidUsbInputMode.Io4);
        device.OnPreUpdate();
        Check(java.Selections.Count == selections, "unchanged choices do nothing");

        device.Configure(null, AndroidUsbInputMode.Key1);
        device.OnPreUpdate();
        var key1 = Last(java);
        Check(java.Selections.Count == selections + 1 && key1.Action == (int)AndroidUsbSelectionAction.Open
            && key1.Attachment == attachment && Keys(key1.Json) == 12, "Key1 reopens the bound attachment with its keys");
        device.OnPreUpdate();
        Check(java.Selections.Count == selections + 1, "the reopen is requested once");

        var touch = java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        var banner = java.Open(RosenAndroidUsbBinding.Io4Slot);
        java.Key(0, true);
        device.OnPreUpdate();
        Check(device.Driver is not null && !device.Input.ButtonStates[0], "the new binding waits for neutral input");
        java.Key(0, false);
        java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
        device.OnPreUpdate();
        java.Key(0, true);
        java.Hid(1, banner, MaiPicoFixtures.Io4Report(2));
        device.OnPreUpdate();
        Check(device.Input.ButtonStates[0] && !device.Input.ButtonStates[1], "Key1 presses come from the keyboard only");

        device.Configure(null, AndroidUsbInputMode.Key2);
        device.OnPreUpdate();
        var key2 = Last(java);
        Check(key2.Action == (int)AndroidUsbSelectionAction.Open && key2.Attachment == attachment && Keys(key2.Json) == 11
            && key2.Json.Contains("\"keyCode\":152"), "Key2 reopens with the keypad map");
        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        device.OnPreUpdate();

        device.Configure(null, AndroidUsbInputMode.Io4);
        device.OnPreUpdate();
        var back = Last(java);
        Check(back.Action == (int)AndroidUsbSelectionAction.Open && back.Attachment == attachment && Keys(back.Json) == 0,
            "IO4 reopens without key routes");
    }

    /// <summary>Choosing another controller type releases the bound controller; choosing Auto selects it again.</summary>
    static void Live_ControllerTypeReleasesAndReselects()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var descriptor = MaiPicoFixtures.Device("/dev/mp", true, true);
        var (attachment, _, _) = BindRosen(java, device, descriptor);
        var selections = java.Selections.Count;

        device.Configure("rosen", AndroidUsbInputMode.Io4);
        device.OnPreUpdate();
        Check(java.Selections.Count == selections && device.Preferences.PreferredProfileId == "rosen",
            "choosing the bound type keeps the controller without reopening it");

        device.Configure("dao", AndroidUsbInputMode.Io4);
        device.OnPreUpdate();
        var release = Last(java);
        Check(release.Action == (int)AndroidUsbSelectionAction.Unsupported && release.Attachment == attachment
            && release.Json.Contains("\"status\":3"), "choosing Dao releases the bound Rosen controller");

        java.Unbind();
        java.Publish(FakeJavaUsb.WithAttachment(descriptor, attachment));
        device.OnPreUpdate();
        var unsupported = Last(java);
        Check(device.Driver is null && unsupported.Action == (int)AndroidUsbSelectionAction.Unsupported
            && unsupported.Attachment == 0, "the Rosen controller stays unsupported while Dao is chosen");

        device.Configure(null, AndroidUsbInputMode.Io4);
        device.OnPreUpdate();
        var reopened = Last(java);
        Check(reopened.Action == (int)AndroidUsbSelectionAction.Open && reopened.Attachment == attachment
            && reopened.Json.Contains("\"profile\":\"rosen\""), "Auto selects the Rosen controller again");
    }

    /// <summary>A Dao controller ignores the input mode and is released when Rosen is chosen.</summary>
    static void Live_DaoIgnoresInputMode()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var attachment = java.Attach(UsbFixtures.Maimoller("/dev/m", true, 0, UsbFixtures.Hid(0, null,
            UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3))));
        device.OnPreUpdate();
        Check(Last(java).Json.Contains("\"profile\":\"dao\""), "the Dao controller opens");
        java.Bind(attachment, DaoAndroidUsbBinding.HidSlot);
        device.OnPreUpdate();
        var selections = java.Selections.Count;
        device.Configure(null, AndroidUsbInputMode.Key2);
        device.OnPreUpdate();
        device.Configure("dao", AndroidUsbInputMode.Key1);
        device.OnPreUpdate();
        Check(java.Selections.Count == selections && device.Driver?.ProfileId == "dao",
            "the input mode and choosing Dao keep the Dao controller");
        device.Configure("rosen", AndroidUsbInputMode.Key1);
        device.OnPreUpdate();
        Check(Last(java).Action == (int)AndroidUsbSelectionAction.Unsupported && Last(java).Attachment == attachment,
            "choosing Rosen releases the Dao controller");
    }

    /// <summary>
    /// A choice changed while a controller opens waits for the binding of the plan in flight, which Java would
    /// otherwise bind under a generation attributed to the new plan, and then reopens it with the new plan.
    /// </summary>
    static void Live_ChoiceChangedWhileOpening()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        Check(Keys(Last(java).Json) == 0, "IO4 mode opens without key routes");
        device.Configure(null, AndroidUsbInputMode.Key1);
        device.OnPreUpdate();
        Check(java.Selections.Count == 1, "the new choice waits while Java has not bound the IO4 plan");
        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        device.OnPreUpdate();
        Check(device.Driver is not null && java.Selections.Count == 1, "the IO4 binding gets the IO4 driver");
        device.OnPreUpdate();
        Check(java.Selections.Count == 2 && Last(java).Attachment == attachment && Keys(Last(java).Json) == 12,
            "the IO4 binding is then reopened for Key1");
        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(device.Driver is not null && java.Selections.Count == 2, "the Key1 binding settles the choices");
    }

    /// <summary>
    /// A Key1 reopen that Java dropped, because the Activity was paused or a newer catalogue revision superseded it,
    /// is sent again with every fresh revision until its binding arrives; the IO4 binding keeps running meanwhile.
    /// </summary>
    static void Live_DroppedInputModeChangeIsRetried()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var descriptor = MaiPicoFixtures.Device("/dev/mp", true, true);
        var (attachment, _, _) = BindRosen(java, device, descriptor);
        var io4Binding = java.Binding;
        device.Configure(null, AndroidUsbInputMode.Key1);
        device.OnPreUpdate();
        var selections = java.Selections.Count;
        Check(Keys(Last(java).Json) == 12, "Key1 reopens the bound attachment");
        for (var i = 1; i <= 3; i++)
        {
            // Java dropped the reopen and enumerated again, as it does after a resume: IO4 stays bound.
            java.Publish(FakeJavaUsb.WithAttachment(descriptor, attachment));
            device.OnPreUpdate();
            Check(java.Selections.Count == selections + i && Last(java).Revision == java.Revision
                && Last(java).Action == (int)AndroidUsbSelectionAction.Open && Last(java).Attachment == attachment
                && Keys(Last(java).Json) == 12, $"fresh revision {i} sends the dropped Key1 plan again");
            device.OnPreUpdate();
            Check(java.Selections.Count == selections + i && device.BindingGeneration == io4Binding,
                $"revision {i} sends it once while the IO4 binding keeps running");
        }

        var touch = java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        var banner = java.Open(RosenAndroidUsbBinding.Io4Slot);
        java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(1, banner, MaiPicoFixtures.Io4Report(0));
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(device.BindingGeneration == java.Binding && java.Selections.Count == selections + 3,
            "the Key1 binding settles the choices");
        java.Hid(1, banner, MaiPicoFixtures.Io4Report(1));
        device.OnPreUpdate();
        Check(!device.Input.ButtonStates[0], "IO4 no longer presses A1 once Key1 is bound");
        java.Key(0, true);
        device.OnPreUpdate();
        Check(device.Input.ButtonStates[0], "the Key1 keyboard presses A1");
    }

    /// <summary>
    /// Rapid IO4, Key1 and Key2 changes: the binding Java opens for Key1 is never recorded as Key2, and Key2 then
    /// reopens it.
    /// </summary>
    static void Live_RapidInputModeChangesFollowTheirBindings()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var (attachment, _, _) = BindRosen(java, device, MaiPicoFixtures.Device("/dev/mp", true, true));
        device.Configure(null, AndroidUsbInputMode.Key1);
        device.OnPreUpdate();
        var selections = java.Selections.Count;
        Check(Keys(Last(java).Json) == 12, "Key1 reopens the bound attachment");
        device.Configure(null, AndroidUsbInputMode.Key2);
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(java.Selections.Count == selections, "Key2 waits while Java has not bound the Key1 plan");

        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        device.OnPreUpdate();
        Check(device.Driver is not null && device.BindingGeneration == java.Binding,
            "the binding Java opened for Key1 gets a driver");
        device.OnPreUpdate();
        Check(java.Selections.Count == selections + 1 && Last(java).Action == (int)AndroidUsbSelectionAction.Open
            && Last(java).Attachment == attachment && Keys(Last(java).Json) == 11
            && Last(java).Json.Contains("\"keyCode\":152"),
            "the Key1 binding is not recorded as Key2: Key2 reopens it with the keypad map");
        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(java.Selections.Count == selections + 1 && device.BindingGeneration == java.Binding,
            "the Key2 binding settles the choices");
    }

    /// <summary>
    /// Codex round 12 case: Java unbinds IO4 and reports generation zero before it publishes the Key1 binding. Key2
    /// chosen in that window waits for the Key1 plan in flight; the Key1 binding gets the Key1 driver under its own
    /// plan ID, never Key2's, and Key2 then reopens it and, after Java dropped Key2, is sent again with every fresh
    /// catalogue revision.
    /// </summary>
    static void Live_TransientUnbindKeepsTheKey1Binding()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var descriptor = MaiPicoFixtures.Device("/dev/mp", true, true);
        var (attachment, _, _) = BindRosen(java, device, descriptor);
        device.Configure(null, AndroidUsbInputMode.Key1);
        device.OnPreUpdate();
        var key1Plan = FakeJavaUsb.PlanIdOf(Last(java).Json);
        Check(Keys(Last(java).Json) == 12 && key1Plan > 0, "Key1 reopens the bound attachment under its plan ID");
        var selections = java.Selections.Count;

        // Java released IO4 and reports no binding until it publishes the Key1 generation.
        java.Unbind();
        device.Configure(null, AndroidUsbInputMode.Key2);
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(java.Selections.Count == selections && device.Driver is null,
            "Key2 waits for the Key1 plan in flight across the transient generation zero");

        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot, false, key1Plan);
        device.OnPreUpdate();
        var key1Binding = java.Binding;
        Check(device.Driver is not null && device.BindingGeneration == key1Binding
            && device.BoundPlanId == key1Plan, "the native Key1 binding gets the Key1 plan's driver, not Key2's");
        device.OnPreUpdate();
        var key2 = Last(java);
        Check(java.Selections.Count == selections + 1 && key2.Action == (int)AndroidUsbSelectionAction.Open
            && key2.Attachment == attachment && Keys(key2.Json) == 11 && key2.Json.Contains("\"keyCode\":152")
            && FakeJavaUsb.PlanIdOf(key2.Json) > key1Plan, "Key2 then reopens the Key1 binding");

        for (var i = 1; i <= 3; i++)
        {
            // Java dropped the Key2 request and enumerated again: Key1 stays bound.
            java.Publish(FakeJavaUsb.WithAttachment(descriptor, attachment));
            device.OnPreUpdate();
            Check(java.Selections.Count == selections + 1 + i && Last(java).Revision == java.Revision
                && Keys(Last(java).Json) == 11, $"fresh revision {i} sends the dropped Key2 plan again");
            Check(device.BindingGeneration == key1Binding && device.BoundPlanId == key1Plan,
                $"revision {i} keeps the Key1 driver of the Key1 binding");
        }

        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        device.OnPreUpdate();
        device.OnPreUpdate();
        var key2Plan = FakeJavaUsb.PlanIdOf(Last(java).Json);
        Check(device.BindingGeneration == java.Binding && device.BoundPlanId == key2Plan
            && java.Selections.Count == selections + 4, "the Key2 binding settles the choices");
    }

    /// <summary>
    /// Codex round 12 case: a fresh catalogue revision during the transient unbind gives up the Key1 plan and sends
    /// Key2, but Java applied Key1 after all and dropped Key2. The late Key1 binding gets the Key1 driver under its
    /// plan ID, never Key2's; Key2 waits while its revision is the latest and is sent again with the next one.
    /// </summary>
    static void Live_LateBindingKeepsItsOwnPlan()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var descriptor = MaiPicoFixtures.Device("/dev/mp", true, true);
        var (attachment, _, _) = BindRosen(java, device, descriptor);
        device.Configure(null, AndroidUsbInputMode.Key1);
        device.OnPreUpdate();
        var key1Plan = FakeJavaUsb.PlanIdOf(Last(java).Json);
        var selections = java.Selections.Count;

        java.Unbind();
        device.Configure(null, AndroidUsbInputMode.Key2);
        java.Publish(FakeJavaUsb.WithAttachment(descriptor, attachment));
        device.OnPreUpdate();
        var key2Plan = FakeJavaUsb.PlanIdOf(Last(java).Json);
        Check(java.Selections.Count == selections + 1 && Keys(Last(java).Json) == 11 && key2Plan > key1Plan,
            "the fresh revision gives the Key1 plan up and sends Key2");

        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot, false, key1Plan);
        device.OnPreUpdate();
        Check(device.Driver is not null && device.BindingGeneration == java.Binding
            && device.BoundPlanId == key1Plan, "the late Key1 binding gets the Key1 driver, not Key2's");
        device.OnPreUpdate();
        Check(java.Selections.Count == selections + 1, "Key2 waits while its revision is the latest");

        java.Publish(FakeJavaUsb.WithAttachment(descriptor, attachment));
        device.OnPreUpdate();
        Check(java.Selections.Count == selections + 2 && Keys(Last(java).Json) == 11
            && FakeJavaUsb.PlanIdOf(Last(java).Json) > key2Plan, "Java dropped Key2: it is sent again");
        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        device.OnPreUpdate();
        var resent = FakeJavaUsb.PlanIdOf(Last(java).Json);
        Check(device.BoundPlanId == resent, "the Key2 binding gets the Key2 driver");
    }

    /// <summary>
    /// A new device instance with Dao chosen inherits a Rosen binding at attachment 1 without a driver: it releases
    /// exactly that attachment, opens nothing else until Java released it, and then binds the Dao controller.
    /// </summary>
    static void Live_InheritedExcludedBindingIsReleased()
    {
        var java = new FakeJavaUsb();
        var rosen = FakeJavaUsb.WithAttachment(MaiPicoFixtures.Device("/dev/mp", true, true), 1);
        java.Publish(rosen);
        // An earlier device instance bound the Rosen controller; this one starts without its driver.
        java.Bind(1, RosenAndroidUsbBinding.TouchSlot);
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        device.Configure("dao", AndroidUsbInputMode.Io4);
        device.OnPreUpdate();
        var release = Last(java);
        Check(device.Driver is null && release.Action == (int)AndroidUsbSelectionAction.Unsupported
            && release.Attachment == 1 && release.Json.Contains("\"status\":3"),
            "the release targets the inherited attachment 1, not attachment 0");

        var dao = UsbFixtures.Maimoller("/dev/m", true, 2, UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true),
            UsbFixtures.In(3), UsbFixtures.Out(3)));
        java.Publish(rosen, dao);
        device.OnPreUpdate();
        device.OnPreUpdate();
        foreach (var selection in java.Selections)
        {
            Check(selection.Attachment == 1 && selection.Action == (int)AndroidUsbSelectionAction.Unsupported,
                "nothing else opens while the Rosen binding is held");
        }

        java.Unbind();
        java.Publish(rosen, dao);
        device.OnPreUpdate();
        Check(Last(java).Action == (int)AndroidUsbSelectionAction.Open && Last(java).Attachment == 2
            && Last(java).Json.Contains("\"profile\":\"dao\""), "the released device lets the Dao controller open");
        java.Bind(2, DaoAndroidUsbBinding.HidSlot);
        device.OnPreUpdate();
        Check(device.Driver?.ProfileId == "dao", "the Dao controller binds cleanly");
    }

    /// <summary>A choice changed after Java bound the previous plan reopens the binding with the new plan at once.</summary>
    static void Live_ChoiceChangedBeforeBinding()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        device.Configure(null, AndroidUsbInputMode.Key2);
        device.OnPreUpdate();
        Check(device.Driver is not null && java.Selections.Count == 1, "the binding of the IO4 plan gets its driver");
        device.OnPreUpdate();
        Check(java.Selections.Count == 2 && Last(java).Action == (int)AndroidUsbSelectionAction.Open
            && Last(java).Attachment == attachment && Keys(Last(java).Json) == 11, "the binding is reopened for Key2");
    }

    /// <summary>Matches a device under an input mode and returns its Rosen binding.</summary>
    /// <param name="device">The device.</param>
    /// <param name="mode">The input mode.</param>
    /// <returns>The binding.</returns>
    static RosenAndroidUsbBinding Bind(AndroidUsbDeviceDescriptor device, AndroidUsbInputMode mode)
    {
        var match = AndroidUsbProfileRegistry.Shared.Match(device, new AndroidUsbControllerPreferences(null, mode));
        Check(match.Kind == AndroidUsbMatchKind.Match, $"{device.DevicePath} matches in {mode}");
        return (RosenAndroidUsbBinding)match.Binding!;
    }

    /// <summary>Returns whether routes are exactly the firmware key map of a player.</summary>
    /// <param name="routes">The routes.</param>
    /// <param name="secondPlayer">Whether the second-player map is expected.</param>
    /// <returns>True for the exact key codes and slots in order.</returns>
    static bool SameRoutes(IReadOnlyList<AndroidUsbKeyRoute> routes, bool secondPlayer)
    {
        int[] codes = secondPlayer
            ? new[] { 152, 153, 150, 147, 146, 145, 148, 151, 155, 131, 132 }
            : new[] { 51, 33, 32, 31, 52, 54, 29, 45, 10, 131, 132, 155 };
        int[] slots = secondPlayer
            ? new[] { 0, 1, 2, 3, 4, 5, 6, 7, TestSlot, ServiceSlot, P1Slot }
            : new[] { 0, 1, 2, 3, 4, 5, 6, 7, TestSlot, ServiceSlot, P1Slot, P1Slot };
        if (routes.Count != codes.Length)
        {
            return false;
        }
        for (var i = 0; i < codes.Length; i++)
        {
            if (routes[i].KeyCode != codes[i] || routes[i].ButtonSlot != slots[i])
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Returns whether routes contain a key code.</summary>
    /// <param name="routes">The routes.</param>
    /// <param name="code">The Android key code.</param>
    /// <returns>True when routed.</returns>
    static bool HasKey(IReadOnlyList<AndroidUsbKeyRoute> routes, int code)
    {
        foreach (var route in routes)
        {
            if (route.KeyCode == code)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Attaches a Rosen controller, lets the device open it, binds touch and IO4 and arms its input.</summary>
    /// <param name="java">The simulated transport.</param>
    /// <param name="device">The device.</param>
    /// <param name="descriptor">The controller.</param>
    /// <returns>The attachment and the touch and IO4 handles.</returns>
    static (long Attachment, long Touch, long Io4) BindRosen(FakeJavaUsb java,
                                                                      AndroidUsbControllerDevice device,
                                                                      AndroidUsbDeviceDescriptor descriptor)
    {
        var attachment = java.Attach(descriptor);
        device.OnPreUpdate();
        Check(Last(java).Action == (int)AndroidUsbSelectionAction.Open && Last(java).Attachment == attachment
            && Last(java).Json.Contains("\"profile\":\"rosen\""), "the Rosen controller opens");
        var touch = java.Bind(attachment, RosenAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(RosenAndroidUsbBinding.Io4Slot);
        java.Stream(0, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(1, io4, MaiPicoFixtures.Io4Report(0));
        device.OnPreUpdate();
        Check(device.Driver?.ProfileId == "rosen" && device.IsTouchConnected && device.IsButtonConnected,
            "the Rosen controller is bound and armed");
        return (attachment, touch, io4);
    }

    /// <summary>Returns the latest selection.</summary>
    /// <param name="java">The simulated transport.</param>
    /// <returns>The selection.</returns>
    static FakeJavaUsb.Selection Last(FakeJavaUsb java)
    {
        return java.Selections[java.Selections.Count - 1];
    }

    /// <summary>Returns the number of routed keys of a plan.</summary>
    /// <param name="planJson">The plan JSON.</param>
    /// <returns>The key count, zero without a keyboard.</returns>
    static int Keys(string planJson)
    {
        var keyboard = AndroidUsbJson.Property(AndroidUsbJson.Parse(planJson), "keyboard");
        return keyboard is null ? 0 : AndroidUsbJson.Array(keyboard, "keys").Count;
    }

    /// <summary>The setting names, descriptions and option values of the Android USB controller settings.</summary>
    static readonly string[] s_androidSettingKeys =
    {
        "MAJSETTING_PROPERTY_AndroidUsbControllerEnabled",
        "MAJSETTING_PROPERTY_AndroidUsbControllerEnabled_DESC",
        "MAJSETTING_PROPERTY_AndroidUsbControllerProfile",
        "MAJSETTING_PROPERTY_AndroidUsbControllerProfile_DESC",
        "MAJSETTING_PROPERTY_AndroidUsbControllerProfile_OPTION_Auto",
        "MAJSETTING_PROPERTY_AndroidUsbControllerProfile_OPTION_Rosen",
        "MAJSETTING_PROPERTY_AndroidUsbControllerProfile_OPTION_Dao",
        "MAJSETTING_PROPERTY_AndroidUsbInputMode",
        "MAJSETTING_PROPERTY_AndroidUsbInputMode_DESC",
        "MAJSETTING_PROPERTY_AndroidUsbInputMode_OPTION_IO4",
        "MAJSETTING_PROPERTY_AndroidUsbInputMode_OPTION_Key1",
        "MAJSETTING_PROPERTY_AndroidUsbInputMode_OPTION_Key2",
        "MAJSETTING_PROPERTY_ExternalDisplayOutput",
        "MAJSETTING_PROPERTY_ExternalDisplayOutput_DESC",
        "MAJSETTING_PROPERTY_ExternalDisplayRotation",
        "MAJSETTING_PROPERTY_ExternalDisplayRotation_DESC",
        "MAJSETTING_PROPERTY_ExternalDisplayRotation_OPTION_Degrees90",
        "MAJSETTING_PROPERTY_ExternalDisplayRotation_OPTION_Degrees270",
    };

    /// <summary>Every bundled language and the template name every Android USB controller setting and option.</summary>
    static void RosenSettingTextsAreComplete()
    {
        var template = new HashSet<string>();
        foreach (var key in JsonDocument.Parse(File.ReadAllText(LangPath("template.tpl"))).RootElement.EnumerateArray())
        {
            template.Add(key.GetString()!);
        }
        foreach (var code in new[] { "en-US", "ja-JP", "zh-CN", "zh-TW" })
        {
            var translations = Translations(code);
            foreach (var key in s_androidSettingKeys)
            {
                Check(translations.TryGetValue(key, out var text) && text.Length > 0, $"{code} translates {key}");
                Check(template.Contains(key), $"the template lists {key}");
            }
        }
    }

    /// <summary>No Android USB controller setting text names a controller brand.</summary>
    static void RosenSettingTextsAreBrandFree()
    {
        foreach (var code in new[] { "en-US", "ja-JP", "zh-CN", "zh-TW" })
        {
            foreach (var pair in Translations(code))
            {
                var key = pair.Key;
                if (!key.StartsWith("MAJSETTING_PROPERTY_AndroidUsb", StringComparison.Ordinal)
                    && !key.StartsWith("MAJSETTING_PROPERTY_ExternalDisplay", StringComparison.Ordinal)
                    && !key.StartsWith("MAJSETTING_ANDROID_CONTROLLER", StringComparison.Ordinal))
                {
                    continue;
                }
                var text = pair.Value.ToLowerInvariant().Replace("-", string.Empty).Replace(" ", string.Empty)
                    .Replace("_", string.Empty);
                foreach (var brand in new[] { "oniimai", "maimoller", "maipico" })
                {
                    Check(!text.Contains(brand), $"{code} {key} names no controller brand ({brand})");
                }
            }
        }
    }

    /// <summary>
    /// No Android USB or external display setting description names a controller profile or brand: only the option
    /// labels name the profiles, so a description stays correct when profiles are added or renamed.
    /// </summary>
    static void RosenSettingDescriptionsAreGeneric()
    {
        var profiles = new[] { "rosen", "dao" };
        var brands = new[] { "oniimai", "maimoller", "maipico" };
        var descriptions = 0;
        foreach (var code in new[] { "en-US", "ja-JP", "zh-CN", "zh-TW" })
        {
            foreach (var pair in Translations(code))
            {
                var key = pair.Key;
                if (!key.EndsWith("_DESC", StringComparison.Ordinal)
                    || (!key.StartsWith("MAJSETTING_PROPERTY_AndroidUsb", StringComparison.Ordinal)
                        && !key.StartsWith("MAJSETTING_PROPERTY_ExternalDisplay", StringComparison.Ordinal)))
                {
                    continue;
                }
                descriptions++;
                var text = pair.Value.ToLowerInvariant();
                foreach (var profile in profiles)
                {
                    // A profile name only counts as a whole word, so ordinary words that contain it stay allowed.
                    Check(!Regex.IsMatch(text, $"(?<![a-z]){profile}(?![a-z])"), $"{code} {key} names no controller profile ({profile})");
                }
                // Separators are dropped so "mai_pico" or "Oni-imai" still match.
                var compact = Regex.Replace(text, "[-_ ]", string.Empty);
                foreach (var brand in brands)
                {
                    Check(!compact.Contains(brand, StringComparison.Ordinal), $"{code} {key} names no controller brand ({brand})");
                }
            }
        }
        Check(descriptions == 4 * 5, $"every locale describes the five Android setting descriptions ({descriptions})");
    }

    /// <summary>
    /// No source of the generic Android USB layer, the C# <c>Devices/AndroidUsb/</c> host or the Java
    /// <c>androidcontroller/</c> package, names a controller profile or brand: only the profiles in <c>Devices/Rosen/</c>
    /// and <c>Devices/Dao/</c> and the controller type setting name them.
    /// </summary>
    static void GenericAndroidUsbSourcesNameNoProfile()
    {
        var roots = new[]
        {
            ("Assets/Scripts/IO/Devices/AndroidUsb", "*.cs"),
            ("Assets/Plugins/Android/src/java/net/majdata/majdataplay/androidcontroller", "*.java"),
        };
        var brands = new[] { "oniimai", "maimoller", "maipico" };
        var sources = 0;
        foreach (var (root, pattern) in roots)
        {
            foreach (var path in Directory.EnumerateFiles(RepoPath(root), pattern, SearchOption.AllDirectories))
            {
                sources++;
                var name = Path.GetFileName(path);
                var text = File.ReadAllText(path);
                // Identifier parts such as RosenX or isDao, and whole words such as "dao" in a string.
                var camel = Regex.Match(text, "(?<![A-Z])(Rosen|Dao|General)(?![a-z])");
                Check(!camel.Success, $"{name} names no controller profile ({camel.Value})");
                var lower = text.ToLowerInvariant();
                var word = Regex.Match(lower, "(?<![a-z])(rosen|dao|general)(?![a-z])");
                Check(!word.Success, $"{name} names no controller profile ({word.Value})");
                var compact = Regex.Replace(lower, "[-_ ]", string.Empty);
                foreach (var brand in brands)
                {
                    Check(!compact.Contains(brand, StringComparison.Ordinal), $"{name} names no controller brand ({brand})");
                }
            }
        }
        Check(sources > 50, $"the generic Android USB sources are scanned ({sources})");
    }

    /// <summary>Reads the translations of a bundled language.</summary>
    /// <param name="code">The language code.</param>
    /// <returns>The translations by key.</returns>
    static Dictionary<string, string> Translations(string code)
    {
        var translations = new Dictionary<string, string>();
        var root = JsonDocument.Parse(File.ReadAllText(LangPath(code))).RootElement;
        foreach (var property in root.GetProperty("Translations").EnumerateObject())
        {
            translations[property.Name] = property.Value.GetString()!;
        }
        return translations;
    }

    /// <summary>Returns the path of a bundled language file.</summary>
    /// <param name="name">The file name without the extension.</param>
    /// <param name="source">The path of this source file, supplied by the compiler.</param>
    /// <returns>The full path.</returns>
    static string LangPath(string name, [CallerFilePath] string source = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "../../../../Assets/Resources/Langs", name + ".json"));
    }

    /// <summary>Returns the full path of a repository directory.</summary>
    /// <param name="relative">The path relative to the repository root.</param>
    /// <param name="source">The path of this source file, supplied by the compiler.</param>
    /// <returns>The full path.</returns>
    static string RepoPath(string relative, [CallerFilePath] string source = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "../../../..", relative));
    }
}

/// <summary>
/// Builds mai_pico fixtures from whowechina/mai_pico firmware/src: the <c>usb_descriptors.c</c> interface layout and
/// strings, the <c>hid.c</c> IO4 input report, the <c>io.c</c> touch frame and LED framing.
/// </summary>
internal static class MaiPicoFixtures
{
    /// <summary>The IO4 interface string of <c>joy_name_string</c>.</summary>
    internal const string Io4Name = "I/O CONTROL BD;15257;01;90;1831;6679A;00;GOUT=14_ADIN=8,E_ROTIN=4_COININ=2_SWIN=2,E_UQ1=41,6;";

    /// <summary>Returns the interfaces of the firmware's configuration descriptor.</summary>
    /// <param name="io4">Whether the IO4 mode is on; otherwise IF0 is named <c>Mai Pico Joystick</c>.</param>
    /// <param name="names">Whether the interface strings are known.</param>
    /// <returns>IF0 to IF9.</returns>
    internal static List<AndroidUsbInterfaceDescriptor> Interfaces(bool io4, bool names)
    {
        return new List<AndroidUsbInterfaceDescriptor>
        {
            UsbFixtures.Hid(0, names ? (io4 ? Io4Name : "Mai Pico Joystick") : null, null, UsbFixtures.In(3), UsbFixtures.Out(3)),
            UsbFixtures.Hid(1, names ? "Mai Pico NKRO" : null, null, UsbFixtures.In(3)),
            UsbFixtures.Cdc(2, names ? "Mai Pico Command Line Port" : null, 3),
            UsbFixtures.Data(3),
            UsbFixtures.Cdc(4, names ? "Mai Pico Touch Port" : null, 5),
            UsbFixtures.Data(5),
            UsbFixtures.Cdc(6, names ? "Mai Pico LED Port" : null, 7),
            UsbFixtures.Data(7),
            UsbFixtures.Cdc(8, names ? "Mai Pico AIME Port" : null, 9),
            UsbFixtures.Data(9),
        };
    }

    /// <summary>Returns the permitted mai_pico device: SEGA, <c>Mai Pico</c>, 0CA3:0021.</summary>
    /// <param name="path">The device path.</param>
    /// <param name="permitted">Whether the permission is granted.</param>
    /// <param name="io4">Whether the IO4 mode is on.</param>
    /// <returns>The device.</returns>
    internal static AndroidUsbDeviceDescriptor Device(string path, bool permitted, bool io4)
    {
        return Device(path, permitted, Interfaces(io4, true));
    }

    /// <summary>
    /// Returns the IF0 report layout of <c>usb_descriptors.h</c>: the numbered IO4 input report 1 and the 64-byte
    /// output report 0x10 that carries the banner light in every firmware mode.
    /// </summary>
    /// <returns>The report layout.</returns>
    internal static AndroidUsbHidReportLayout Io4Reports()
    {
        return new AndroidUsbHidReportLayout(true, new[] { new AndroidUsbHidReport(1, 63) },
            new[] { new AndroidUsbHidReport(0x10, 63) });
    }

    /// <summary>
    /// Returns the permitted mai_pico in a key mode, as Java reads it with the permission: IF0 is named
    /// <c>Mai Pico Joystick</c> and keeps its report layout.
    /// </summary>
    /// <param name="path">The device path.</param>
    /// <returns>The device.</returns>
    internal static AndroidUsbDeviceDescriptor KeyModeDeviceWithReports(string path)
    {
        var interfaces = Interfaces(false, true);
        interfaces[0] = UsbFixtures.Hid(0, "Mai Pico Joystick", Io4Reports(), UsbFixtures.In(3), UsbFixtures.Out(3));
        return Device(path, true, interfaces);
    }

    /// <summary>Returns a mai_pico device with the given interfaces.</summary>
    /// <param name="path">The device path.</param>
    /// <param name="permitted">Whether the permission is granted.</param>
    /// <param name="interfaces">The interfaces.</param>
    /// <returns>The device.</returns>
    internal static AndroidUsbDeviceDescriptor Device(string path, bool permitted, List<AndroidUsbInterfaceDescriptor> interfaces)
    {
        return new AndroidUsbDeviceDescriptor(1, path, 0x0CA3, 0x0021, "SEGA", "Mai Pico", permitted, false, interfaces);
    }

    /// <summary>Builds the IO4 input report of <c>gen_io4_report</c>: report ID 1 and the packed 63-byte payload.</summary>
    /// <param name="native">The native buttons: 8 ring buttons, Test, Service, Navigate and Coin in bits 0 to 11.</param>
    /// <returns>The 64-byte report.</returns>
    internal static byte[] Io4Report(int native)
    {
        var report = new byte[64];
        report[0] = 1;
        var first = NativeToIo4(native);
        var second = NativeToIo4(0);
        // adcs[8], spinners[4] and chutes[2] precede buttons[2], all little-endian 16-bit words.
        report[1 + 28] = (byte)first;
        report[1 + 29] = (byte)(first >> 8);
        report[1 + 30] = (byte)second;
        report[1 + 31] = (byte)(second >> 8);
        return report;
    }

    /// <summary>Builds the touch frame of <c>send_touch</c>.</summary>
    /// <param name="map">The 34 sensors.</param>
    /// <returns>The 9-byte frame.</returns>
    internal static byte[] TouchReport(long map)
    {
        var report = new byte[9];
        report[0] = (byte)'(';
        report[8] = (byte)')';
        for (var i = 0; i < 7; i++)
        {
            report[i + 1] = (byte)(map & 0x1f);
            map >>= 5;
        }
        return report;
    }

    /// <summary>Builds a reply like <c>led_write</c>: escaped body bytes, then the raw additive checksum.</summary>
    /// <param name="node">The addressed node of the command, the reply source.</param>
    /// <param name="command">The command.</param>
    /// <param name="payload">The reply payload.</param>
    /// <returns>The reply bytes.</returns>
    internal static byte[] LedReply(int node, int command, byte[] payload)
    {
        var raw = new List<byte> { 1, (byte)node, (byte)(payload.Length + 3), 1, (byte)command, 1 };
        raw.AddRange(payload);
        var bytes = new List<byte> { 0xE0 };
        var checksum = 0;
        foreach (var value in raw)
        {
            checksum = (checksum + value) & 255;
            if (value == 0xE0 || value == 0xD0)
            {
                bytes.Add(0xD0);
                bytes.Add((byte)(value - 1));
            }
            else
            {
                bytes.Add(value);
            }
        }
        bytes.Add((byte)checksum);
        return bytes.ToArray();
    }

    /// <summary>Feeds a command to an emulation of <c>assemble_cmd</c>, which runs <c>led_cmd</c> on a valid frame.</summary>
    /// <param name="packet">The encoded command.</param>
    /// <param name="command">Receives the command the firmware runs.</param>
    /// <param name="payload">Receives the unescaped payload.</param>
    /// <returns>True when the firmware runs the command.</returns>
    internal static bool TryAssemble(byte[] packet, out int command, out byte[] payload)
    {
        command = -1;
        payload = Array.Empty<byte>();
        var buffer = new List<byte>();
        var inCommand = false;
        var escape = false;
        var checksum = 0;
        foreach (var input in packet)
        {
            var c = (int)input;
            if (c == 0xE0)
            {
                buffer.Clear();
                inCommand = true;
                escape = false;
                checksum = 0;
                continue;
            }
            if (!inCommand)
            {
                continue;
            }
            if (c == 0xD0)
            {
                escape = true;
                continue;
            }
            if (escape)
            {
                escape = false;
                c = (c + 1) & 255;
            }
            if (buffer.Count >= 3 && buffer.Count == buffer[2] + 3 && checksum == c)
            {
                command = buffer[3];
                payload = buffer.GetRange(4, buffer.Count - 4).ToArray();
                return true;
            }
            buffer.Add((byte)c);
            checksum = (checksum + c) & 255;
        }
        return false;
    }

    /// <summary>Converts native buttons like <c>native_to_io4</c>: ring buttons active low, the rest active high.</summary>
    /// <param name="native">The native buttons.</param>
    /// <returns>The IO4 button word.</returns>
    private static int NativeToIo4(int native)
    {
        int[] targets = { 2, 3, 0, 15, 14, 13, 12, 11, 9, 6, 1 };
        var word = 0;
        for (var i = 0; i < 8; i++)
        {
            word |= (native & (1 << i)) != 0 ? 0 : 1 << targets[i];
        }
        for (var i = 8; i < 11; i++)
        {
            word |= (native & (1 << i)) != 0 ? 1 << targets[i] : 0;
        }
        return word;
    }
}
