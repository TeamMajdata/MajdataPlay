#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using UnityEngine;

[assembly: AndroidUsbProfile(typeof(GeneralAndroidUsbProfileFactory), GeneralAndroidUsbProfile.Priority)]

namespace MajdataPlay.IO
{
    /// <summary>Creates the <see cref="GeneralAndroidUsbProfile"/>; named by its assembly registration.</summary>
#if UNITY_5_3_OR_NEWER
    [UnityEngine.Scripting.Preserve]
#endif
    internal sealed class GeneralAndroidUsbProfileFactory : IAndroidUsbControllerProfileFactory
    {
        /// <summary>Creates the factory.</summary>
#if UNITY_5_3_OR_NEWER
        [UnityEngine.Scripting.Preserve]
#endif
        public GeneralAndroidUsbProfileFactory()
        {
        }

        /// <summary>Creates the profile.</summary>
        /// <returns>A new <see cref="GeneralAndroidUsbProfile"/>.</returns>
        public IAndroidUsbControllerProfile Create()
        {
            return new GeneralAndroidUsbProfile();
        }
    }

    /// <summary>
    /// General controllers: composite devices that speak the SEGA cabinet protocols, such as onii-mai and mai_pico. A
    /// named CDC interface carries the serial touch stream (<c>onii-mai Touch</c>, <c>Mai Pico Touch Port</c>), an
    /// optional one the Mai2LED / BD15070-04 lighting board (<c>onii-mai LED</c>, <c>Mai Pico LED Port</c>), IF0 is a
    /// SEGA IO4 board (<c>I/O CONTROL BD;15257;...</c>), or a plain joystick while the firmware's IO4 mode is off, and
    /// IF1 the controller keyboard (<c>onii-mai Keyboard</c>, <c>Mai Pico NKRO</c>). Interface roles come from the words
    /// of their names, so other General controllers with the same layout match too; command line, card reader and NFC
    /// interfaces are never opened. The input mode chooses the buttons: the IO4 report, leaving the keyboard an ordinary
    /// Android keyboard, or the keyboard with the first- or second-player key map, while the IO4 board then only drives
    /// the ceiling light. A joystick whose report descriptor keeps the 64-byte ceiling output report drives the ceiling
    /// light the same way while the keyboard supplies the buttons. A controller without the chosen interface uses the
    /// other one.
    /// </summary>
    internal sealed class GeneralAndroidUsbProfile : IAndroidUsbControllerProfile
    {
        /// <summary>The profile identifier.</summary>
        internal const string ProfileId = "general";
        /// <summary>The matching priority: before the Dao profile, like the former Java registry.</summary>
        internal const int Priority = 100;
        /// <summary>The vendor ID of SEGA IO4 boards, which General controllers emulate (<c>0x0CA3</c>).</summary>
        internal const int VendorId = 3235;
        /// <summary>The product ID of SEGA IO4 boards, which General controllers emulate (<c>0x0021</c>).</summary>
        internal const int ProductId = 33;

        /// <summary>The normalized IO4 HID interface identity shared by SEGA IO4 boards.</summary>
        private const string Io4Identity = "i/o control bd;15257;";

        /// <summary>The candidate rules: the SEGA IO4 pair, or an onii-mai product or interface name.</summary>
        private static readonly AndroidUsbCandidateRule[] s_rules =
        {
            AndroidUsbCandidateRule.ForDevice(VendorId, ProductId),
            AndroidUsbCandidateRule.ForNames("onii-mai ", "oniimai "),
        };

        /// <summary>
        /// The words that mark an interface this app never opens: configuration and firmware consoles, card readers and
        /// NFC, such as <c>onii-mai Command</c>, <c>Mai Pico Command Line Port</c> and <c>Mai Pico AIME Port</c>.
        /// </summary>
        private static readonly string[] s_excludedWords =
        {
            "aime", "bootloader", "card", "cli", "command", "config", "configuration", "console", "debug", "dfu", "felica",
            "firmware", "nfc", "reader", "update",
        };

        /// <summary>The routes of the first-player key map.</summary>
        private static readonly AndroidUsbKeyRoute[] s_key1Routes = CreateKeyRoutes(false);
        /// <summary>The routes of the second-player key map.</summary>
        private static readonly AndroidUsbKeyRoute[] s_key2Routes = CreateKeyRoutes(true);

        /// <summary>The interface roles.</summary>
        internal enum Role
        {
            /// <summary>No role; command, card reader and NFC interfaces have none.</summary>
            None,
            /// <summary>The touch sensor stream (CDC).</summary>
            Touch,
            /// <summary>The IO4 button board (HID).</summary>
            Io4,
            /// <summary>The LED board (CDC).</summary>
            Led,
            /// <summary>The controller keyboard (HID), delivered by Android as key events.</summary>
            Keyboard,
            /// <summary>
            /// The joystick that replaces the IO4 board while the IO4 mode is off (HID); never button input, it only
            /// carries the ceiling light when its report descriptor keeps the ceiling output report.
            /// </summary>
            Joystick,
        }

        /// <inheritdoc />
        public string Id => ProfileId;

        /// <inheritdoc />
        public IReadOnlyList<AndroidUsbCandidateRule> CandidateRules => s_rules;

        /// <summary>
        /// Matches a device. A candidate that cannot be verified before the permission, because Android knows only some
        /// of its strings or none, awaits the permission and is verified with its complete descriptors afterwards.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <param name="inputMode">The button source the user chose.</param>
        /// <returns>The match result.</returns>
        public AndroidUsbProfileMatch Match(AndroidUsbDeviceDescriptor device, AndroidUsbInputMode inputMode)
        {
            if (!IsCandidate(device))
            {
                return AndroidUsbProfileMatch.Unsupported;
            }
            var verified = Verify(device, inputMode);
            if (verified.Kind != AndroidUsbMatchKind.Unsupported || device.IsPermitted)
            {
                return verified;
            }
            return AndroidUsbProfileMatch.AwaitingPermission;
        }

        /// <summary>Returns the key routes of a keyboard input mode.</summary>
        /// <param name="inputMode">The input mode; <see cref="AndroidUsbInputMode.Io4"/> uses the first-player map.</param>
        /// <returns>The routes.</returns>
        internal static IReadOnlyList<AndroidUsbKeyRoute> KeyRoutesOf(AndroidUsbInputMode inputMode)
        {
            return inputMode == AndroidUsbInputMode.Key2 ? s_key2Routes : s_key1Routes;
        }

