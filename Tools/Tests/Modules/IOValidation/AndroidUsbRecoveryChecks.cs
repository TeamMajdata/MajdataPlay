#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using UnityEngine;

internal static partial class Program
{
    /// <summary>
    /// Checks the session handoff and recovery paths of the Android USB controller: a binding Java kept for an earlier
    /// managed consumer is opened again instead of stranding the new device, the first binding of an onii-mai controller
    /// awaits neutral through a bare reset while Dao keeps its behavior, a held touch that only expired never arms
    /// input, nor does a neutral touch report that went stale or arrived out of order with an older capture time, lost
    /// records seed the held state without a click, a key
    /// overflow, also the golden batch Java writes for it, releases a lost key and seeds a new one without a click, a
    /// failed first open of the LED port is retried and only the ring session reports the lights connected, also when
    /// the LED board is absent, the ring and ceiling expire by the game's renewal time, slow ACKs never commit an expired
    /// frame, also not when a newer frame of other colors was renewed meanwhile, ring commands carry their exact ACKs
    /// and settlements name their latest command, a lit ceiling report carries its game renewal time and only the
    /// written color is renewed, a sustained or unrenewed dark ring batch commits under slow ACKs, a disabled cabinet
    /// level never breaks a ring renewal, a fresh lit frame replaces an automatic ring blackout at the next command
    /// boundary, a strictly older report of a snapshot source is ignored, also after its newer report expired, an
    /// output worker whose address was retired by two handle changes is replaced, the output worker stops without
    /// blocking, the dashboard deadlines are exact and follow every capture, and center clicks saturate at 255. The
    /// driven cabinet light follows the game's level with exact ACKs and goes dark on expiry, pause and stop.
    /// </summary>
    static void VerifyAndroidUsbRecovery()
    {
        AndroidUsbStrandedBindingReopens();
        AndroidUsbOniimaiFirstBindAwaitsNeutral();
        AndroidUsbSilentHeldTouchNeverArms();
        AndroidUsbOfflineNeutralTouchNeverArms();
        AndroidUsbGapSeedsWithoutClick();
        AndroidUsbKeyStateReleasesLostKey();
        AndroidUsbKeyOverflowGoldenBatch();
        AndroidUsbFailedLedOpenRetries();
        AndroidUsbOniimaiWithoutLedBoard();
        AndroidUsbLightingExpiresByRenewal();
        AndroidUsbRingSlowAcksNeverCommitExpiredFrame();
        AndroidUsbRingNewerFrameNeverExtendsStagedColors();
        AndroidUsbRingCommandsCarryTheirAcks();
        AndroidUsbCabinetLightFollowsGameLevel();
        AndroidUsbCabinetLightBlacksOutWithTheRing();
        AndroidUsbCeilingCarriesRenewalTime();
        AndroidUsbCeilingRenewsOnlyWrittenColor();
        AndroidUsbRingSustainedBlackCommits();
        AndroidUsbRingDisabledCabinetNeverBreaksRenewal();
        AndroidUsbRingDarkBatchFinishes();
        AndroidUsbRingFreshLightReplacesAutomaticBlackout();
        AndroidUsbOutOfOrderNeutralNeverArms();
        AndroidUsbOlderSameSourceReportIgnored();
        AndroidUsbOlderNeutralAfterExpiryIgnored();
        AndroidUsbWorkerRecoversAfterTwoHandleChanges();
        AndroidUsbWorkerStopsWithoutBlocking();
        AndroidUsbDiagnosticsDeadlines();
        AndroidUsbCenterClicksSaturate();
    }