        /// <summary>
        /// Creates the key routes of a controller keyboard map: each key whose position has a game button is routed by
        /// its Android key code. The first-player map also routes the keypad multiply key to P1, the default P1 select
        /// key of MajdataPlay's keyboard layout and the former onii-mai route.
        /// </summary>
        /// <param name="secondPlayer">Whether the second-player map is used.</param>
        /// <returns>The routes, in key map order.</returns>
        internal static AndroidUsbKeyRoute[] CreateKeyRoutes(bool secondPlayer)
        {
            var usages = secondPlayer ? GeneralProtocol.Key2Usages : GeneralProtocol.Key1Usages;
            var slots = GeneralProtocol.KeyMapSlots;
            var routes = new List<AndroidUsbKeyRoute>(GeneralProtocol.KeyMapLength + 1);
            for (var i = 0; i < GeneralProtocol.KeyMapLength; i++)
            {
                if (slots[i] >= 0)
                {
                    routes.Add(new AndroidUsbKeyRoute(GeneralProtocol.AndroidKeyCodeOfUsage(usages[i]), slots[i]));
                }
            }
            if (!secondPlayer)
            {
                routes.Add(new AndroidUsbKeyRoute(GeneralProtocol.AndroidKeyNumpadMultiply, GeneralProtocol.P1ButtonSlot));
            }
            return routes.ToArray();
        }

        /// <summary>Returns the role of one interface from its class and the words of its name.</summary>
        /// <param name="descriptor">The interface.</param>
        /// <returns>The role; alternate settings other than zero and excluded interfaces have none.</returns>
        internal static Role RoleOf(AndroidUsbInterfaceDescriptor descriptor)
        {
            if (descriptor.AlternateSetting != 0)
            {
                return Role.None;
            }
            var name = descriptor.NormalizedName;
            if (descriptor.IsHid && name.StartsWith(Io4Identity, StringComparison.Ordinal))
            {
                return Role.Io4;
            }
            if (!descriptor.IsHid && !descriptor.IsCdcControl)
            {
                return Role.None;
            }
            var words = Words(name);
            foreach (var excluded in s_excludedWords)
            {
                if (words.Contains(excluded))
                {
                    return Role.None;
                }
            }
            if (descriptor.IsHid)
            {
                var last = words.Count - 1;
                if (last >= 0 && (words[last] == "io4" || (last >= 1 && words[last] == "hid" && words[last - 1] == "io4")))
                {
                    return Role.Io4;
                }
                if (words.Contains("keyboard") || words.Contains("nkro"))
                {
                    return Role.Keyboard;
                }
                return words.Contains("joystick") ? Role.Joystick : Role.None;
            }
            var touch = words.Contains("touch");
            var led = words.Contains("led");
            if (touch == led)
            {
                return Role.None;
            }
            return touch ? Role.Touch : Role.Led;
        }

        /// <summary>Returns whether a string names an onii-mai firmware interface or product.</summary>
        /// <param name="value">The string, or null.</param>
        /// <returns>True when it starts with <c>onii-mai </c> or <c>oniimai </c>, ignoring case and outer spaces.</returns>
        internal static bool IsNamed(string? value)
        {
            if (value is null)
            {
                return false;
            }
            var name = AndroidUsbInterfaceDescriptor.Normalize(value);
            return name.StartsWith("onii-mai ", StringComparison.Ordinal) || name.StartsWith("oniimai ", StringComparison.Ordinal);
        }

        /// <summary>Returns the CDC data interface of a control interface: its union, or the next interface.</summary>
        /// <param name="device">The device.</param>
        /// <param name="control">The CDC control interface.</param>
        /// <returns>The data interface when it is unambiguous and has a bulk IN and a bulk OUT endpoint, otherwise null.</returns>
        internal static AndroidUsbInterfaceDescriptor? FindCdcData(AndroidUsbDeviceDescriptor device,
                                                                   AndroidUsbInterfaceDescriptor control)
        {
            var dataId = control.CdcDataInterface >= 0 ? control.CdcDataInterface : control.Id + 1;
            var data = device.FindInterfaces(dataId);
            if (data.Count != 1)
            {
                return null;
            }
            var candidate = data[0];
            var valid = candidate.InterfaceClass == AndroidUsbInterfaceDescriptor.ClassCdcData
                && candidate.FindEndpoint(AndroidUsbEndpointDescriptor.TypeBulk, true) is not null
                && candidate.FindEndpoint(AndroidUsbEndpointDescriptor.TypeBulk, false) is not null;
            return valid ? candidate : null;
        }

        /// <summary>Splits a normalized name into its words of letters and digits.</summary>
        /// <param name="name">The normalized name.</param>
        /// <returns>The words, in order.</returns>
        private static List<string> Words(string name)
        {
            var words = new List<string>();
            var start = -1;
            for (var i = 0; i <= name.Length; i++)
            {
                var letter = i < name.Length && ((name[i] >= 'a' && name[i] <= 'z') || (name[i] >= '0' && name[i] <= '9'));
                if (letter && start < 0)
                {
                    start = i;
                }
                else if (!letter && start >= 0)
                {
                    words.Add(name.Substring(start, i - start));
                    start = -1;
                }
            }
            return words;
        }

        /// <summary>Returns whether one of the candidate rules accepts a device.</summary>
        /// <param name="device">The device.</param>
        /// <returns>True for a candidate.</returns>
        private static bool IsCandidate(AndroidUsbDeviceDescriptor device)
        {
            foreach (var rule in s_rules)
            {
                if (rule.Matches(device))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Verifies a candidate with the strings and interfaces its descriptor holds. A device with the SEGA IO4 pair
        /// must have the General composite layout; any other candidate must carry an onii-mai name. Either way it needs
        /// one touch stream; a second interface of any role is an ambiguity.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <param name="inputMode">The button source the user chose.</param>
        /// <returns>A match, an ambiguity, or unsupported when the descriptor does not prove a General controller.</returns>
        private static AndroidUsbProfileMatch Verify(AndroidUsbDeviceDescriptor device, AndroidUsbInputMode inputMode)
        {
            AndroidUsbInterfaceDescriptor? touch = null;
            AndroidUsbInterfaceDescriptor? io4 = null;
            AndroidUsbInterfaceDescriptor? led = null;
            AndroidUsbInterfaceDescriptor? keyboard = null;
            AndroidUsbInterfaceDescriptor? joystick = null;
            var named = IsNamed(device.Product);
            foreach (var candidate in device.Interfaces)
            {
                if (IsNamed(candidate.Name))
                {
                    named = true;
                }
                var role = RoleOf(candidate);
                var existing = role switch
                {
                    Role.Touch => touch,
                    Role.Io4 => io4,
                    Role.Led => led,
                    Role.Keyboard => keyboard,
                    _ => null,
                };
                if (existing is not null)
                {
                    return AndroidUsbProfileMatch.Ambiguous;
                }
                switch (role)
                {
                    case Role.Touch:
                        touch = candidate;
                        break;
                    case Role.Io4:
                        io4 = candidate;
                        break;
                    case Role.Led:
                        led = candidate;
                        break;
                    case Role.Keyboard:
                        keyboard = candidate;
                        break;
                    case Role.Joystick when candidate.Id == 0:
                        // Only the joystick at IF0 replaces the IO4 board.
                        joystick = candidate;
                        break;
                }
            }
            if (touch is null)
            {
                return AndroidUsbProfileMatch.Unsupported;
            }
            // A bare SEGA IO4 identity is shared by unrelated boards: the pair needs the General composite layout, or an
            // onii-mai name and the IO4 board at IF0 when the keyboard interface IF1 is absent.
            var segaPair = device.VendorId == VendorId && device.ProductId == ProductId;
            if (segaPair ? !IsComposite(device) && !(named && IsCompositeWithoutKeyboard(device)) : !named)
            {
                return AndroidUsbProfileMatch.Unsupported;
            }
            var touchData = FindCdcData(device, touch);
            var ledData = led is null ? null : FindCdcData(device, led);
            if (touchData is null || (led is not null && ledData is null))
            {
                return AndroidUsbProfileMatch.Unsupported;
            }
            if (io4 is not null && io4.FindEndpoint(AndroidUsbEndpointDescriptor.TypeInterrupt, true) is null)
            {
                return AndroidUsbProfileMatch.Unsupported;
            }
            // The chosen source supplies the buttons; a controller without it uses the other one.
            var routed = keyboard is not null && (inputMode != AndroidUsbInputMode.Io4 || io4 is null) ? keyboard : null;
            // While the keyboard supplies the buttons, a joystick that replaced the IO4 board still drives the ceiling.
            var ceiling = io4 ?? (routed is not null && joystick is not null && HasCeilingOutput(joystick) ? joystick : null);
            return AndroidUsbProfileMatch.Of(new GeneralAndroidUsbBinding(device, touch, touchData, ceiling, routed, led,
                ledData, routed is null ? Array.Empty<AndroidUsbKeyRoute>() : KeyRoutesOf(inputMode)));
        }

        /// <summary>
        /// Returns whether a joystick, such as mai_pico's <c>Mai Pico Joystick</c> while its IO4 mode is off, still
        /// carries the ceiling light: its report descriptor declares the numbered 64-byte output report
        /// <see cref="GeneralProtocol.CeilingReportId"/> and it has an interrupt IN endpoint for its HID channel.
        /// </summary>
        /// <param name="joystick">The joystick interface.</param>
        /// <returns>True when the verified ceiling output report is present.</returns>
        internal static bool HasCeilingOutput(AndroidUsbInterfaceDescriptor joystick)
        {
            var reports = joystick.HidReports;
            if (reports is null || !reports.IsNumbered
                || joystick.FindEndpoint(AndroidUsbEndpointDescriptor.TypeInterrupt, true) is null)
            {
                return false;
            }
            foreach (var report in reports.OutputReports)
            {
                if (report.ReportId == GeneralProtocol.CeilingReportId
                    && report.PayloadSize == GeneralProtocol.CeilingReportLength - 1)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Returns whether a device has the General composite layout: IF0 is the SEGA IO4 board, or the joystick that
        /// replaces it while the firmware's IO4 mode is off, and IF1 the controller keyboard.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <returns>True when both interfaces are present once and have those roles.</returns>
        private static bool IsComposite(AndroidUsbDeviceDescriptor device)
        {
            var first = device.FindInterfaces(0);
            var second = device.FindInterfaces(1);
            if (first.Count != 1 || second.Count != 1 || RoleOf(second[0]) != Role.Keyboard)
            {
                return false;
            }
            var board = RoleOf(first[0]);
            return board == Role.Io4 || board == Role.Joystick;
        }

        /// <summary>
        /// Returns whether a device has the General composite layout without its keyboard: IF0 is the SEGA IO4 board,
        /// which then supplies the buttons, and IF1 is absent. An IF1 of another role is a different layout.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <returns>True when IF0 is present once with the IO4 role and no IF1 exists.</returns>
        private static bool IsCompositeWithoutKeyboard(AndroidUsbDeviceDescriptor device)
        {
            var first = device.FindInterfaces(0);
            return first.Count == 1 && RoleOf(first[0]) == Role.Io4 && device.FindInterfaces(1).Count == 0;
        }
    }

    /// <summary>The verified interfaces of one General controller and its open plan.</summary>
    internal sealed class GeneralAndroidUsbBinding : AndroidUsbControllerBinding
    {
        /// <summary>The managed slot of the touch stream.</summary>
        internal const int TouchSlot = 0;
        /// <summary>The managed slot of the IO4 board, which also carries the ceiling light output.</summary>
        internal const int Io4Slot = 1;
        /// <summary>The managed slot of the LED board.</summary>
        internal const int LedSlot = 2;
        /// <summary>The deadline of a terminal HID write, in milliseconds.</summary>
        internal const int TerminalWriteDeadlineMs = 1000;

        /// <summary>The routed keys.</summary>
        private readonly AndroidUsbKeyRoute[] _keyRoutes;

        /// <summary>Creates a binding.</summary>
        /// <param name="device">The device.</param>
        /// <param name="touch">The touch CDC control interface.</param>
        /// <param name="touchData">The touch CDC data interface.</param>
        /// <param name="io4">
        /// The IO4 HID interface, or, while <paramref name="keyboard"/> supplies the buttons, the joystick that replaced it
        /// and keeps the ceiling output report; null without either.
        /// </param>
        /// <param name="keyboard">
        /// The keyboard interface routed to the buttons, or null when the IO4 report supplies them.
        /// </param>
        /// <param name="led">The LED CDC control interface, or null.</param>
        /// <param name="ledData">The LED CDC data interface, or null.</param>
        /// <param name="keyRoutes">The routed keys of <paramref name="keyboard"/>; empty without a routed keyboard.</param>
        internal GeneralAndroidUsbBinding(AndroidUsbDeviceDescriptor device, AndroidUsbInterfaceDescriptor touch,
                                          AndroidUsbInterfaceDescriptor touchData, AndroidUsbInterfaceDescriptor? io4,
                                          AndroidUsbInterfaceDescriptor? keyboard, AndroidUsbInterfaceDescriptor? led,
                                          AndroidUsbInterfaceDescriptor? ledData,
                                          IReadOnlyList<AndroidUsbKeyRoute> keyRoutes)
            : base(GeneralAndroidUsbProfile.ProfileId, device)
        {
            Touch = touch;
            TouchData = touchData;
            Io4 = io4;
            Keyboard = keyboard;
            Led = led;
            LedData = ledData;
            _keyRoutes = new List<AndroidUsbKeyRoute>(keyRoutes).ToArray();
        }

        /// <summary>Gets the touch CDC control interface.</summary>
        internal AndroidUsbInterfaceDescriptor Touch { get; }
        /// <summary>Gets the touch CDC data interface.</summary>
        internal AndroidUsbInterfaceDescriptor TouchData { get; }
        /// <summary>
        /// Gets the IO4 HID interface, or the joystick that replaced it and only carries the ceiling light while the
        /// keyboard supplies the buttons; null without either.
        /// </summary>
        internal AndroidUsbInterfaceDescriptor? Io4 { get; }
        /// <summary>
        /// Gets the keyboard interface routed to the buttons, or null when the IO4 report supplies them and IF1 stays an
        /// unclaimed, ordinary Android keyboard.
        /// </summary>
        internal AndroidUsbInterfaceDescriptor? Keyboard { get; }
        /// <summary>Gets the LED CDC control interface, or null.</summary>
        internal AndroidUsbInterfaceDescriptor? Led { get; }
        /// <summary>Gets the LED CDC data interface, or null.</summary>
        internal AndroidUsbInterfaceDescriptor? LedData { get; }
        /// <summary>Gets the routed keys; empty without a routed keyboard.</summary>
        internal IReadOnlyList<AndroidUsbKeyRoute> KeyRoutes => _keyRoutes;

        /// <summary>
        /// Creates the plan: the touch CDC at 9600 baud with <c>{HALT}{RSET}{STAT}</c> after the reader starts and
        /// <c>{HALT}</c> before closing; the IO4 HID input with the 64-byte ceiling output and its blackout report, as
        /// optional output-only HID without an IN endpoint while the keyboard supplies the buttons, so its output
        /// never depends on its input; the LED CDC at 115200 baud with the acknowledged ring blackout; and the keyboard
        /// routing of a keyboard input mode. The ring lighting is always declared on the LED board slot, so a
        /// controller whose LED CDC interfaces are absent never reports its lights connected through the ceiling output
        /// alone.
        /// </summary>
        /// <returns>The plan.</returns>
        internal override AndroidUsbOpenPlan CreateOpenPlan()
        {
            var channels = new List<AndroidUsbChannelPlan>(3)
            {
                CreateCdc(TouchSlot, Touch, TouchData, GeneralProtocol.TouchBaudRate, true),
            };
            var touch = channels[0];
            touch.StartupBytes = GeneralProtocol.TouchStartCommand.ToArray();
            touch.ClosingBytes = GeneralProtocol.TouchStopCommand.ToArray();
            if (Io4 is not null)
            {
                var out4 = Io4.FindEndpoint(AndroidUsbEndpointDescriptor.TypeInterrupt, false);
                var dark = new byte[GeneralProtocol.CeilingReportLength];
                GeneralProtocol.EncodeCeilingReport(0, dark);
                var blackout = new[] { new AndroidUsbTerminalStep(dark, null, TerminalWriteDeadlineMs) };
                // While the keyboard supplies the buttons, the IO4 board only carries the ceiling light: its channel is
                // output-only, so Java claims no IN endpoint, runs no reader and forwards no input report.
                var bannerOnly = Keyboard is not null;
                var in4 = Io4.FindEndpoint(AndroidUsbEndpointDescriptor.TypeInterrupt, true)!;
                channels.Add(new AndroidUsbChannelPlan(Io4Slot, AndroidUsbTransferKind.Hid, Io4.Id)
                {
                    InEndpoint = bannerOnly ? -1 : in4.Address,
                    OutEndpoint = out4 is null ? -1 : out4.Address,
                    IsRequiredInput = !bannerOnly,
                    HidNumbered = true,
                    HidInputReportLength = bannerOnly ? 0 : GeneralProtocol.Io4ReportLength,
                    HidOutputReportId = GeneralProtocol.CeilingReportId,
                    HidOutputReportLength = GeneralProtocol.CeilingReportLength,
                    OutputPolicy = AndroidUsbOutputPolicy.LatestFrame,
                    OutputRetryFirstMs = (int)GeneralCeilingOutput.RetryDelayMs,
                    OutputRetryMaxMs = (int)GeneralCeilingOutput.RetryDelayMs,
                    // Java darkens the ceiling one second after the game's last renewal, also while Unity stalls.
                    FrameLifetimeMs = (int)GeneralCeilingOutput.FreshnessMs,
                    PauseSteps = blackout,
                    CloseSteps = blackout,
                });
            }
            if (Led is not null && LedData is not null)
            {
                var led = CreateCdc(LedSlot, Led, LedData, GeneralProtocol.LedBaudRate, false);
                var blackout = new List<AndroidUsbTerminalStep>();
                foreach (var step in GeneralProtocol.CreateTerminalBlackout(GeneralProtocol.LedNode, GeneralProtocol.LedBase,
                             GeneralAndroidUsbDriver.CabinetLightEnabled))
                {
                    blackout.Add(new AndroidUsbTerminalStep(step.Packet, step.ExpectedReply, (int)GeneralLedSession.AckTimeoutMs));
                }
                led.OutputPolicy = AndroidUsbOutputPolicy.Acknowledged;
                led.PauseSteps = blackout;
                led.CloseSteps = blackout;
                channels.Add(led);
            }
            var plan = Keyboard is null
                ? new AndroidUsbOpenPlan(ProfileId, Device.Attachment, channels, -1, Array.Empty<AndroidUsbKeyRoute>())
                : new AndroidUsbOpenPlan(ProfileId, Device.Attachment, channels, Keyboard.Id, _keyRoutes);
            // The ring is lit only by the LED board; the ceiling HID output alone never connects the lights.
            plan.RingLightingSlot = LedSlot;
            return plan;
        }

        /// <summary>Creates the driver of one opened binding generation.</summary>
        /// <returns>A new <see cref="GeneralAndroidUsbDriver"/>.</returns>
        internal override IAndroidUsbDriver CreateDriver()
        {
            return new GeneralAndroidUsbDriver(Io4 is not null, Keyboard is not null);
        }

        /// <summary>Creates a CDC ACM channel at 8N1 with DTR and RTS asserted.</summary>
        /// <param name="slot">The managed slot.</param>
        /// <param name="control">The control interface.</param>
        /// <param name="data">The data interface.</param>
        /// <param name="baud">The baud rate.</param>
        /// <param name="requiredInput">Whether the channel is required input.</param>
        /// <returns>The channel.</returns>
        private static AndroidUsbChannelPlan CreateCdc(int slot, AndroidUsbInterfaceDescriptor control,
                                                       AndroidUsbInterfaceDescriptor data, int baud, bool requiredInput)
        {
            return new AndroidUsbChannelPlan(slot, AndroidUsbTransferKind.CdcAcm, control.Id)
            {
                DataInterfaceId = data.Id,
                InEndpoint = data.FindEndpoint(AndroidUsbEndpointDescriptor.TypeBulk, true)!.Address,
                OutEndpoint = data.FindEndpoint(AndroidUsbEndpointDescriptor.TypeBulk, false)!.Address,
                IsRequiredInput = requiredInput,
                BaudRate = baud,
                Dtr = true,
                Rts = true,
            };
        }
    }

    /// <summary>
    /// The driver of one General binding generation. Touch frames and IO4 reports are separate sources that expire
    /// independently after more than <see cref="AndroidUsbInputSources.StaleMs"/>; a malformed IO4 report is a channel
    /// failure. Owned keyboard keys form a third source that never expires; after lost key events the authoritative
    /// key state replaces it. While the keyboard supplies the buttons, IO4 reports are ignored, so a press never fires
    /// twice, and the IO4 board only carries the ceiling light. Every new binding awaits neutral, and a bare reset, such
    /// as the one Java sends for a first attachment, never cancels a pending neutral gate: input arms once the touch
    /// stream and, when it supplies the buttons, the IO4 board reported with everything released.
    /// The published center click count saturates at <see cref="MaxCenterClicks"/>, like the controller's own counter.
    /// The ceiling light follows the desired lighting and renews Java's one-second frame lifetime with the game's
    /// renewal time; the ring lighting and the cabinet light are delivered by the acknowledged LED session that
    /// <see cref="CreateAcknowledgedSession"/> creates for the managed output worker, which expires a frame by the
    /// game's renewal time, never by the time the worker happened to copy it.
    /// </summary>
    internal sealed class GeneralAndroidUsbDriver : IAndroidUsbDriver, IGeneralCeilingTransport, IAndroidUsbAcknowledgedOutputs
    {
        /// <summary>
        /// Whether the cabinet (FET) light is driven. The Deluxe cabinet wires it to the <c>15070-04</c> LED board,
        /// which also acknowledges the level on a Standard controller that leaves the FET outputs unconnected.
        /// </summary>
        internal const bool CabinetLightEnabled = true;
        /// <summary>The ring and ceiling brightness in percent.</summary>
        internal const int Brightness = 100;
        /// <summary>The largest center click count published per frame, the saturation of the controller's byte counter.</summary>
        internal const int MaxCenterClicks = 255;

        /// <summary>The touch source.</summary>
        private const int TouchSource = 0;
        /// <summary>The IO4 source.</summary>
        private const int Io4Source = 1;
        /// <summary>The owned keyboard source.</summary>
        private const int KeySource = 2;

        /// <summary>The held input of each source.</summary>
        private readonly AndroidUsbInputSources _sources = new(3, true);
        /// <summary>The touch stream framing.</summary>
        private readonly GeneralTouchStreamParser _touchParser = new();
        /// <summary>The ceiling light output.</summary>
        private readonly GeneralCeilingOutput _ceiling = new();
        /// <summary>The desired lighting: eight packed ring colors, then the cabinet light; guarded by <see cref="_lightingLock"/>.</summary>
        private readonly int[] _lighting = new int[GeneralProtocol.LightingFrameLength];
        /// <summary>Guards the desired lighting, which the managed LED worker copies from its own thread.</summary>
        private readonly object _lightingLock = new();
        /// <summary>Whether an IO4 board is bound.</summary>
        private readonly bool _hasIo4;
        /// <summary>Whether the controller keyboard supplies the buttons.</summary>
        private readonly bool _hasKeyboard;
        /// <summary>Whether the IO4 report supplies the buttons: an IO4 board is bound and no keyboard is routed.</summary>
        private readonly bool _io4Input;
        /// <summary>The current handle of the touch channel, or zero.</summary>
        private long _touchHandle;
        /// <summary>The current handle of the IO4 channel, or zero.</summary>
        private long _io4Handle;
        /// <summary>The held owned keys by managed slot.</summary>
        private int _keys;
        /// <summary>The output sink of the flush in progress.</summary>
        private IAndroidUsbOutputSink? _sink;
        /// <summary>The slot of a pending channel failure, or -1.</summary>
        private int _failedSlot = -1;
        /// <summary>The handle of a pending channel failure.</summary>
        private long _failedHandle;
        /// <summary>The cutoff of the latest batch.</summary>
        private long _cutoffMs;
        /// <summary>The number of lighting renewals; guarded by <see cref="_lightingLock"/>.</summary>
        private long _lightingVersion;
        /// <summary>The Java time of the latest lighting renewal; guarded by <see cref="_lightingLock"/>.</summary>
        private long _lightingRenewedAt;

        /// <summary>Creates a released driver awaiting the first reports of its required sources.</summary>
        /// <param name="hasIo4">Whether an IO4 board is bound; it carries the ceiling light either way.</param>
        /// <param name="hasKeyboard">
        /// Whether the controller keyboard supplies the buttons, so IO4 reports are ignored.
        /// </param>
        internal GeneralAndroidUsbDriver(bool hasIo4, bool hasKeyboard)
        {
            _hasIo4 = hasIo4;
            _hasKeyboard = hasKeyboard;
            _io4Input = hasIo4 && !hasKeyboard;
            // Touch frames and IO4 reports are snapshots; the owned key mask accumulates key events in record order.
            _sources.Configure(TouchSource, true, true, true);
            _sources.Configure(Io4Source, true, _io4Input, true);
            _sources.Configure(KeySource, false, false, false);
            _ceiling.Configure(true, Brightness);
        }

        /// <inheritdoc />
        public string ProfileId => GeneralAndroidUsbProfile.ProfileId;
        /// <inheritdoc />
        public bool IsTouchConnected => _touchHandle != 0 && _sources.IsLive(TouchSource, _cutoffMs);
        /// <inheritdoc />
        public bool IsButtonConnected => _hasKeyboard || (_io4Handle != 0 && _sources.IsLive(Io4Source, _cutoffMs));
        /// <summary>Gets the time the desired lighting was last renewed, in milliseconds.</summary>
        internal long LightingRenewedMs { get; private set; }
        /// <summary>Gets the ceiling light output.</summary>
        internal GeneralCeilingOutput Ceiling => _ceiling;

        /// <inheritdoc />
        public void Reset(AndroidControllerInputState input, bool awaitNeutral)
        {
            _touchParser.Reset();
            _keys = 0;
            // Java sends a bare reset for a first attachment: it never cancels the neutral gate a new binding starts
            // with, so a control held at connection cannot press before every required stream reported neutral.
            _sources.Reset(input, awaitNeutral || _sources.IsAwaitingNeutral);
        }

        /// <inheritdoc />
        public void BeginBatch(AndroidControllerInputState input, long cutoffMs)
        {
            _sources.Begin(input);
        }

        /// <inheritdoc />
        public void Consume(AndroidControllerInputState input, in AndroidUsbBatchRecord record)
        {
            if (record.Kind == AndroidUsbRecordKind.KeyEvent)
            {
                ConsumeKey(input, record);
                return;
            }
            if (record.Kind == AndroidUsbRecordKind.KeyState)
            {
                ConsumeKeyState(input, record);
                return;
            }
            switch (record.Slot)
            {
                case GeneralAndroidUsbBinding.TouchSlot:
                    ConsumeTouch(input, record);
                    break;
                case GeneralAndroidUsbBinding.Io4Slot:
                    if (_hasIo4)
                    {
                        ConsumeIo4(input, record);
                    }
                    break;
            }
        }

        /// <inheritdoc />
        public void EndBatch(AndroidControllerInputState input, long cutoffMs)
        {
            _cutoffMs = cutoffMs;
            _sources.End(input, cutoffMs);
            input.LimitCenterClicks(MaxCenterClicks);
        }

        /// <inheritdoc />
        public bool TryTakeChannelFailure(out int slot, out long handle)
        {
            slot = _failedSlot;
            handle = _failedHandle;
            if (_failedSlot < 0)
            {
                return false;
            }
            _failedSlot = -1;
            _failedHandle = 0;
            return true;
        }

        /// <inheritdoc />
        public void SetLighting(ReadOnlySpan<Color> ringColors, byte cabinetBrightness, long nowMs)
        {
            if (ringColors.Length < GeneralProtocol.RingLampCount)
            {
                throw new ArgumentException("Eight ring colors are required.", nameof(ringColors));
            }
            lock (_lightingLock)
            {
                for (var i = 0; i < GeneralProtocol.RingLampCount; i++)
                {
                    Color32 color = ringColors[i];
                    _lighting[i] = (color.r << 16) | (color.g << 8) | color.b;
                }
                _lighting[GeneralProtocol.RingLampCount] = cabinetBrightness * 0x010101;
                _lightingVersion++;
                _lightingRenewedAt = nowMs;
            }
            LightingRenewedMs = nowMs;
            _ceiling.SubmitFrame(_lighting, nowMs);
        }

        /// <summary>Copies the desired lighting for the acknowledged LED worker.</summary>
        /// <param name="frame">Receives eight packed ring colors, then the cabinet light.</param>
        /// <exception cref="ArgumentException"><paramref name="frame"/> is shorter than nine entries.</exception>
        internal void CopyLighting(Span<int> frame)
        {
            if (frame.Length < _lighting.Length)
            {
                throw new ArgumentException("A lighting frame holds nine colors.", nameof(frame));
            }
            lock (_lightingLock)
            {
                _lighting.AsSpan().CopyTo(frame);
            }
        }

        /// <summary>Copies the desired lighting when it was renewed since a version; safe from the LED worker thread.</summary>
        /// <param name="frame">Receives eight packed ring colors, then the cabinet light.</param>
        /// <param name="version">The version the caller holds; updated when a newer frame is copied.</param>
        /// <param name="renewedAtMs">Receives the game's renewal time of the copied frame in Java's monotonic milliseconds.</param>
        /// <returns>True when a renewed frame was copied.</returns>
        /// <exception cref="ArgumentException"><paramref name="frame"/> is shorter than nine entries.</exception>
        internal bool TryCopyRenewedLighting(Span<int> frame, ref long version, out long renewedAtMs)
        {
            if (frame.Length < _lighting.Length)
            {
                throw new ArgumentException("A lighting frame holds nine colors.", nameof(frame));
            }
            lock (_lightingLock)
            {
                renewedAtMs = _lightingRenewedAt;
                if (_lightingVersion == version)
                {
                    return false;
                }
                _lighting.AsSpan().CopyTo(frame);
                version = _lightingVersion;
                return true;
            }
        }

        /// <summary>Creates the acknowledged LED session of the LED board slot.</summary>
        /// <param name="slot">The managed channel slot.</param>
        /// <param name="channel">The command channel.</param>
        /// <returns>The LED session for <see cref="GeneralAndroidUsbBinding.LedSlot"/>, otherwise null.</returns>
        public IAndroidUsbAcknowledgedSession? CreateAcknowledgedSession(int slot, IAndroidUsbCommandChannel channel)
        {
            return slot == GeneralAndroidUsbBinding.LedSlot ? new GeneralAndroidUsbLedChannel(this, channel) : null;
        }

        /// <inheritdoc />
        public void FlushOutput(long nowMs, IAndroidUsbOutputSink sink)
        {
            if (!_hasIo4)
            {
                return;
            }
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            try
            {
                _ceiling.Update(_io4Handle, nowMs, this);
                if (_ceiling.TryTakeRenewal(out var renewedAtMs))
                {
                    // Java darkens the shown ceiling color by this renewal time unless Unity renews it again.
                    sink.Renew(GeneralAndroidUsbBinding.Io4Slot, _io4Handle, renewedAtMs);
                }
            }
            finally
            {
                _sink = null;
            }
        }

        /// <inheritdoc />
        public AndroidUsbDriverDiagnostics GetDiagnostics(long nowMs)
        {
            // Each expiring source is valid exactly until its capture time plus the stale limit; owned keys never expire.
            return new AndroidUsbDriverDiagnostics(_sources.PeekTouch(nowMs), _sources.PeekButtons(nowMs),
                _sources.PeekGated(nowMs), _touchHandle != 0 && _sources.IsLive(TouchSource, nowMs),
                _hasKeyboard || (_io4Handle != 0 && _sources.IsLive(Io4Source, nowMs)),
                _sources.ValidUntil(TouchSource), _hasKeyboard ? -1 : _sources.ValidUntil(Io4Source));
        }

        /// <summary>
        /// Forwards one ceiling report to the sink of the flush in progress; a lit report carries its game renewal
        /// time, so Java darkens it by the game's deadline however late it was submitted.
        /// </summary>
        /// <param name="handle">The IO4 handle incarnation.</param>
        /// <param name="report">The report.</param>
        /// <param name="renewedAtMs">The game's renewal time in Java's monotonic milliseconds, or -1 for black.</param>
        /// <returns>True when Java accepted the report.</returns>
        bool IGeneralCeilingTransport.Write(long handle, ReadOnlySpan<byte> report, long renewedAtMs)
        {
            if (_sink is null)
            {
                return false;
            }
            return renewedAtMs >= 0
                ? _sink.SubmitFrame(GeneralAndroidUsbBinding.Io4Slot, handle, report, renewedAtMs)
                : _sink.Submit(GeneralAndroidUsbBinding.Io4Slot, handle, report);
        }

        /// <summary>Consumes one record of the touch channel.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="record">The record.</param>
        private void ConsumeTouch(AndroidControllerInputState input, in AndroidUsbBatchRecord record)
        {
            if (!Lifecycle(input, record, TouchSource, ref _touchHandle))
            {
                return;
            }
            switch (record.Kind)
            {
                case AndroidUsbRecordKind.Gap:
                    // A partial frame across the lost bytes must not commit.
                    _touchParser.Reset();
                    _sources.MarkGap(TouchSource);
                    break;
                case AndroidUsbRecordKind.StreamData:
                    var chunk = record.Payload;
                    while (_touchParser.TryRead(ref chunk, out var sensors))
                    {
                        _sources.Report(input, TouchSource, sensors, 0, record.CaptureMs);
                    }
                    break;
            }
        }

        /// <summary>
        /// Consumes one record of the IO4 channel. Its handle always follows the channel, which carries the ceiling
        /// light; its reports are decoded only while the IO4 report supplies the buttons.
        /// </summary>
        /// <param name="input">The game input.</param>
        /// <param name="record">The record.</param>
        private void ConsumeIo4(AndroidControllerInputState input, in AndroidUsbBatchRecord record)
        {
            if (!Lifecycle(input, record, Io4Source, ref _io4Handle) || !_io4Input)
            {
                return;
            }
            switch (record.Kind)
            {
                case AndroidUsbRecordKind.Gap:
                    _sources.MarkGap(Io4Source);
                    break;
                case AndroidUsbRecordKind.HidReport:
                    if (!GeneralProtocol.TryDecodeIo4(record.Payload, 0, out var mask))
                    {
                        // A malformed IO4 report is an input failure: release the buttons and recover the channel.
                        _sources.Release(input, Io4Source);
                        _failedSlot = GeneralAndroidUsbBinding.Io4Slot;
                        _failedHandle = record.Handle;
                        return;
                    }
                    var buttons = mask & ((1 << GeneralProtocol.Io4RingButtonCount) - 1);
                    if ((mask & (1 << GeneralProtocol.Io4P1Bit)) != 0)
                    {
                        buttons |= 1 << GeneralProtocol.P1ButtonSlot;
                    }
                    if ((mask & (1 << GeneralProtocol.Io4TestBit)) != 0)
                    {
                        buttons |= 1 << GeneralProtocol.TestButtonSlot;
                    }
                    if ((mask & (1 << GeneralProtocol.Io4ServiceBit)) != 0)
                    {
                        buttons |= 1 << GeneralProtocol.ServiceButtonSlot;
                    }

                    _sources.Report(input, Io4Source, 0, buttons, record.CaptureMs);
                    break;
            }
        }

        /// <summary>Consumes one owned key event: the managed button slot, then 1 for down or 0 for up.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="record">The record.</param>
        private void ConsumeKey(AndroidControllerInputState input, in AndroidUsbBatchRecord record)
        {
            var payload = record.Payload;
            if (!_hasKeyboard || payload.Length < 2 || payload[0] >= AndroidControllerFrame.ButtonStateCount)
            {
                return;
            }
            var bit = 1 << payload[0];
            _keys = payload[1] != 0 ? _keys | bit : _keys & ~bit;
            _sources.Report(input, KeySource, 0, _keys, record.CaptureMs);
        }

        /// <summary>
        /// Consumes the authoritative held keys Java sends after key events were lost: they seed the owned key state
        /// without counting a click, so a key whose release was lost is released, and a key pressed while its events
        /// were lost becomes held without a click.
        /// </summary>
        /// <param name="input">The game input.</param>
        /// <param name="record">The record: the 32-bit little-endian mask by managed button slot.</param>
        private void ConsumeKeyState(AndroidControllerInputState input, in AndroidUsbBatchRecord record)
        {
            var payload = record.Payload;
            if (!_hasKeyboard || payload.Length < sizeof(int))
            {
                return;
            }
            _keys = BinaryPrimitives.ReadInt32LittleEndian(payload) & ((1 << AndroidControllerFrame.ButtonStateCount) - 1);
            _sources.Seed(input, KeySource, 0, _keys, record.CaptureMs);
        }

        /// <summary>Applies the open, close and failure records of a channel and filters retired handles.</summary>
        /// <param name="input">The game input.</param>
        /// <param name="record">The record.</param>
        /// <param name="source">The source of the channel.</param>
        /// <param name="handle">The current handle of the channel.</param>
        /// <returns>True when the record is a data or gap record of the current handle.</returns>
        private bool Lifecycle(AndroidControllerInputState input, in AndroidUsbBatchRecord record, int source, ref long handle)
        {
            switch (record.Kind)
            {
                case AndroidUsbRecordKind.Opened:
                    handle = record.Handle;
                    if (source == TouchSource)
                    {
                        _touchParser.Reset();
                    }
                    _sources.Release(input, source);
                    return false;
                case AndroidUsbRecordKind.Closed:
                case AndroidUsbRecordKind.Failed:
                    if (record.Handle == handle)
                    {
                        handle = 0;
                        _sources.Release(input, source);
                    }
                    return false;
                default:
                    return handle != 0 && record.Handle == handle;
            }
        }
    }

    /// <summary>
    /// The acknowledged LED board session of one General binding on the managed output worker: it adapts
    /// <see cref="GeneralLedSession"/> to the command channel Java provides, renews the session's desired frame
    /// whenever the game renewed the driver's lighting, and publishes thread-safe readiness snapshots. Java blacks the
    /// board out with the prearmed terminal steps on pause, close, detach and destroy, so this session never needs a
    /// stop of its own.
    /// </summary>
    internal sealed class GeneralAndroidUsbLedChannel : IAndroidUsbAcknowledgedSession, IGeneralLedTransport
    {
        /// <summary>The driver whose desired lighting is shown.</summary>
        private readonly GeneralAndroidUsbDriver _driver;
        /// <summary>The command channel.</summary>
        private readonly IAndroidUsbCommandChannel _channel;
        /// <summary>The LED board state machine.</summary>
        private readonly GeneralLedSession _session;
        /// <summary>The reusable copy of the desired lighting.</summary>
        private readonly int[] _frame = new int[GeneralProtocol.LightingFrameLength];
        /// <summary>The lighting version last submitted to the session.</summary>
        private long _version;
        /// <summary>The readiness snapshot.</summary>
        private volatile bool _ready;
        /// <summary>The failure snapshot.</summary>
        private volatile bool _failed;

        /// <summary>Creates the session of one LED channel.</summary>
        /// <param name="driver">The driver whose desired lighting is shown.</param>
        /// <param name="channel">The command channel.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        internal GeneralAndroidUsbLedChannel(GeneralAndroidUsbDriver driver, IAndroidUsbCommandChannel channel)
        {
            _driver = driver ?? throw new ArgumentNullException(nameof(driver));
            _channel = channel ?? throw new ArgumentNullException(nameof(channel));
            _session = new GeneralLedSession(this);
            _session.Configure(GeneralAndroidUsbDriver.Brightness, 0, false, GeneralAndroidUsbDriver.CabinetLightEnabled);
        }

        /// <inheritdoc />
        public bool IsReady => _ready;
        /// <inheritdoc />
        public bool IsFailed => _failed;
        /// <inheritdoc />
        public long NextDueMs => _session.NextDueMs;
        /// <summary>Gets the LED board state machine, for tests.</summary>
        internal GeneralLedSession Session => _session;

        /// <inheritdoc />
        public void Start(long nowMs)
        {
            _session.Start(nowMs);
            Publish();
        }

        /// <inheritdoc />
        public void Update(long nowMs)
        {
            // The frame keeps the game's renewal time, so a frame the worker copies late is as old as it really is.
            var version = _version;
            if (_driver.TryCopyRenewedLighting(_frame, ref version, out var renewedAtMs)
                && _channel.TryToWorkerTime(renewedAtMs, out var renewedAt))
            {
                _version = version;
                _session.SubmitFrame(_frame, Math.Min(renewedAt, nowMs));
            }
            _session.Update(nowMs);
            Publish();
        }


        /// <inheritdoc />
        public void Received(long handle, ReadOnlySpan<byte> bytes, long nowMs)
        {
            _session.Receive(handle, bytes, nowMs);
            Publish();
        }

        /// <inheritdoc />
        public void Failed(long handle, long nowMs)
        {
            _session.ReadFailed(handle, nowMs);
            Publish();
        }

        /// <inheritdoc />
        public void Closed(long handle, long nowMs)
        {
            _session.Suspend(handle, nowMs);
            Publish();
        }

        /// <inheritdoc />
        public void Opened(long handle, long nowMs)
        {
            _session.Reconnect(nowMs);
        }

        /// <summary>Claims the announced handle or asks Java for a new one.</summary>
        /// <returns>The handle, or zero.</returns>
        long IGeneralLedTransport.Open()
        {
            return _channel.Open();
        }

        /// <summary>Submits one encoded command with its exact acknowledgement, when known.</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="packet">The command.</param>
        /// <param name="expectedReply">The exact acknowledgement, or empty.</param>
        /// <returns>True when Java accepted it.</returns>
        bool IGeneralLedTransport.Write(long handle, ReadOnlySpan<byte> packet, ReadOnlySpan<byte> expectedReply)
        {
            return _channel.Write(handle, packet, expectedReply);
        }


        /// <summary>Retires a handle without terminal steps.</summary>
        /// <param name="handle">The handle.</param>
        void IGeneralLedTransport.Close(long handle)
        {
            _channel.Close(handle);
        }

        /// <summary>Declares every reply the LED session waited for on a handle received.</summary>
        /// <param name="handle">The handle.</param>
        void IGeneralLedTransport.Settled(long handle)
        {
            _channel.Settle(handle);
        }

        /// <summary>Publishes the readiness snapshots.</summary>
        private void Publish()
        {
            _ready = _session.IsReady;
            _failed = _session.IsFailed;
        }
    }
}