    /// <summary>
    /// Codex case: a held touch that goes silent is released by its expiry, but an expiry is no neutral report, so an
    /// IO4 press never clicks before touch reported neutral.
    /// </summary>
    static void AndroidUsbSilentHeldTouchNeverArms()
    {
        var c1 = 1L << AndroidControllerFrame.RawC1Index;
        var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 3, 10, OniimaiFixtures.TouchFrame(c1))
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 4, 10, OniimaiFixtures.Io4Report(0, false)),
            DriverRig.Binding, 10);
        rig.Apply(DriverRig.Open(), DriverRig.Binding, 511);
        Check(rig.Driver.GetDiagnostics(511).IsGated, "the expiry released touch but input stays gated");
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 5, 520, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 520);
        Check(rig.Input.ButtonClicks[0] == 0 && !rig.Input.ButtonStates[0],
            "an IO4 press never clicks while touch never reported neutral");
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 6, 530, OniimaiFixtures.TouchFrame(0))
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 7, 530, OniimaiFixtures.Io4Report(0, false)),
            DriverRig.Binding, 530);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 8, 540, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 540);
        Check(rig.Input.ButtonClicks[0] == 1, "after touch reported neutral the press clicks");
    }

    /// <summary>
    /// Codex round 3 case: touch reports neutral at 10 ms and then goes offline; IO4 first reports neutral at 2000 ms
    /// and is pressed at 2010 ms. Touch's neutral report is stale by then, so it never arms input: no click while touch
    /// is offline, and input arms once touch reports neutral again.
    /// </summary>
    static void AndroidUsbOfflineNeutralTouchNeverArms()
    {
        var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 3, 10, OniimaiFixtures.TouchFrame(0)),
            DriverRig.Binding, 10);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 4, 2000, OniimaiFixtures.Io4Report(0, false)),
            DriverRig.Binding, 2000);
        Check(rig.Driver.GetDiagnostics(2000).IsGated, "a neutral touch report from 10 ms never arms input at 2000 ms");
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 5, 2010, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 2010);
        Check(rig.Input.ButtonClicks[0] == 0 && !rig.Input.ButtonStates[0], "an IO4 press never clicks while touch is offline");
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 6, 2020, OniimaiFixtures.TouchFrame(0))
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 7, 2020, OniimaiFixtures.Io4Report(0, false)),
            DriverRig.Binding, 2020);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 8, 2030, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 2030);
        Check(rig.Input.ButtonClicks[0] == 1, "once touch reports neutral again the press clicks");
    }

    /// <summary>
    /// Codex case: the 96-byte batch Java writes for a 129-event key overflow, the cross-language golden vector,
    /// decodes to one key state record that seeds slot 5 held without a click in that batch.
    /// </summary>
    static void AndroidUsbKeyOverflowGoldenBatch()
    {
        var golden = OniimaiFixtures.FromHex(UsbFixtures.GoldenKeyStateBatchHex);
        var mask = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(mask, 1 << 5);
        var flags = AndroidUsbBatchFlags.Reset | AndroidUsbBatchFlags.InputOpen | AndroidUsbBatchFlags.RecordsDropped;
        var written = new AndroidUsbBatchWriter().Add(AndroidUsbRecordKind.KeyState, 255, 0, 129, 228, mask)
            .ToArray(flags, 0, 7, 3, 9, 6, 1000);
        Check(golden.Length == 96 && OniimaiFixtures.Same(written, golden), "the C# writer produces the golden key state batch");
        Check(AndroidUsbBatchCodec.TryReadHeader(golden, out var header) && header.Flags == flags && header.Attachment == 7
            && header.BindingGeneration == 3 && header.CutoffMs == 1000 && header.RecordCount == 1
            && header.BindingPlanId == 0, "golden key state header");
        var offset = AndroidUsbBatchCodec.FirstRecordOffset(golden);
        Check(AndroidUsbBatchCodec.TryReadRecord(golden, ref offset, out var record) && record.Kind == AndroidUsbRecordKind.KeyState
            && record.Slot == 255 && record.Sequence == 129 && record.CaptureMs == 228 && record.Payload.Length == 4
            && BinaryPrimitives.ReadInt32LittleEndian(record.Payload) == 1 << 5, "golden key state record");

        var keyboard = ArmedKeyboard();
        Check(AndroidUsbBatchDispatcher.Apply(keyboard.Driver, 3, keyboard.Input, golden, out _), "the golden batch applies");
        Check(keyboard.Input.ButtonStates[5] && !keyboard.Input.ButtonStates[2],
            "the recovery batch holds slot 5 and releases the lost key");
        Check(keyboard.Input.ButtonClicks[5] == 0, "slot 5 is seeded without a click");
    }

    /// <summary>Creates an armed keyboard-mode onii-mai rig that holds key slot 2.</summary>
    /// <returns>The rig.</returns>
    static DriverRig ArmedKeyboard()
    {
        var keyboard = new DriverRig(new GeneralAndroidUsbDriver(false, true));
        keyboard.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.TouchSlot, 1, 0, 0, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 1, 1, OniimaiFixtures.TouchFrame(0))
            .Add(AndroidUsbRecordKind.KeyEvent, 255, 0, 2, 2, new byte[] { 2, 1 }));
        return keyboard;
    }

    /// <summary>
    /// Codex case: an onii-mai controller without the LED CDC interfaces has only the ceiling HID output, which never
    /// stands in for the ring lighting.
    /// </summary>
    static void AndroidUsbOniimaiWithoutLedBoard()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var interfaces = UsbFixtures.OniimaiInterfaces(true).FindAll(i => i.Id != 5 && i.Id != 6);
        var attachment = java.Attach(new AndroidUsbDeviceDescriptor(1, "/dev/o", 3235, 33, "SEGA", "onii-mai controller",
            true, false, interfaces));
        device.OnPreUpdate();
        var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
        java.Stream(GeneralAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(GeneralAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
        device.OnPreUpdate();
        Check(device.Driver?.ProfileId == GeneralAndroidUsbProfile.ProfileId, "the LED-less controller binds as onii-mai");
        var colors = new Color[8];
        colors[0] = new Color(1, 0, 0);
        device.LedDevice.WriteLeds(colors, 0);
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(java.Writes(io4).Count > 0 && device.AcknowledgedWorker is null && !device.IsLedConnected,
            "with only the ceiling HID open and no ring worker, the lights are not connected");
    }

    /// <summary>
    /// Codex case: with valid 300 ms ACKs a red frame needs more than its one-second lifetime for its eight lamps and
    /// commit; it is never committed after it expired, and the ring ends dark.
    /// </summary>
    static void AndroidUsbRingSlowAcksNeverCommitExpiredFrame()
    {
        var rig = new LedRig { ReplyDelayMs = 300 };
        rig.Start();
        // The game renews red once, before the handshake ends, then stalls: the first render is red.
        var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
        rig.Session.SubmitFrame(red, rig.Now);
        var renewed = rig.Now;
        Check(rig.RunUntil(() => rig.Session.IsReady, 3000), "the slow board handshakes");
        rig.Run(6000);
        // The latest color written to each lamp since the last commit, which the commit shows.
        var pending = new int[32];
        var redLamps = 0;
        var staleCommit = -1L;
        for (var i = 0; i < rig.Transport.Packets.Count; i++)
        {
            var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
            if (body[3] == GeneralProtocol.LedSetColorCommand)
            {
                var rgb = (body[5] << 16) | (body[6] << 8) | body[7];
                pending[body[4]] = rgb;
                redLamps += rgb != 0 ? 1 : 0;
            }
            else if (body[3] == GeneralProtocol.LedCommitCommand)
            {
                if (Array.Exists(pending, rgb => rgb != 0) && rig.Transport.Times[i] >= renewed + GeneralLedSession.FreshnessMs)
                {
                    staleCommit = rig.Transport.Times[i];
                }
            }
        }
        Check(redLamps > 0, "the red frame's lamp commands were written");
        Check(staleCommit == -1, $"the expired red frame is never committed: commit at {staleCommit} ms");
        var dark = true;
        for (var i = 0; i < GeneralProtocol.RingLampCount; i++)
        {
            dark &= rig.Rgb(i) == 0;
        }
        Check(dark && rig.Last(GeneralProtocol.LedCommitCommand) is not null, "the ring ends dark and committed");
        Check(rig.Transport.SettledHandles.Count > 0, "acknowledged batches are declared settled");
    }

    /// <summary>
    /// Codex round 3 case: with 300 ms ACKs red is renewed at 0 ms and black is requested from 401 ms onward. The black
    /// renewals never extend the staged red batch: red is never committed after its own deadline, also not at
    /// 2701 ms, and the batch is replaced by the fresh black frame, which is committed.
    /// </summary>
    static void AndroidUsbRingNewerFrameNeverExtendsStagedColors()
    {
        var rig = new LedRig { ReplyDelayMs = 300 };
        rig.Start();
        var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
        rig.Session.SubmitFrame(red, rig.Now);
        var renewed = rig.Now;
        Check(rig.RunUntil(() => rig.Session.IsReady, 3000), "the slow board handshakes");
        rig.Run(401 - rig.Now);
        rig.Producer = new int[GeneralProtocol.LightingFrameLength];
        rig.Run(6000);
        var pending = new int[32];
        var redLamps = 0;
        var staleCommit = -1L;
        var darkCommit = -1L;
        var abortedAt = -1L;
        for (var i = 0; i < rig.Transport.Packets.Count; i++)
        {
            var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
            if (body[3] == GeneralProtocol.LedSetColorCommand)
            {
                var rgb = (body[5] << 16) | (body[6] << 8) | body[7];
                if (rgb == 0 && redLamps > 0 && abortedAt < 0)
                {
                    abortedAt = rig.Transport.Times[i];
                }
                pending[body[4]] = rgb;
                redLamps += rgb != 0 ? 1 : 0;
            }
            else if (body[3] == GeneralProtocol.LedCommitCommand)
            {
                var lit = Array.Exists(pending, rgb => rgb != 0);
                if (lit && rig.Transport.Times[i] >= renewed + GeneralLedSession.FreshnessMs)
                {
                    staleCommit = rig.Transport.Times[i];
                }
                if (!lit && darkCommit < 0)
                {
                    darkCommit = rig.Transport.Times[i];
                }
            }
        }
        Check(redLamps > 0, "the red batch was staged");
        Check(staleCommit == -1, $"black renewals never let the expired red batch commit: commit at {staleCommit} ms");
        Check(abortedAt >= renewed + GeneralLedSession.FreshnessMs && abortedAt < renewed + GeneralLedSession.FreshnessMs + 400,
            $"the red batch is abandoned at its own deadline: black staged at {abortedAt} ms");
        Check(darkCommit > abortedAt, $"the replacing black batch is committed: at {darkCommit} ms");
        for (var i = 0; i < GeneralProtocol.RingLampCount; i++)
        {
            Check(rig.Rgb(i) == 0, $"lamp {i} ends dark");
        }

        // Renewals of the staged colors themselves keep the batch fresh: a steadily renewed red frame is committed.
        var steady = new LedRig { ReplyDelayMs = 300, Producer = red };
        steady.Start();
        Check(steady.RunUntil(() => steady.Session.IsReady, 3000), "the second slow board handshakes");
        steady.Run(4000);
        Check(steady.Session.SentFrames > 0 && steady.Rgb(0) == 0xFF0000, "a renewed red batch commits red");
    }

    /// <summary>
    /// Codex round 3 case: every ring command the managed worker writes carries its exact acknowledgement, so Java's
    /// fence never takes an unrelated reply for it, and every settlement names the latest command written to the handle.
    /// </summary>
    static void AndroidUsbRingCommandsCarryTheirAcks()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => java.Cutoff, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
        var led = java.Open(GeneralAndroidUsbBinding.LedSlot);
        java.Stream(GeneralAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(GeneralAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
        device.OnPreUpdate();
        var worker = device.AcknowledgedWorker!;
        var colors = new Color[8];
        colors[0] = new Color(1, 0, 0);
        device.LedDevice.WriteLeds(colors, 0);
        device.OnPreUpdate();
        for (var i = 0; i < 80; i++)
        {
            java.Cutoff += 5;
            worker.Pump(0);
        }
        var commands = 0;
        var cabinetCommands = 0;
        var lastWrite = -1L;
        var settled = 0;
        foreach (var submit in java.Submits)
        {
            if (submit.Handle != led)
            {
                continue;
            }
            if (submit.Kind == (int)AndroidUsbSubmitKind.Settled)
            {
                Check(submit.Operation == lastWrite, "a settlement names the latest command written to the handle");
                settled++;
                continue;
            }
            if (!submit.IsWrite)
            {
                continue;
            }
            lastWrite = submit.Operation;
            var body = OniimaiFixtures.Decode(submit.Payload);
            var command = body[3];
            if (command == GeneralProtocol.LedSetColorCommand || command == GeneralProtocol.LedCommitCommand
                || command == GeneralProtocol.LedCabinetCommand)
            {
                Check(submit.Kind == (int)AndroidUsbSubmitKind.Command
                    && OniimaiFixtures.Same(submit.ExpectedReply, OniimaiFixtures.Ack(body[0], command, 1, 1, Array.Empty<byte>())),
                    $"command 0x{command:X2} carries its exact ACK");
                if (command == GeneralProtocol.LedCabinetCommand)
                {
                    cabinetCommands++;
                }
                else
                {
                    commands++;
                }
            }
            else
            {
                Check(submit.Kind == (int)AndroidUsbSubmitKind.Write && submit.ExpectedReply.Length == 0,
                    $"command 0x{command:X2}, whose reply carries data or never comes, is settled instead");
            }
        }
        Check(commands >= 9 && settled > 0, $"the ring frame's lamps and commit were written: {commands}, settled {settled}");
        Check(cabinetCommands > 0, "the driven cabinet level is written with its exact ACK");
    }

    /// <summary>
    /// Oniimai Deluxe hardware feedback: the shipped driver drives the cabinet (FET) light, so the game's cabinet
    /// brightness reaches the LED board as <c>0x39</c> with that level on all three FET outputs and its exact ACK, even
    /// while every ring lamp is black, and a frame that the game stops renewing turns it dark with
    /// <c>0x39 00 00 00</c>.
    /// </summary>
    static void AndroidUsbCabinetLightFollowsGameLevel()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => java.Cutoff, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
        var led = java.Open(GeneralAndroidUsbBinding.LedSlot);
        java.Stream(GeneralAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(GeneralAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
        device.OnPreUpdate();
        var worker = device.AcknowledgedWorker!;
        for (var i = 0; i < 40; i++)
        {
            java.Cutoff += 5;
            worker.Pump(0);
        }
        Check(worker.IsReady, "the LED board is ready");

        var from = java.Submits.Count;
        device.LedDevice.WriteLeds(new Color[GeneralProtocol.RingLampCount], 200);
        var renewedAt = java.Cutoff;
        device.OnPreUpdate();
        for (var i = 0; i < 20; i++)
        {
            java.Cutoff += 5;
            worker.Pump(0);
        }
        var lit = CabinetLevels(java, led, from);
        Check(lit.Count == 1 && lit[0] == 200,
            $"the cabinet level 200 is written once on all three FET outputs: {string.Join(",", lit)}");

        from = java.Submits.Count;
        java.Cutoff = renewedAt + GeneralLedSession.FreshnessMs + 100;
        for (var i = 0; i < 20; i++)
        {
            java.Cutoff += 5;
            worker.Pump(0);
        }
        var dark = CabinetLevels(java, led, from);
        Check(dark.Count == 1 && dark[0] == 0,
            $"an expired frame switches the cabinet light off: {string.Join(",", dark)}");
    }

    /// <summary>
    /// A driven cabinet light goes dark with the ring when the app pauses or the session stops, and resuming restores
    /// the game's level.
    /// </summary>
    static void AndroidUsbCabinetLightBlacksOutWithTheRing()
    {
        var red = 0xFF0000;
        var frame = new[] { red, red, red, red, red, red, red, red, 200 * 0x010101 };
        var rig = new LedRig { Producer = frame };
        rig.Session.Configure(100, 0, false, true);
        rig.Start();
        Check(rig.RunUntil(() => rig.Last(GeneralProtocol.LedCabinetCommand)?[4] == 200 && rig.Rgb(0) == red),
            "the cabinet light shows the game's level");
        var level = rig.Last(GeneralProtocol.LedCabinetCommand)!;
        Check(level[5] == 200 && level[6] == 200, "every FET output receives the level");
        rig.Session.SetForeground(false);
        Check(rig.RunUntil(() => rig.Last(GeneralProtocol.LedCabinetCommand)?[4] == 0 && rig.Rgb(0) == 0),
            "a pause switches the cabinet light off with the ring");
        rig.Session.SetForeground(true);
        Check(rig.RunUntil(() => rig.Last(GeneralProtocol.LedCabinetCommand)?[4] == 200),
            "resuming restores the cabinet level");
        rig.Session.Stop(rig.Now);
        Check(rig.RunUntil(() => rig.Last(GeneralProtocol.LedCabinetCommand)?[4] == 0 && rig.Rgb(7) == 0),
            "stopping switches the cabinet light off with the ring");
    }

    /// <summary>Returns the levels of the cabinet commands written to the LED handle from a submission index.</summary>
    /// <param name="java">The simulated Java transport.</param>
    /// <param name="led">The LED handle.</param>
    /// <param name="from">The first submission index to read.</param>
    /// <returns>
    /// The level of each cabinet command; a command with unequal FET outputs or without its exact ACK fails.
    /// </returns>
    static List<int> CabinetLevels(FakeJavaUsb java, long led, int from)
    {
        var levels = new List<int>();
        for (var i = from; i < java.Submits.Count; i++)
        {
            var submit = java.Submits[i];
            if (submit.Handle != led || !submit.IsWrite)
            {
                continue;
            }
            var body = OniimaiFixtures.Decode(submit.Payload);
            if (body[3] != GeneralProtocol.LedCabinetCommand)
            {
                continue;
            }
            var ack = OniimaiFixtures.Ack(body[0], body[3], 1, 1, Array.Empty<byte>());
            Check(submit.Kind == (int)AndroidUsbSubmitKind.Command && OniimaiFixtures.Same(submit.ExpectedReply, ack),
                "a cabinet command carries its exact ACK");
            Check(body[4] == body[5] && body[5] == body[6], "a cabinet command sets three equal FET outputs");
            levels.Add(body[4]);
        }
        return levels;
    }

    /// <summary>
    /// Codex round 3 case: a lit ceiling report carries its frame's game renewal time, so Java darkens it by the game's
    /// deadline however late it was written; black carries none.
    /// </summary>
    static void AndroidUsbCeilingCarriesRenewalTime()
    {
        // The frame was renewed at 0 ms, but the IO4 handle only opens at 700 ms: the report written then is 700 ms old.
        var rig = new CeilingRig { Handle = 0 };
        var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
        rig.Output.SubmitFrame(red, 0);
        rig.Run(700);
        rig.Handle = 1;
        rig.Run(GeneralCeilingOutput.FrameIntervalMs);
        Check(rig.Transport.Writes == 1 && rig.Transport.Rgb != 0, "the aged lit report is written");
        Check(rig.Transport.RenewedAt[0] == 0, "it carries the frame's renewal time, not the write time");
        rig.Run(GeneralCeilingOutput.FreshnessMs);
        Check(rig.Transport.Rgb == 0 && rig.Transport.RenewedAt[rig.Transport.RenewedAt.Count - 1] == -1,
            "black carries no renewal time");

        var driverRig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        driverRig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.Io4Slot, 2, 1, 0, Array.Empty<byte>()),
            DriverRig.Binding, 10);
        var colors = new Color[8];
        colors[0] = new Color(1, 0, 0);
        driverRig.Driver.SetLighting(colors, 0, 300);
        var sink = new RecordingSink();
        driverRig.Driver.FlushOutput(1000, sink);
        Check(sink.Payloads.Count == 1 && sink.FrameRenewals[0] == 300,
            "the driver submits the lit ceiling frame with its game renewal time: " + string.Join(",", sink.FrameRenewals));
    }

    /// <summary>
    /// Codex round 4 case: red is the only color submitted to the IO4 ceiling when black is requested between two write
    /// checks. The renewal of the black request must never renew the red still shown; black is written by the next
    /// check with its own renewal time, and only renewals of the written color are offered.
    /// </summary>
    static void AndroidUsbCeilingRenewsOnlyWrittenColor()
    {
        var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
        var black = new int[GeneralProtocol.LightingFrameLength];
        var output = new GeneralCeilingOutput();
        var transport = new FakeCeilingTransport();
        output.SubmitFrame(red, 0);
        output.Update(1, 0, transport);
        Check(transport.Writes == 1 && transport.Rgb == 0xFF0000, "red is written");
        Check(output.TryTakeRenewal(out var redRenewal) && redRenewal == 0, "the renewal of the written red is offered");
        output.SubmitFrame(black, 10);
        output.Update(1, 10, transport);
        Check(transport.Writes == 1, "black waits for the next write check");
        Check(!output.TryTakeRenewal(out _), "a black request never renews the red still shown");
        output.Update(1, GeneralCeilingOutput.FrameIntervalMs, transport);
        Check(transport.Writes == 2 && transport.Rgb == 0 && transport.RenewedAt[1] == 10,
            "black is written with its own renewal time");
        Check(output.TryTakeRenewal(out var blackRenewal) && blackRenewal == 10, "then black's renewal is offered");
        output.SubmitFrame(black, 20);
        Check(output.TryTakeRenewal(out var again) && again == 20, "a renewal of the written color is offered at once");
        output.SubmitFrame(red, 30);
        Check(!output.TryTakeRenewal(out _), "a red request never renews the black still shown");

        // The driver forwards no renewal for a color it has not submitted.
        var driverRig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        driverRig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.Io4Slot, 2, 1, 0, Array.Empty<byte>()),
            DriverRig.Binding, 10);
        var colors = new Color[8];
        colors[0] = new Color(1, 0, 0);
        driverRig.Driver.SetLighting(colors, 0, 300);
        var sink = new RecordingSink();
        driverRig.Driver.FlushOutput(1000, sink);
        Check(sink.Payloads.Count == 1 && sink.FrameRenewals[0] == 300, "the driver submits red renewed at 300 ms");
        driverRig.Driver.SetLighting(new Color[8], 0, 310);
        driverRig.Driver.FlushOutput(1010, sink);
        Check(sink.Payloads.Count == 1 && !sink.Renewals.Contains(310),
            "a black request before the next write check emits no renewal of red: " + string.Join(",", sink.Renewals));
        driverRig.Driver.FlushOutput(1000 + GeneralCeilingOutput.FrameIntervalMs, sink);
        Check(sink.Payloads.Count == 2 && sink.FrameRenewals[1] == 310, "black is submitted with its own renewal time");
    }

    /// <summary>
    /// Returns the ring lamp writes and the first dark commit in the packets a fake LED board received from an index on.
    /// </summary>
    /// <param name="rig">The rig.</param>
    /// <param name="from">The first packet index.</param>
    /// <param name="lamps">Receives the latest color written to each ring lamp.</param>
    /// <param name="darkCommitAt">Receives the time of the first commit that shows every ring lamp dark, or -1.</param>
    /// <returns>The number of lamp writes.</returns>
    static int RingWrites(LedRig rig, int from, int[] lamps, out long darkCommitAt)
    {
        var writes = 0;
        darkCommitAt = -1;
        Array.Fill(lamps, -1);
        for (var i = from; i < rig.Transport.Packets.Count; i++)
        {
            var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
            if (body[3] == GeneralProtocol.LedSetColorCommand)
            {
                lamps[body[4]] = (body[5] << 16) | (body[6] << 8) | body[7];
                writes++;
            }
            else if (body[3] == GeneralProtocol.LedCommitCommand && darkCommitAt < 0
                && Array.TrueForAll(lamps, rgb => rgb == 0))
            {
                darkCommitAt = rig.Transport.Times[i];
            }
        }
        return writes;
    }

    /// <summary>
    /// Codex round 4 case: with 300 ms ACKs the board shows red, then all eight lamps are requested black for 20 seconds
    /// while only the level of the disabled cabinet light changes. The dark batch must write lamps 0 to 7 once and
    /// commit, instead of restarting at every expiry.
    /// </summary>
    static void AndroidUsbRingSustainedBlackCommits()
    {
        var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
        var rig = new LedRig { ReplyDelayMs = 300, Producer = red };
        rig.Start();
        Check(rig.RunUntil(() => rig.Session.IsReady, 3000), "the slow board handshakes");
        Check(rig.RunUntil(() => rig.Session.SentFrames > 0, 10000) && rig.Rgb(7) == 0xFF0000, "the board shows red");
        var black = new int[GeneralProtocol.LightingFrameLength];
        var from = rig.Transport.Packets.Count;
        rig.Producer = black;
        for (var step = 0; step < 200; step++)
        {
            // The disabled cabinet brightness changes with every frame; the board never shows it.
            black[GeneralProtocol.RingLampCount] = (step % 255 + 1) * 0x010101;
            rig.Run(100);
        }
        var lamps = new int[GeneralProtocol.RingLampCount];
        var writes = RingWrites(rig, from, lamps, out var darkCommit);
        Check(writes == GeneralProtocol.RingLampCount, $"each lamp is written black once: {writes} lamp writes");
        Check(Array.TrueForAll(lamps, rgb => rgb == 0), "lamps 0 to 7 are all written black");
        Check(darkCommit > 0, "the dark batch is committed");
    }

    /// <summary>
    /// A renewal of the staged ring colors keeps a lit batch fresh with 300 ms ACKs although the level of the disabled
    /// cabinet light, which the board never shows, changes with every frame: red is committed without a restart.
    /// </summary>
    static void AndroidUsbRingDisabledCabinetNeverBreaksRenewal()
    {
        var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
        var rig = new LedRig { ReplyDelayMs = 300, Producer = red };
        rig.Start();
        Check(rig.RunUntil(() => rig.Session.IsReady, 3000), "the slow board handshakes");
        for (var step = 0; step < 60; step++)
        {
            red[GeneralProtocol.RingLampCount] = (step % 255 + 1) * 0x010101;
            rig.Run(100);
        }
        var lamps = new int[GeneralProtocol.RingLampCount];
        var writes = RingWrites(rig, 0, lamps, out _);
        Check(rig.Session.SentFrames > 0 && Array.TrueForAll(lamps, rgb => rgb == 0xFF0000),
            $"the renewed red batch commits red: {rig.Session.SentFrames} frames, {writes} writes, lamps {string.Join(",", lamps)}");
        Check(writes == GeneralProtocol.RingLampCount, $"without restarting: {writes} lamp writes");
    }

    /// <summary>
    /// A dark ring batch is the safe state: requested once and never renewed, it still finishes all eight lamps and its
    /// commit with 300 ms ACKs instead of restarting at its deadline; only a fresh frame that lights a lamp replaces it
    /// at its deadline.
    /// </summary>
    static void AndroidUsbRingDarkBatchFinishes()
    {
        var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
        var rig = new LedRig { ReplyDelayMs = 300, Producer = red };
        rig.Start();
        Check(rig.RunUntil(() => rig.Session.IsReady, 3000), "the slow board handshakes");
        Check(rig.RunUntil(() => rig.Session.SentFrames > 0, 10000), "the board shows red");
        rig.Producer = null;
        var from = rig.Transport.Packets.Count;
        rig.Session.SubmitFrame(new int[GeneralProtocol.LightingFrameLength], rig.Now);
        rig.Run(6000);
        var lamps = new int[GeneralProtocol.RingLampCount];
        var writes = RingWrites(rig, from, lamps, out var darkCommit);
        Check(writes == GeneralProtocol.RingLampCount && darkCommit > 0,
            $"the dark batch finishes without a restart: {writes} lamp writes, commit at {darkCommit} ms");

        // A fresh green frame requested while a dark batch is staged replaces it at the dark batch's deadline.
        var lit = new LedRig { ReplyDelayMs = 300, Producer = red };
        lit.Start();
        Check(lit.RunUntil(() => lit.Session.IsReady, 3000), "the second slow board handshakes");
        Check(lit.RunUntil(() => lit.Session.SentFrames > 0, 10000), "the second board shows red");
        lit.Producer = null;
        var litFrom = lit.Transport.Packets.Count;
        var darkAt = lit.Now;
        lit.Session.SubmitFrame(new int[GeneralProtocol.LightingFrameLength], darkAt);
        lit.Run(400);
        var green = new[] { 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0 };
        lit.Producer = green;
        lit.Run(6000);
        var greenAt = -1L;
        for (var i = litFrom; i < lit.Transport.Packets.Count && greenAt < 0; i++)
        {
            var body = OniimaiFixtures.Decode(lit.Transport.Packets[i]);
            if (body[3] == GeneralProtocol.LedSetColorCommand && body[6] == 0xFF)
            {
                greenAt = lit.Transport.Times[i];
            }
        }
        RingWrites(lit, litFrom, lamps, out var litDarkCommit);
        Check(litDarkCommit < 0, "the dark batch replaced by green never commits");
        Check(greenAt >= darkAt + GeneralLedSession.FreshnessMs && greenAt < darkAt + GeneralLedSession.FreshnessMs + 400,
            $"green replaces it at the dark batch's deadline: green staged at {greenAt} ms");
        for (var i = 0; i < GeneralProtocol.RingLampCount; i++)
        {
            Check(lit.Rgb(i) == 0x00FF00, $"lamp {i} ends green");
        }
    }

    /// <summary>
    /// Codex round 5 case: with 300 ms ACKs the board shows red, the game stops renewing it, and the automatic blackout
    /// of the expired red frame begins. Green is then renewed for 2,700 ms. The automatic blackout only stands in for a
    /// missing frame, so green replaces it at the next command boundary and is committed before anything dark is; once
    /// green expires as well the ring is blacked out and committed dark.
    /// </summary>
    static void AndroidUsbRingFreshLightReplacesAutomaticBlackout()
    {
        var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
        var green = new[] { 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0 };
        var rig = new LedRig { ReplyDelayMs = 300, Producer = red };
        rig.Start();
        Check(rig.RunUntil(() => rig.Session.IsReady, 3000), "the slow board handshakes");
        Check(rig.RunUntil(() => rig.Session.SentFrames > 0, 10000), "the board shows red");
        rig.Producer = null;
        var from = rig.Transport.Packets.Count;
        Check(rig.RunUntil(() => FirstLampWrite(rig, from, 0) >= 0, 3000), "the expired red frame is blacked out automatically");
        var blackAt = FirstLampWrite(rig, from, 0);
        rig.Producer = green;
        rig.Run(2700);
        rig.Producer = null;
        rig.Run(8000);
        var greenAt = FirstLampWrite(rig, from, 0x00FF00);
        var lamps = new int[GeneralProtocol.RingLampCount];
        var firstCommit = FirstCommit(rig, from, lamps);
        Check(greenAt >= blackAt + 1 && greenAt <= blackAt + rig.ReplyDelayMs + 1,
            $"green replaces the automatic blackout from {blackAt} ms at its next command boundary: {greenAt} ms");
        Check(firstCommit > greenAt, $"the first commit after red follows the green lamps: {firstCommit} ms");
        Check(Array.TrueForAll(lamps, rgb => rgb == 0x00FF00), "and commits green, not the interrupted blackout");
        RingWrites(rig, from, lamps, out var darkCommit);
        Check(darkCommit > firstCommit, $"the ring is committed dark only after green expired: {darkCommit} ms");
        for (var i = 0; i < GeneralProtocol.RingLampCount; i++)
        {
            Check(rig.Rgb(i) == 0, $"lamp {i} ends dark");
        }
    }

    /// <summary>Returns the time of the first ring lamp write of a color from a packet index on.</summary>
    /// <param name="rig">The rig.</param>
    /// <param name="from">The first packet index.</param>
    /// <param name="rgb">The packed color.</param>
    /// <returns>The write time, or -1.</returns>
    static long FirstLampWrite(LedRig rig, int from, int rgb)
    {
        for (var i = from; i < rig.Transport.Packets.Count; i++)
        {
            var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
            if (body[3] == GeneralProtocol.LedSetColorCommand && ((body[5] << 16) | (body[6] << 8) | body[7]) == rgb)
            {
                return rig.Transport.Times[i];
            }
        }
        return -1;
    }

    /// <summary>Returns the first commit from a packet index on and the lamp colors written before it.</summary>
    /// <param name="rig">The rig.</param>
    /// <param name="from">The first packet index.</param>
    /// <param name="lamps">Receives the latest color written to each ring lamp before the commit, or -1.</param>
    /// <returns>The commit time, or -1.</returns>
    static long FirstCommit(LedRig rig, int from, int[] lamps)
    {
        Array.Fill(lamps, -1);
        for (var i = from; i < rig.Transport.Packets.Count; i++)
        {
            var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
            if (body[3] == GeneralProtocol.LedSetColorCommand)
            {
                lamps[body[4]] = (body[5] << 16) | (body[6] << 8) | body[7];
            }
            else if (body[3] == GeneralProtocol.LedCommitCommand)
            {
                return rig.Transport.Times[i];
            }
        }
        return -1;
    }

    /// <summary>
    /// Codex round 4 case: an IO4 neutral report captured at 2000 ms is applied, then a touch neutral report captured at
    /// 10 ms arrives out of order. Arming judges it against the latest time observed, 2000 ms, so it never arms input,
    /// and an IO4 press at 2010 ms never clicks while touch is offline. The inclusive 500 ms boundary holds both in
    /// order and out of order.
    /// </summary>
    static void AndroidUsbOutOfOrderNeutralNeverArms()
    {
        Check(OutOfOrderClicks(10, false) == 0, "touch neutral at 10 ms after IO4 neutral at 2000 ms never arms input");
        Check(OutOfOrderClicks(10, true) == 0, "nor does it in the batch after the IO4 report");
        Check(OutOfOrderClicks(1500, false) == 1, "a touch neutral report 500 ms older than the IO4 report arms input");
        Check(OutOfOrderClicks(1499, false) == 0, "one 501 ms older never does");
        Check(InOrderClicks(1500) == 1, "in order, IO4 neutral 500 ms after touch neutral arms input");
        Check(InOrderClicks(1499) == 0, "in order, 501 ms after never does");
        // An older report of the same source moves neither its capture time nor its neutral time back.
        Check(SameSourceOutOfOrderClicks(10, out var buttonsUntil) == 0,
            "an IO4 neutral report captured at 10 ms, after its press at 2000 ms, is no fresh neutral report");
        Check(buttonsUntil == 2000 + AndroidUsbInputSources.StaleMs,
            $"the IO4 source stays valid from its latest capture at 2000 ms: until {buttonsUntil} ms");
    }

    /// <summary>
    /// Codex round 5 case: touch neutral at 1990 ms, IO4 held at 2000 ms, then an IO4 neutral report captured at 1999 ms,
    /// and IO4 held at 2010 ms. The strictly older neutral report is ignored entirely, so it neither releases IO4 nor
    /// arms input, and the press at 2010 ms never clicks. A neutral report captured in the same millisecond as the
    /// press still applies in order. Only snapshot sources ignore older reports: owned keys, which the driver
    /// accumulates from events in record order, apply their latest report whatever its capture time.
    /// </summary>
    static void AndroidUsbOlderSameSourceReportIgnored()
    {
        var clicks = SameSourceOutOfOrderClicks(1999, out var buttonsUntil);
        Check(clicks == 0, $"an IO4 neutral report captured 1 ms before the applied press never releases it or arms input: {clicks} clicks");
        Check(buttonsUntil == 2000 + AndroidUsbInputSources.StaleMs,
            $"the IO4 source stays valid from its latest capture at 2000 ms: until {buttonsUntil} ms");
        Check(SameSourceOutOfOrderClicks(2000, out _) == 1,
            "a neutral report captured in the same millisecond applies in order, so the later press clicks");
        Check(HeldAfterOlderRelease(true), "a snapshot source keeps its newer held state");
        Check(!HeldAfterOlderRelease(false), "an accumulated source applies the newer release");
    }

    /// <summary>
    /// Codex round 6 case: on an armed IO4 handle, a button held at 2000 ms expires at 2501 ms, then an IO4 neutral
    /// report captured at 1999 ms arrives, and the still-held button reports at 2510 ms. The expiry releases the button
    /// but keeps the ordering time of the press, so the older neutral report never opens the gate the expiry closed and
    /// the report at 2510 ms clicks nothing. A neutral report captured in the same millisecond as the press still
    /// applies.
    /// </summary>
    static void AndroidUsbOlderNeutralAfterExpiryIgnored()
    {
        var clicks = ExpiredOutOfOrderClicks(1999, out var pressClicks);
        Check(clicks == 0, $"an IO4 neutral report captured 1 ms before the expired press never opens the gate: {clicks} clicks");
        Check(pressClicks == 1, $"the armed press at 2000 ms clicked once: {pressClicks} clicks");
        Check(ExpiredOutOfOrderClicks(2000, out _) == 1,
            "a neutral report captured in the same millisecond as the expired press opens the gate in order");
    }

    /// <summary>Holds button 0 of one source at 2000 ms, then reports it released with a capture time of 1999 ms.</summary>
    /// <param name="snapshots">Whether the source reports snapshots.</param>
    /// <returns>Whether button 0 is held at the end of the batch.</returns>
    static bool HeldAfterOlderRelease(bool snapshots)
    {
        var input = new AndroidControllerInputState();
        var sources = new AndroidUsbInputSources(1, false);
        sources.Configure(0, false, false, snapshots);
        sources.Begin(input);
        sources.Report(input, 0, 0, 1, 2000);
        sources.Report(input, 0, 0, 0, 1999);
        sources.End(input, 2000);
        return input.ButtonStates[0];
    }

    /// <summary>Delivers IO4 neutral at 2000 ms, then an older touch neutral report, then an IO4 press at 2010 ms.</summary>
    /// <param name="touchAt">The capture time of the touch neutral report.</param>
    /// <param name="nextBatch">Whether the touch report comes in the batch after the IO4 report instead of the same one.</param>
    /// <returns>The number of clicks of the IO4 press.</returns>
    static int OutOfOrderClicks(long touchAt, bool nextBatch)
    {
        var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>()),
            DriverRig.Binding, 0);
        if (nextBatch)
        {
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 3, 2000, OniimaiFixtures.Io4Report(0, false)),
                DriverRig.Binding, 2000);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 4, touchAt, OniimaiFixtures.TouchFrame(0)),
                DriverRig.Binding, 2000);
        }
        else
        {
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 3, 2000, OniimaiFixtures.Io4Report(0, false))
                .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 4, touchAt, OniimaiFixtures.TouchFrame(0)),
                DriverRig.Binding, 2000);
        }
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 5, 2010, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 2010);
        return rig.Input.ButtonClicks[0];
    }

    /// <summary>
    /// Arms input with touch and IO4 neutral at 1990 ms, holds IO4 button 0 at 2000 ms, lets IO4 expire at the 2501 ms
    /// cutoff, then delivers an IO4 neutral report captured at a given time and an IO4 press at 2510 ms.
    /// </summary>
    /// <param name="neutralAt">The capture time of the IO4 neutral report delivered after the expiry.</param>
    /// <param name="pressClicks">Receives the number of clicks of the press at 2000 ms.</param>
    /// <returns>The number of clicks of the IO4 press at 2510 ms.</returns>
    static int ExpiredOutOfOrderClicks(long neutralAt, out int pressClicks)
    {
        var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>()),
            DriverRig.Binding, 0);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 3, 1990, OniimaiFixtures.TouchFrame(0))
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 4, 1990, OniimaiFixtures.Io4Report(0, false)),
            DriverRig.Binding, 1990);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 5, 2000, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 2000);
        pressClicks = rig.Input.ButtonClicks[0];
        // No IO4 report for more than StaleMs: the held button expires and the source waits for a neutral report.
        rig.Apply(DriverRig.Open(), DriverRig.Binding, 2001 + AndroidUsbInputSources.StaleMs);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 6, neutralAt, OniimaiFixtures.Io4Report(0, false)),
            DriverRig.Binding, 2505);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 7, 2510, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 2510);
        return rig.Input.ButtonClicks[0];
    }

    /// <summary>
    /// Delivers touch neutral at 1990 ms, an IO4 press at 2000 ms and then, out of order, an IO4 neutral report
    /// captured at or before 2000 ms, followed by an IO4 press at 2010 ms.
    /// </summary>
    /// <param name="neutralAt">The capture time of the IO4 neutral report.</param>
    /// <param name="buttonsUntilMs">Receives the IO4 deadline the diagnostics publish after the out-of-order report.</param>
    /// <returns>The number of clicks of the IO4 press at 2010 ms.</returns>
    static int SameSourceOutOfOrderClicks(long neutralAt, out long buttonsUntilMs)
    {
        var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>()),
            DriverRig.Binding, 0);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 3, 1990, OniimaiFixtures.TouchFrame(0))
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 4, 2000, OniimaiFixtures.Io4Report(1, false))
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 5, neutralAt, OniimaiFixtures.Io4Report(0, false)),
            DriverRig.Binding, 2000);
        buttonsUntilMs = rig.Driver.GetDiagnostics(2000).ButtonsUntilMs;
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 6, 2010, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 2010);
        return rig.Input.ButtonClicks[0];
    }

    /// <summary>Delivers touch neutral, then IO4 neutral at 2000 ms, then an IO4 press at 2010 ms, all in capture order.</summary>
    /// <param name="touchAt">The capture time of the touch neutral report.</param>
    /// <returns>The number of clicks of the IO4 press.</returns>
    static int InOrderClicks(long touchAt)
    {
        var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>()),
            DriverRig.Binding, 0);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 3, touchAt, OniimaiFixtures.TouchFrame(0))
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 4, 2000, OniimaiFixtures.Io4Report(0, false)),
            DriverRig.Binding, 2000);
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 5, 2010, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 2010);
        return rig.Input.ButtonClicks[0];
    }

    /// <summary>
    /// Codex case: two pause and resume handle changes happen before the LED worker runs again, so Java retired its

    /// address and the worker ends; the device replaces it from the newest handle, which then drives the ring.
    /// </summary>
    static void AndroidUsbWorkerRecoversAfterTwoHandleChanges()
    {
        var workerMs = 0L;
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => workerMs, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
        java.Open(GeneralAndroidUsbBinding.LedSlot);
        java.Stream(GeneralAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(GeneralAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
        device.OnPreUpdate();
        var first = device.AcknowledgedWorker!;
        for (var i = 0; i < 100 && !first.IsReady; i++)
        {
            workerMs += 5;
            first.Pump(0);
        }
        Check(first.IsReady, "the first LED handle is ready");

        java.SuspendLed();
        java.ResumeLed();
        java.SuspendLed();
        java.ResumeLed();
        var third = java.LedHandle;
        device.OnPreUpdate();
        first.Pump(0);
        Check(first.IsEnded, "the worker whose address Java retired ends");
        device.OnPreUpdate();
        var replacement = device.AcknowledgedWorker;
        Check(replacement is not null && !ReferenceEquals(replacement, first), "the ended worker is replaced");

        var red = new Color(1, 0, 0);
        device.LedDevice.WriteLeds(new[] { red, red, red, red, red, red, red, red }, 0);
        device.OnPreUpdate();
        for (var i = 0; i < 100; i++)
        {
            workerMs += 5;
            replacement!.Pump(0);
        }
        var commands = java.Commands(third);
        Check(replacement!.IsReady && commands.Contains(GeneralProtocol.LedSetColorCommand)
            && commands.Contains(GeneralProtocol.LedCommitCommand), "the replacement drives the ring on the third handle");
        device.OnPreUpdate();
        Check(device.IsLedConnected && java.Settles > 0, "the lights reconnect; acknowledged batches are declared settled");
    }

    /// <summary>A binding with no driver of this device is opened again; it never stays stranded.</summary>
    static void AndroidUsbStrandedBindingReopens()
    {
        var java = new FakeJavaUsb();
        var hid = UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3));
        var attachment = java.Attach(UsbFixtures.Maimoller("/dev/m", true, 0, hid));
        using (var first = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false))
        {
            first.OnPreUpdate();
            java.Bind(attachment, 0);
            first.OnPreUpdate();
            Check(first.Driver is not null && first.BindingGeneration == java.Binding, "the first device binds its driver");
        }

        // Java kept its binding (a live switch whose off and on raced, or a new managed instance) for a new device.
        var kept = java.Binding;
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var selections = java.Selections.Count;
        device.OnPreUpdate();
        Check(device.Driver is null && java.Selections.Count == selections + 1
            && java.Selections[java.Selections.Count - 1].Action == (int)AndroidUsbSelectionAction.Open
            && java.Selections[java.Selections.Count - 1].Attachment == attachment,
            "a device without a driver for the bound generation opens the bound attachment again");
        var handle = java.Bind(attachment, 0);
        device.OnPreUpdate();
        Check(device.Driver?.ProfileId == "dao" && device.BindingGeneration == java.Binding && java.Binding != kept,
            "Java's new generation binds the new device's driver");
        java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0x01));
        device.OnPreUpdate();
        Check(device.ButtonRing.ButtonClicks[0] == 1, "the rebound controller delivers input");

        // A generation that no pending plan of this device opened selects again at once instead of waiting.
        selections = java.Selections.Count;
        java.Bind(attachment, 0);
        device.OnPreUpdate();
        Check(device.Driver is null, "an unexpected generation leaves no driver of an older plan");
        device.OnPreUpdate();
        Check(java.Selections.Count == selections + 1
            && java.Selections[java.Selections.Count - 1].Action == (int)AndroidUsbSelectionAction.Open,
            "the device selects again for the unexpected generation");
        java.Bind(attachment, 0);
        device.OnPreUpdate();
        Check(device.Driver is not null && device.BindingGeneration == java.Binding, "and binds again");

        // A recreated Java session continues the catalogue revisions: a new revision is selected from again.
        java.Unbind();
        device.OnPreUpdate();
        selections = java.Selections.Count;
        java.Publish(FakeJavaUsb.WithAttachment(UsbFixtures.Maimoller("/dev/m", true, 0, hid), attachment + 10));
        device.OnPreUpdate();
        Check(java.Selections.Count == selections + 1 && java.Selections[java.Selections.Count - 1].Attachment == attachment + 10,
            "the first revision of a recreated session is selected from");
    }

    /// <summary>The first onii-mai binding awaits neutral through a bare reset; Dao keeps its bare-reset behavior.</summary>
    static void AndroidUsbOniimaiFirstBindAwaitsNeutral()
    {
        var c1 = 1L << AndroidControllerFrame.RawC1Index;
        var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.TouchSlot, 1, 1, 10, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.Opened, GeneralAndroidUsbBinding.Io4Slot, 2, 2, 10, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 3, 10, OniimaiFixtures.TouchFrame(c1)),
            DriverRig.Binding, 10);
        Check(!rig.Input.TouchStates[AndroidControllerFrame.RawC1Index] && rig.Input.TouchClicks[AndroidControllerFrame.RawC1Index] == 0,
            "a first bind with a bare RESET suppresses C1 held before IO4 reported");
        rig.Touch(1, 0, 20);
        rig.Touch(1, c1, 30);
        Check(rig.Input.TouchClicks[AndroidControllerFrame.RawC1Index] == 0 && rig.Driver.GetDiagnostics(30).IsGated,
            "a neutral touch stream alone does not arm input while IO4 has not reported");
        rig.Apply(DriverRig.Open(), w => w
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 4, 40, OniimaiFixtures.Io4Report(0, false))
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 5, 40, OniimaiFixtures.TouchFrame(0)),
            DriverRig.Binding, 40);
        Check(!rig.Driver.GetDiagnostics(40).IsGated, "both required streams neutral arm input");
        rig.Touch(1, c1, 50);
        Check(rig.Input.TouchClicks[AndroidControllerFrame.RawC1Index] == 1, "after arming C1 clicks once");

        // Maimoller keeps accepting the first report after a bare reset.
        var dao = new DriverRig(new DaoAndroidUsbDriver(1, 26));
        dao.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
            .Add(AndroidUsbRecordKind.Opened, DaoAndroidUsbBinding.HidSlot, 1, 1, 10, Array.Empty<byte>())
            .Add(AndroidUsbRecordKind.HidReport, DaoAndroidUsbBinding.HidSlot, 1, 2, 10, UsbFixtures.DaoReport(1, 0, 0x01)),
            DriverRig.Binding, 10);
        Check(dao.Input.ButtonStates[0] && dao.Input.ButtonClicks[0] == 1, "Dao's bare reset behavior is unchanged");
    }

    /// <summary>Lost records seed the held state from the first retained observation without a click.</summary>
    static void AndroidUsbGapSeedsWithoutClick()
    {
        var c1Index = AndroidControllerFrame.RawC1Index;
        var c1 = 1L << c1Index;
        var rig = DriverRig.ArmedOniimai();
        rig.Touch(1, 0, 10);
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.RecordsDropped), w => w
            .Add(AndroidUsbRecordKind.Gap, GeneralAndroidUsbBinding.TouchSlot, 1, 20, 11, new byte[] { 9, 0, 0, 0 })
            .Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 21, 12, OniimaiFixtures.TouchFrame(c1)),
            DriverRig.Binding, 12);
        Check(rig.Input.TouchStates[c1Index] && rig.Input.TouchClicks[c1Index] == 0,
            "neutral, gap, retained held C1: held without a click");
        rig.Touch(1, 0, 13);
        rig.Touch(1, c1, 14);
        Check(rig.Input.TouchClicks[c1Index] == 1, "edges count again after the seed");

        rig = DriverRig.ArmedOniimai();
        rig.Touch(1, 0, 10);
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.RecordsDropped), w => w
            .Add(AndroidUsbRecordKind.Gap, GeneralAndroidUsbBinding.TouchSlot, 1, 20, 11, new byte[] { 9, 0, 0, 0 }),
            DriverRig.Binding, 11);
        rig.Apply(DriverRig.Open(), DriverRig.Binding, 12);
        rig.Touch(1, c1, 13);
        Check(rig.Input.TouchStates[c1Index] && rig.Input.TouchClicks[c1Index] == 0,
            "neutral, gap, empty batch, held C1: the seed survives the empty batch, no click");

        rig = DriverRig.ArmedOniimai();
        rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.RecordsDropped), w => w
            .Add(AndroidUsbRecordKind.Gap, GeneralAndroidUsbBinding.Io4Slot, 2, 20, 11, new byte[] { 3, 0, 0, 0 })
            .Add(AndroidUsbRecordKind.HidReport, GeneralAndroidUsbBinding.Io4Slot, 2, 21, 12, OniimaiFixtures.Io4Report(1, false)),
            DriverRig.Binding, 12);
        Check(rig.Input.ButtonStates[0] && rig.Input.ButtonClicks[0] == 0, "an IO4 gap seeds a held button without a click");
    }

    /// <summary>
    /// The authoritative key state after a key overflow releases a key whose release was lost and seeds a key pressed
    /// meanwhile as held without a click, already in the recovery batch.
    /// </summary>
    static void AndroidUsbKeyStateReleasesLostKey()
    {
        var keyboard = ArmedKeyboard();
        Check(keyboard.Input.ButtonStates[2], "a key is held");
        var mask = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(mask, 1 << 5);
        keyboard.Apply(DriverRig.Open(AndroidUsbBatchFlags.RecordsDropped), w => w
            .Add(AndroidUsbRecordKind.KeyState, 255, 0, 3, 3, mask));
        Check(!keyboard.Input.ButtonStates[2] && keyboard.Input.ButtonStates[5],
            "the key state after an overflow releases the key whose key-up was dropped");
        Check(keyboard.Input.ButtonClicks[5] == 0, "the recovered key is held without a click in the recovery batch");
        keyboard.Apply(DriverRig.Open(), DriverRig.Binding, 2000);
        Check(!keyboard.Input.ButtonStates[2] && keyboard.Input.ButtonStates[5], "two seconds later it is still released");
    }

    /// <summary>A failed first open of the LED port is retried on the backoff; only the ring session lights the lamps.</summary>
    static void AndroidUsbFailedLedOpenRetries()
    {
        var java = new FakeJavaUsb();
        var workerMs = 0L;
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => workerMs, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
        var failed = java.FailOpen(GeneralAndroidUsbBinding.LedSlot);
        java.Stream(GeneralAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(GeneralAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
        java.FailReopens = 1;
        java.ReopenClock = () => workerMs;
        device.OnPreUpdate();
        var worker = device.AcknowledgedWorker;
        Check(worker is not null, "a failed first open of the LED port still starts its worker");

        var colors = new Color[8];
        colors[0] = new Color(1, 0, 0);
        device.LedDevice.WriteLeds(colors, 0);
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(java.Writes(io4).Count > 0 && !device.IsLedConnected,
            "with only the ceiling HID open, the lights are not connected");

        for (var i = 0; i < 4000 && !worker!.IsReady; i++)
        {
            workerMs += 5;
            worker.Pump(0);
        }
        Check(worker!.IsReady && java.ReopenTimes.Count == 2, "the LED port opens on the second retry");
        Check(java.ReopenTimes[1] - java.ReopenTimes[0] >= 1000, "the retry waits for the one-second backoff");
        Check(java.StaleReopens == 0 && java.Submits.Exists(s => s.Kind == (int)AndroidUsbSubmitKind.Open && s.Handle == failed),
            "the first retry names the failed incarnation, the next one the newest");
        device.OnPreUpdate();
        Check(device.IsLedConnected, "the ready ring session reports the lights connected");
    }

    /// <summary>The ring expires by the game's renewal time; the ceiling renews Java's frame lifetime.</summary>
    static void AndroidUsbLightingExpiresByRenewal()
    {
        var java = new FakeJavaUsb();
        var clock = 0f;
        // The worker clock is Java's, so frame ages read directly.
        using var device = new AndroidUsbControllerDevice(java, () => clock, () => false, null, () => java.Cutoff, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        var plan = AndroidUsbJson.Parse(java.Selections[0].Json);
        var io4Plan = AndroidUsbJson.Array(plan, "channels")[1];
        Check(AndroidUsbJson.Int32(io4Plan, "frameLifetimeMs") == 1000, "the ceiling channel asks Java for a one-second lifetime");
        var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
        var led = java.Open(GeneralAndroidUsbBinding.LedSlot);
        java.Stream(GeneralAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(GeneralAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
        device.OnPreUpdate();
        var worker = device.AcknowledgedWorker!;
        for (var i = 0; i < 40; i++)
        {
            java.Cutoff += 5;
            worker.Pump(0);
        }
        Check(worker.IsReady, "the LED board is ready and shows a dark frame");

        // The game renews red once, then Unity stalls; the worker first runs about three seconds later.
        var colors = new Color[8];
        colors[0] = new Color(1, 0, 0);
        var ceilingWrites = java.Writes(io4).Count;
        device.LedDevice.WriteLeds(colors, 0);
        var renewedAt = java.Cutoff;
        device.OnPreUpdate();
        var renewals = java.Submits.FindAll(s => s.Kind == (int)AndroidUsbSubmitKind.Renew && s.Handle == io4);
        Check(java.Writes(io4).Count == ceilingWrites + 1 && renewals.Count == 1
            && BinaryPrimitives.ReadInt64LittleEndian(renewals[0].Payload) == renewedAt,
            "the ceiling writes the color and renews Java's lifetime with the game's renewal time");
        var before = java.Commands(led).FindAll(c => c == GeneralProtocol.LedSetColorCommand).Count;
        java.Cutoff = renewedAt + (4000 - 1016);
        for (var i = 0; i < 20; i++)
        {
            java.Cutoff += 5;
            worker.Pump(0);
        }
        Check(java.Commands(led).FindAll(c => c == GeneralProtocol.LedSetColorCommand).Count == before,
            "a frame renewed at 1016 ms that the worker sees at 4000 ms is shown dark, never red");

        // A fresh renewal lights the ring at once.
        colors[0] = new Color(0, 1, 0);
        device.LedDevice.WriteLeds(colors, 0);
        device.OnPreUpdate();
        for (var i = 0; i < 20; i++)
        {
            java.Cutoff += 5;
            worker.Pump(0);
        }
        Check(java.Commands(led).FindAll(c => c == GeneralProtocol.LedSetColorCommand).Count > before,
            "a fresh renewal is rendered");

        // A steady color is renewed in Java without writing it again.
        var writes = java.Writes(io4).Count;
        clock += AndroidUsbControllerDevice.LightingRenewalInterval + .01f;
        device.OnPreUpdate();
        device.OnPreUpdate();
        Check(java.Writes(io4).Count == writes
            && java.Submits.FindAll(s => s.Kind == (int)AndroidUsbSubmitKind.Renew && s.Handle == io4).Count >= 3,
            "a steady ceiling color is renewed without another write");
    }

    /// <summary>Stopping the output worker never blocks, even while it waits in Java; the thread exits and detaches.</summary>
    static void AndroidUsbWorkerStopsWithoutBlocking()
    {
        foreach (var opened in new[] { true, false })
        {
            var java = new BlockingUsb();
            var worker = new AndroidUsbAcknowledgedWorker(java, 5, GeneralAndroidUsbBinding.LedSlot, 21, opened,
                new GeneralAndroidUsbDriver(true, false), null, true);
            var place = opened ? "waitUsbIo" : "a synchronous reopen";
            Check(java.Blocked.Wait(2000), "the worker blocks in " + place);
            var watch = Stopwatch.StartNew();
            worker.Dispose();
            var elapsed = watch.Elapsed.TotalMilliseconds;
            Check(elapsed < 10, $"stopping returns at once while the worker blocks in {place}: {elapsed:0.###} ms");
            var calls = java.Calls;
            java.Release.Set();
            Check(java.Detached.Wait(2000) && SpinWait.SpinUntil(() => worker.IsExited, 2000),
                "the worker thread leaves and detaches from the JVM");
            Check(java.Calls == calls, "no Java call follows the stop");
        }
    }

    /// <summary>Each source is published with its capture time plus 500 ms, inclusive.</summary>
    static void AndroidUsbDiagnosticsDeadlines()
    {
        var java = new FakeJavaUsb();
        using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
        var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        device.OnPreUpdate();
        var touch = java.Bind(attachment, GeneralAndroidUsbBinding.TouchSlot);
        var io4 = java.Open(GeneralAndroidUsbBinding.Io4Slot);
        java.Open(GeneralAndroidUsbBinding.LedSlot);
        java.Stream(GeneralAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
        java.Hid(GeneralAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
        device.OnPreUpdate();
        java.Cutoff = 1500;
        java.Dashboard = 7;
        java.Stream(GeneralAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(1L << 3));
        java.Hid(GeneralAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(1, false));
        device.OnPreUpdate();
        var published = java.LastDiagnostics!;
        Check(published.TouchUntil == 2000 && published.ButtonsUntil == 2000,
            "a touch captured at 1500 ms is valid through 2000 ms, not 2500 ms");
        var count = java.Diagnostics.Count;
        device.OnPreUpdate();
        Check(java.Diagnostics.Count == count, "an unchanged deadline is not published again");
        java.Cutoff = 1800;
        java.Stream(GeneralAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(1L << 3));
        device.OnPreUpdate();
        Check(java.Diagnostics.Count == count + 1 && java.LastDiagnostics!.TouchUntil == 2300
            && java.LastDiagnostics.ButtonsUntil == 2000,
            "a newer capture moves the touch deadline before the published one lapses; IO4 keeps its own");

        // Codex case: captures at 1500 and 1600 ms with the same held mask move the deadline from 2000 to 2100 ms, and
        // the dashboard follows at once, so a later Unity stall cannot expire it early.
        var moving = new FakeJavaUsb();
        using var follower = new AndroidUsbControllerDevice(moving, () => 0f, () => false, null, null, false);
        var bound = moving.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
        follower.OnPreUpdate();
        var stream = moving.Bind(bound, GeneralAndroidUsbBinding.TouchSlot);
        var board = moving.Open(GeneralAndroidUsbBinding.Io4Slot);
        moving.Stream(GeneralAndroidUsbBinding.TouchSlot, stream, OniimaiFixtures.TouchFrame(0));
        moving.Hid(GeneralAndroidUsbBinding.Io4Slot, board, OniimaiFixtures.Io4Report(0, false));
        follower.OnPreUpdate();
        moving.Cutoff = 1500;
        moving.Dashboard = 7;
        moving.Stream(GeneralAndroidUsbBinding.TouchSlot, stream, OniimaiFixtures.TouchFrame(1L << 3));
        follower.OnPreUpdate();
        Check(moving.LastDiagnostics!.TouchUntil == 2000, "the capture at 1500 ms is published through 2000 ms");
        moving.Cutoff = 1600;
        moving.Stream(GeneralAndroidUsbBinding.TouchSlot, stream, OniimaiFixtures.TouchFrame(1L << 3));
        follower.OnPreUpdate();
        Check(moving.LastDiagnostics!.TouchUntil == 2100, "the same mask captured at 1600 ms publishes 2100 ms");
    }

    /// <summary>The published center click count saturates at 255.</summary>
    static void AndroidUsbCenterClicksSaturate()
    {
        foreach (var (taps, expected) in new[] { (2, 2), (255, 255), (256, 255), (300, 255) })
        {
            var rig = DriverRig.ArmedOniimai();
            rig.Apply(DriverRig.Open(), w =>
            {
                for (var i = 0; i < taps; i++)
                {
                    var c = i % 2 == 0 ? AndroidControllerFrame.RawC1Index : AndroidControllerFrame.RawC2Index;
                    w.Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 2 * i + 10, 5,
                        OniimaiFixtures.TouchFrame(1L << c));
                    w.Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, 1, 2 * i + 11, 5,
                        OniimaiFixtures.TouchFrame(0));
                }
            }, DriverRig.Binding, 5);
            Check(rig.Input.TouchClicks[AndroidControllerFrame.RawC1Index] == expected,
                $"{taps} center taps publish {expected} clicks");
        }
    }

    /// <summary>A Java transport whose wait or reopen blocks until released, recording every call after a stop.</summary>
    sealed class BlockingUsb : IAndroidUsbControllerTransport
    {
        /// <summary>The number of Java calls.</summary>
        private int _calls;

        /// <summary>Gets the event set once the worker blocks in Java.</summary>
        internal ManualResetEventSlim Blocked { get; } = new();
        /// <summary>Gets the event that ends the blocking call.</summary>
        internal ManualResetEventSlim Release { get; } = new();
        /// <summary>Gets the event set when the worker detached.</summary>
        internal ManualResetEventSlim Detached { get; } = new();
        /// <summary>Gets the number of Java calls.</summary>
        internal int Calls => Volatile.Read(ref _calls);

        /// <inheritdoc/>
        public void SetEnabled(bool enabled, string? candidateRulesJson)
        {
        }

        /// <inheritdoc/>
        public sbyte[]? PollUsb()
        {
            return null;
        }

        /// <inheritdoc/>
        public string? UsbDescriptors(long revision)
        {
            return null;
        }

        /// <inheritdoc/>
        public bool SelectUsb(long revision, long attachment, int action, string planJson)
        {
            return false;
        }

        /// <inheritdoc/>
        public bool SubmitUsb(long binding, long handle, long operation, int kind, sbyte[] payload)
        {
            Interlocked.Increment(ref _calls);
            if (kind == (int)AndroidUsbSubmitKind.Open)
            {
                Block();
            }
            return true;
        }

        /// <inheritdoc/>
        public sbyte[]? WaitUsbIo(long binding, long handle, int timeoutMs)
        {
            Interlocked.Increment(ref _calls);
            Block();
            return Array.Empty<sbyte>();
        }

        /// <inheritdoc/>
        public bool FailUsbChannel(long binding, long handle)
        {
            Interlocked.Increment(ref _calls);
            return true;
        }

        /// <inheritdoc/>
        public void PublishDiagnostics(long dashboard, long binding, long touch34, int buttons12, int flags, int status,
                                       long touchUntilMs, long buttonsUntilMs)
        {
        }

        /// <inheritdoc/>
        public void SetTextInputFocused(bool focused)
        {
        }

        /// <inheritdoc/>
        public void AttachWorkerThread()
        {
        }

        /// <inheritdoc/>
        public void DetachWorkerThread()
        {
            Detached.Set();
        }

        /// <summary>Blocks like a slow Java call until the test releases it.</summary>
        private void Block()
        {
            Blocked.Set();
            Release.Wait(5000);
        }
    }
}
