#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using NUnit.Framework;
using UnityEngine;

namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies the session handoff and recovery paths of the Android USB controller on the simulated Java transport: a
    /// binding Java kept for an earlier managed consumer is opened again instead of stranding the new device, the first
    /// onii-mai binding awaits neutral through a bare reset while Dao keeps its behavior, a held touch that only
    /// expired never arms input, nor does a neutral touch report that went stale or arrived out of order with an older
    /// capture time, lost records seed the held state
    /// without a click, a key overflow, also the golden batch Java writes for it, releases a lost key and seeds a new
    /// one without a click, a failed first open of the LED port is retried and only the ring session reports the lights
    /// connected, also when the LED board is absent, the ring and ceiling expire by the game's renewal time, slow ACKs
    /// never commit an expired frame, also not when a newer frame of other colors was renewed meanwhile, ring commands
    /// carry their exact ACKs and settlements name their latest command, a lit ceiling report carries its game renewal
    /// time and only the written color is renewed, a sustained or unrenewed dark ring batch commits under slow ACKs, a
    /// disabled cabinet level never breaks a ring renewal, a fresh lit frame replaces an automatic ring blackout at the
    /// next command boundary, a strictly older report of a snapshot source is ignored, also after its newer report
    /// expired, an output worker whose address
    /// was retired by two handle changes is replaced, the output worker stops without blocking, the dashboard deadlines
    /// are exact and follow every capture, and center clicks saturate at 255. The driven cabinet light follows the
    /// game's level with exact ACKs and goes dark on expiry, pause and stop.
    /// </summary>
    public class AndroidUsbRecoveryTests
    {
        /// <summary>A device without a driver for the bound generation opens the bound attachment again.</summary>
        [Test]
        public void StrandedBinding_IsOpenedAgain()
        {
            var java = new FakeJavaUsbTransport();
            var hid = UsbFixtures.Hid(0, null, UsbFixtures.DaoLayout(true), UsbFixtures.In(3), UsbFixtures.Out(3));
            var attachment = java.Attach(UsbFixtures.Maimoller("/dev/m", true, 0, hid));
            using (var first = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false))
            {
                first.OnPreUpdate();
                java.Bind(attachment, 0);
                first.OnPreUpdate();
                Assert.That(first.Driver, Is.Not.Null, "the first device binds its driver");
            }

            var kept = java.Binding;
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var selections = java.Selections.Count;
            device.OnPreUpdate();
            Assert.That(java.Selections.Count, Is.EqualTo(selections + 1), "the bound attachment is opened again");
            Assert.That(java.Selections[java.Selections.Count - 1].Action, Is.EqualTo((int)AndroidUsbSelectionAction.Open));
            var handle = java.Bind(attachment, 0);
            device.OnPreUpdate();
            Assert.That(device.Driver?.ProfileId, Is.EqualTo("maimoller"));
            Assert.That(device.BindingGeneration, Is.EqualTo(java.Binding).And.Not.EqualTo(kept),
                "Java's new generation binds the new device's driver");
            java.Hid(0, handle, UsbFixtures.DaoReport(1, 0, 0x01));
            device.OnPreUpdate();
            Assert.That(device.ButtonRing.ButtonClicks[0], Is.EqualTo(1), "the rebound controller delivers input");

            // A generation no pending plan of this device opened selects again at once.
            selections = java.Selections.Count;
            java.Bind(attachment, 0);
            device.OnPreUpdate();
            device.OnPreUpdate();
            Assert.That(java.Selections.Count, Is.EqualTo(selections + 1), "an unexpected generation selects again");
            java.Bind(attachment, 0);
            device.OnPreUpdate();
            Assert.That(device.Driver, Is.Not.Null, "and binds again");
        }

        /// <summary>The first onii-mai binding awaits neutral through a bare reset; Dao keeps its bare-reset behavior.</summary>
        [Test]
        public void OniimaiFirstBind_BareResetAwaitsNeutral()
        {
            var c1Index = AndroidControllerFrame.RawC1Index;
            var c1 = 1L << c1Index;
            var rig = new DriverRig(new OniimaiAndroidUsbDriver(true, false));
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.TouchSlot, 1, 1, 10, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.Io4Slot, 2, 2, 10, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 3, 10, OniimaiFixtures.TouchFrame(c1)),
                DriverRig.Binding, 10);
            rig.Touch(1, 0, 20);
            rig.Touch(1, c1, 30);
            Assert.That(rig.Input.TouchClicks[c1Index], Is.EqualTo(0), "no click before IO4 reported neutral");
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 4, 40, OniimaiFixtures.Io4Report(0, false))
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 5, 40, OniimaiFixtures.TouchFrame(0)),
                DriverRig.Binding, 40);
            rig.Touch(1, c1, 50);
            Assert.That(rig.Input.TouchClicks[c1Index], Is.EqualTo(1), "after both streams were neutral C1 clicks once");

            var dao = new DriverRig(new MaimollerAndroidUsbDriver(1, 26));
            dao.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, MaimollerAndroidUsbBinding.HidSlot, 1, 1, 10, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.HidReport, MaimollerAndroidUsbBinding.HidSlot, 1, 2, 10, UsbFixtures.DaoReport(1, 0, 0x01)),
                DriverRig.Binding, 10);
            Assert.That(dao.Input.ButtonClicks[0], Is.EqualTo(1), "Dao's bare reset behavior is unchanged");
        }

        /// <summary>Lost records seed the held state from the first retained observation without a click.</summary>
        [Test]
        public void Gap_SeedsHeldStateWithoutClick()
        {
            var c1Index = AndroidControllerFrame.RawC1Index;
            var c1 = 1L << c1Index;
            var rig = DriverRig.ArmedOniimai();
            rig.Touch(1, 0, 10);
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.RecordsDropped), w => w
                .Add(AndroidUsbRecordKind.Gap, OniimaiAndroidUsbBinding.TouchSlot, 1, 20, 11, new byte[] { 9, 0, 0, 0 })
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 21, 12, OniimaiFixtures.TouchFrame(c1)),
                DriverRig.Binding, 12);
            Assert.That(rig.Input.TouchStates[c1Index] && rig.Input.TouchClicks[c1Index] == 0, Is.True,
                "neutral, gap, retained held C1: held without a click");

            rig = DriverRig.ArmedOniimai();
            rig.Touch(1, 0, 10);
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.RecordsDropped), w => w
                .Add(AndroidUsbRecordKind.Gap, OniimaiAndroidUsbBinding.TouchSlot, 1, 20, 11, new byte[] { 9, 0, 0, 0 }),
                DriverRig.Binding, 11);
            rig.Apply(DriverRig.Open(), DriverRig.Binding, 12);
            rig.Touch(1, c1, 13);
            Assert.That(rig.Input.TouchStates[c1Index] && rig.Input.TouchClicks[c1Index] == 0, Is.True,
                "the seed survives an empty batch");
        }

        /// <summary>
        /// The key state after a key overflow releases a key whose key-up was dropped and seeds a key pressed meanwhile
        /// as held without a click, already in the recovery batch.
        /// </summary>
        [Test]
        public void KeyState_ReleasesLostKeyUp()
        {
            var keyboard = ArmedKeyboard();
            Assert.That(keyboard.Input.ButtonStates[2], Is.True, "a key is held");
            var mask = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(mask, 1 << 5);
            keyboard.Apply(DriverRig.Open(AndroidUsbBatchFlags.RecordsDropped), w => w
                .Add(AndroidUsbRecordKind.KeyState, 255, 0, 3, 3, mask));
            Assert.That(!keyboard.Input.ButtonStates[2] && keyboard.Input.ButtonStates[5], Is.True,
                "the recovery batch releases the lost key and holds the new one");
            Assert.That(keyboard.Input.ButtonClicks[5], Is.EqualTo(0), "the recovered key never clicks");
            keyboard.Apply(DriverRig.Open(), DriverRig.Binding, 2000);
            Assert.That(!keyboard.Input.ButtonStates[2] && keyboard.Input.ButtonStates[5], Is.True,
                "the authoritative key state lasts");
        }

        /// <summary>
        /// Codex case: the 88-byte batch Java writes for a 129-event key overflow, the cross-language golden vector,
        /// decodes to one key state record that seeds slot 5 held without a click in that batch.
        /// </summary>
        [Test]
        public void KeyOverflow_GoldenBatchSeedsWithoutClick()
        {
            var golden = OniimaiFixtures.FromHex(UsbFixtures.GoldenKeyStateBatchHex);
            var mask = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(mask, 1 << 5);
            var flags = AndroidUsbBatchFlags.Reset | AndroidUsbBatchFlags.InputOpen | AndroidUsbBatchFlags.RecordsDropped;
            var written = new AndroidUsbBatchWriter().Add(AndroidUsbRecordKind.KeyState, 255, 0, 129, 228, mask)
                .ToArray(flags, 0, 7, 3, 9, 6, 1000);
            Assert.That(golden, Has.Length.EqualTo(88));
            Assert.That(OniimaiFixtures.Same(written, golden), Is.True, "the C# writer produces the golden bytes");
            Assert.That(AndroidUsbBatchCodec.TryReadHeader(golden, out var header), Is.True);
            Assert.That(header.Flags == flags && header.Attachment == 7 && header.BindingGeneration == 3
                && header.CutoffMs == 1000 && header.RecordCount == 1, Is.True, "golden header fields");
            var offset = AndroidUsbBatchCodec.FirstRecordOffset(golden);
            Assert.That(AndroidUsbBatchCodec.TryReadRecord(golden, ref offset, out var record)
                && record.Kind == AndroidUsbRecordKind.KeyState && record.Slot == 255 && record.Sequence == 129
                && record.CaptureMs == 228 && record.Payload.Length == 4
                && BinaryPrimitives.ReadInt32LittleEndian(record.Payload) == 1 << 5, Is.True, "golden key state record");

            var keyboard = ArmedKeyboard();
            Assert.That(AndroidUsbBatchDispatcher.Apply(keyboard.Driver, 3, keyboard.Input, golden, out _), Is.True);
            Assert.That(keyboard.Input.ButtonStates[5] && !keyboard.Input.ButtonStates[2], Is.True,
                "the recovery batch holds slot 5 and releases the lost key");
            Assert.That(keyboard.Input.ButtonClicks[5], Is.EqualTo(0), "slot 5 is seeded without a click");
        }

        /// <summary>
        /// Codex case: a held touch that goes silent is released by its expiry, but an expiry is no neutral report, so
        /// an IO4 press never clicks before touch reported neutral.
        /// </summary>
        [Test]
        public void OniimaiNeutralGate_SilentHeldTouchNeverArms()
        {
            var c1 = 1L << AndroidControllerFrame.RawC1Index;
            var rig = new DriverRig(new OniimaiAndroidUsbDriver(true, false));
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 3, 10, OniimaiFixtures.TouchFrame(c1))
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 4, 10, OniimaiFixtures.Io4Report(0, false)),
                DriverRig.Binding, 10);
            rig.Apply(DriverRig.Open(), DriverRig.Binding, 511);
            Assert.That(rig.Driver.GetDiagnostics(511).IsGated, Is.True, "the expiry released touch but input stays gated");
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 5, 520, OniimaiFixtures.Io4Report(1, false)),
                DriverRig.Binding, 520);
            Assert.That(rig.Input.ButtonClicks[0], Is.EqualTo(0), "no click while touch never reported neutral");
            Assert.That(rig.Input.ButtonStates[0], Is.False);

            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 6, 530, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 7, 530, OniimaiFixtures.Io4Report(0, false)),
                DriverRig.Binding, 530);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 8, 540, OniimaiFixtures.Io4Report(1, false)),
                DriverRig.Binding, 540);
            Assert.That(rig.Input.ButtonClicks[0], Is.EqualTo(1), "after touch reported neutral the press clicks");
        }

        /// <summary>
        /// Codex round 3 case: touch reports neutral at 10 ms and then goes offline; IO4 first reports neutral at
        /// 2000 ms and is pressed at 2010 ms. Touch's neutral report is stale by then, so it never arms input: no click
        /// while touch is offline, and input arms once touch reports neutral again.
        /// </summary>
        [Test]
        public void OniimaiNeutralGate_StaleNeutralTouchNeverArms()
        {
            var rig = new DriverRig(new OniimaiAndroidUsbDriver(true, false));
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 3, 10, OniimaiFixtures.TouchFrame(0)),
                DriverRig.Binding, 10);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 4, 2000, OniimaiFixtures.Io4Report(0, false)),
                DriverRig.Binding, 2000);
            Assert.That(rig.Driver.GetDiagnostics(2000).IsGated, Is.True,
                "a neutral touch report from 10 ms never arms input at 2000 ms");
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 5, 2010, OniimaiFixtures.Io4Report(1, false)),
                DriverRig.Binding, 2010);
            Assert.That(rig.Input.ButtonClicks[0], Is.EqualTo(0), "an IO4 press never clicks while touch is offline");
            Assert.That(rig.Input.ButtonStates[0], Is.False);

            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 6, 2020, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 7, 2020, OniimaiFixtures.Io4Report(0, false)),
                DriverRig.Binding, 2020);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 8, 2030, OniimaiFixtures.Io4Report(1, false)),
                DriverRig.Binding, 2030);
            Assert.That(rig.Input.ButtonClicks[0], Is.EqualTo(1), "once touch reports neutral again the press clicks");
        }

        /// <summary>
        /// Codex case: an onii-mai controller without the LED CDC interfaces has only the ceiling HID output, which
        /// never stands in for the ring lighting.
        /// </summary>
        [Test]
        public void OniimaiWithoutLedBoard_LightsNotConnected()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var interfaces = UsbFixtures.OniimaiInterfaces(true).FindAll(i => i.Id != 5 && i.Id != 6);
            var attachment = java.Attach(new AndroidUsbDeviceDescriptor(1, "/dev/o", 3235, 33, "SEGA", "onii-mai controller",
                true, false, interfaces));
            device.OnPreUpdate();
            var touch = java.Bind(attachment, OniimaiAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(OniimaiAndroidUsbBinding.Io4Slot);
            java.Stream(OniimaiAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
            java.Hid(OniimaiAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
            device.OnPreUpdate();
            Assert.That(device.Driver?.ProfileId, Is.EqualTo(OniimaiAndroidUsbProfile.ProfileId));
            var colors = new Color[8];
            colors[0] = new Color(1, 0, 0);
            device.LedDevice.WriteLeds(colors, 0);
            device.OnPreUpdate();
            device.OnPreUpdate();
            Assert.That(java.Writes(io4).Count, Is.GreaterThan(0), "the ceiling HID output is open and written");
            Assert.That(device.AcknowledgedWorker, Is.Null, "no ring worker exists");
            Assert.That(device.IsLedConnected, Is.False, "the ceiling alone never connects the ring lights");
        }

        /// <summary>
        /// Codex case: two pause and resume handle changes happen before the LED worker runs again, so Java retired its
        /// address and the worker ends; the device replaces it from the newest handle, which then drives the ring.
        /// </summary>
        [Test]
        public void Worker_RecoversAfterTwoHandleChanges()
        {
            var workerMs = 0L;
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => workerMs, false);
            var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
            device.OnPreUpdate();
            var touch = java.Bind(attachment, OniimaiAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(OniimaiAndroidUsbBinding.Io4Slot);
            java.Open(OniimaiAndroidUsbBinding.LedSlot);
            java.Stream(OniimaiAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
            java.Hid(OniimaiAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
            device.OnPreUpdate();
            var first = device.AcknowledgedWorker!;
            for (var i = 0; i < 100 && !first.IsReady; i++)
            {
                workerMs += 5;
                first.Pump(0);
            }
            Assert.That(first.IsReady, Is.True, "the first handle is ready");

            java.SuspendLed();
            java.ResumeLed();
            java.SuspendLed();
            java.ResumeLed();
            var third = java.LedHandle;
            device.OnPreUpdate();
            first.Pump(0);
            Assert.That(first.IsEnded, Is.True, "the worker's retired address ends it");
            device.OnPreUpdate();
            var replacement = device.AcknowledgedWorker;
            Assert.That(replacement, Is.Not.Null.And.Not.SameAs(first), "the ended worker is replaced");

            var red = new Color(1, 0, 0);
            device.LedDevice.WriteLeds(new[] { red, red, red, red, red, red, red, red }, 0);
            device.OnPreUpdate();
            for (var i = 0; i < 100; i++)
            {
                workerMs += 5;
                replacement!.Pump(0);
            }
            Assert.That(replacement!.IsReady, Is.True, "the replacement claims the third handle");
            Assert.That(java.Commands(third), Has.Member(OniimaiProtocol.LedSetColorCommand)
                .And.Member(OniimaiProtocol.LedCommitCommand), "the third handle drives the ring");
            device.OnPreUpdate();
            Assert.That(device.IsLedConnected, Is.True);
            Assert.That(java.Settles, Is.GreaterThan(0), "acknowledged batches are declared settled to Java");
        }

        /// <summary>
        /// Codex case: with valid 300 ms ACKs a red frame needs more than its one-second lifetime for its eight lamps
        /// and commit; it is never committed after it expired, and the ring ends dark.
        /// </summary>
        [Test]
        public void RingFrame_SlowAcksNeverCommitExpiredFrame()
        {
            var rig = new LedRig { ReplyDelayMs = 300 };
            rig.Start();
            // The game renews red once, before the handshake ends, then stalls: the first render is red.
            var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
            rig.Session.SubmitFrame(red, rig.Now);
            var renewed = rig.Now;
            Assert.That(rig.RunUntil(() => rig.Session.IsReady, 3000), Is.True, "the slow board handshakes");
            rig.Run(6000);
            // The latest color written to each lamp since the last commit, which the commit shows.
            var pending = new int[32];
            var redLamps = 0;
            var staleCommit = -1L;
            for (var i = 0; i < rig.Transport.Packets.Count; i++)
            {
                var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
                if (body[3] == OniimaiProtocol.LedSetColorCommand)
                {
                    var rgb = (body[5] << 16) | (body[6] << 8) | body[7];
                    pending[body[4]] = rgb;
                    redLamps += rgb != 0 ? 1 : 0;
                }
                else if (body[3] == OniimaiProtocol.LedCommitCommand)
                {
                    if (Array.Exists(pending, rgb => rgb != 0) && rig.Transport.Times[i] >= renewed + OniimaiLedSession.FreshnessMs)
                    {
                        staleCommit = rig.Transport.Times[i];
                    }
                }
            }
            Assert.That(redLamps, Is.GreaterThan(0), "the red frame's lamp commands were written");
            Assert.That(staleCommit, Is.EqualTo(-1), "the expired red frame is never committed");
            for (var i = 0; i < OniimaiProtocol.RingLampCount; i++)
            {
                Assert.That(rig.Rgb(i), Is.EqualTo(0), $"lamp {i} ends dark");
            }
            Assert.That(rig.Last(OniimaiProtocol.LedCommitCommand), Is.Not.Null);
            Assert.That(rig.Transport.SettledHandles, Is.Not.Empty, "acknowledged batches are declared settled");
        }

        /// <summary>
        /// Codex round 3 case: with 300 ms ACKs red is renewed at 0 ms and black is requested from 401 ms onward. The
        /// black renewals never extend the staged red batch: red is never committed after its own deadline, also not at
        /// 2701 ms, and the batch is replaced by the fresh black frame, which is committed.
        /// </summary>
        [Test]
        public void RingFrame_NewerFrameNeverExtendsStagedColors()
        {
            var rig = new LedRig { ReplyDelayMs = 300 };
            rig.Start();
            var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
            rig.Session.SubmitFrame(red, rig.Now);
            var renewed = rig.Now;
            Assert.That(rig.RunUntil(() => rig.Session.IsReady, 3000), Is.True, "the slow board handshakes");
            rig.Run(401 - rig.Now);
            rig.Producer = new int[OniimaiProtocol.LightingFrameLength];
            rig.Run(6000);
            var pending = new int[32];
            var redLamps = 0;
            var staleCommit = -1L;
            var darkCommit = -1L;
            var abortedAt = -1L;
            for (var i = 0; i < rig.Transport.Packets.Count; i++)
            {
                var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
                if (body[3] == OniimaiProtocol.LedSetColorCommand)
                {
                    var rgb = (body[5] << 16) | (body[6] << 8) | body[7];
                    if (rgb == 0 && redLamps > 0 && abortedAt < 0)
                    {
                        abortedAt = rig.Transport.Times[i];
                    }
                    pending[body[4]] = rgb;
                    redLamps += rgb != 0 ? 1 : 0;
                }
                else if (body[3] == OniimaiProtocol.LedCommitCommand)
                {
                    var lit = Array.Exists(pending, rgb => rgb != 0);
                    if (lit && rig.Transport.Times[i] >= renewed + OniimaiLedSession.FreshnessMs)
                    {
                        staleCommit = rig.Transport.Times[i];
                    }
                    if (!lit && darkCommit < 0)
                    {
                        darkCommit = rig.Transport.Times[i];
                    }
                }
            }
            Assert.That(redLamps, Is.GreaterThan(0), "the red batch was staged");
            Assert.That(staleCommit, Is.EqualTo(-1), "black renewals never let the expired red batch commit");
            Assert.That(abortedAt, Is.InRange(renewed + OniimaiLedSession.FreshnessMs, renewed + OniimaiLedSession.FreshnessMs + 399),
                "the red batch is abandoned at its own deadline");
            Assert.That(darkCommit, Is.GreaterThan(abortedAt), "the replacing black batch is committed");
            for (var i = 0; i < OniimaiProtocol.RingLampCount; i++)
            {
                Assert.That(rig.Rgb(i), Is.EqualTo(0), $"lamp {i} ends dark");
            }

            // Renewals of the staged colors themselves keep the batch fresh: a steadily renewed red frame is committed.
            var steady = new LedRig { ReplyDelayMs = 300, Producer = red };
            steady.Start();
            Assert.That(steady.RunUntil(() => steady.Session.IsReady, 3000), Is.True, "the second slow board handshakes");
            steady.Run(4000);
            Assert.That(steady.Session.SentFrames, Is.GreaterThan(0));
            Assert.That(steady.Rgb(0), Is.EqualTo(0xFF0000), "a renewed red batch commits red");
        }

        /// <summary>
        /// Codex round 3 case: every ring command the managed worker writes carries its exact acknowledgement, so Java's
        /// fence never takes an unrelated reply for it, and every settlement names the latest command written to the
        /// handle.
        /// </summary>
        [Test]
        public void RingCommands_CarryTheirAcksAndSettleByOperation()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => java.Cutoff, false);
            var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
            device.OnPreUpdate();
            var touch = java.Bind(attachment, OniimaiAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(OniimaiAndroidUsbBinding.Io4Slot);
            var led = java.Open(OniimaiAndroidUsbBinding.LedSlot);
            java.Stream(OniimaiAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
            java.Hid(OniimaiAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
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
                    Assert.That(submit.Operation, Is.EqualTo(lastWrite), "a settlement names the latest command written");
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
                if (command == OniimaiProtocol.LedSetColorCommand || command == OniimaiProtocol.LedCommitCommand
                    || command == OniimaiProtocol.LedCabinetCommand)
                {
                    Assert.That(submit.Kind, Is.EqualTo((int)AndroidUsbSubmitKind.Command), $"command 0x{command:X2} is framed");
                    Assert.That(OniimaiFixtures.Same(submit.ExpectedReply,
                        OniimaiFixtures.Ack(body[0], command, 1, 1, Array.Empty<byte>())), Is.True,
                        $"command 0x{command:X2} carries its exact ACK");
                    if (command == OniimaiProtocol.LedCabinetCommand)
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
                    Assert.That(submit.Kind, Is.EqualTo((int)AndroidUsbSubmitKind.Write),
                        $"command 0x{command:X2}, whose reply carries data or never comes, is settled instead");
                    Assert.That(submit.ExpectedReply, Is.Empty);
                }
            }
            Assert.That(commands, Is.GreaterThanOrEqualTo(9), "the ring frame's lamps and commit were written");
            Assert.That(settled, Is.GreaterThan(0), "acknowledged batches are settled");
            Assert.That(cabinetCommands, Is.GreaterThan(0), "the driven cabinet level is written with its exact ACK");
        }

        /// <summary>
        /// Oniimai Deluxe hardware feedback: the shipped driver drives the cabinet (FET) light, so the game's cabinet
        /// brightness reaches the LED board as <c>0x39</c> with that level on all three FET outputs and its exact ACK,
        /// even while every ring lamp is black, and a frame that the game stops renewing turns it dark with
        /// <c>0x39 00 00 00</c>.
        /// </summary>
        [Test]
        public void CabinetLight_FollowsTheGameLevel()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => java.Cutoff, false);
            var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
            device.OnPreUpdate();
            var touch = java.Bind(attachment, OniimaiAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(OniimaiAndroidUsbBinding.Io4Slot);
            var led = java.Open(OniimaiAndroidUsbBinding.LedSlot);
            java.Stream(OniimaiAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
            java.Hid(OniimaiAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
            device.OnPreUpdate();
            var worker = device.AcknowledgedWorker!;
            for (var i = 0; i < 40; i++)
            {
                java.Cutoff += 5;
                worker.Pump(0);
            }
            Assert.That(worker.IsReady, Is.True, "the LED board is ready");

            var from = java.Submits.Count;
            device.LedDevice.WriteLeds(new Color[OniimaiProtocol.RingLampCount], 200);
            var renewedAt = java.Cutoff;
            device.OnPreUpdate();
            for (var i = 0; i < 20; i++)
            {
                java.Cutoff += 5;
                worker.Pump(0);
            }
            Assert.That(CabinetLevels(java, led, from), Is.EqualTo(new[] { 200 }),
                "the cabinet level 200 is written once on all three FET outputs");

            from = java.Submits.Count;
            java.Cutoff = renewedAt + OniimaiLedSession.FreshnessMs + 100;
            for (var i = 0; i < 20; i++)
            {
                java.Cutoff += 5;
                worker.Pump(0);
            }
            Assert.That(CabinetLevels(java, led, from), Is.EqualTo(new[] { 0 }),
                "an expired frame switches the cabinet light off");
        }

        /// <summary>
        /// A driven cabinet light goes dark with the ring when the app pauses or the session stops, and resuming
        /// restores the game's level.
        /// </summary>
        [Test]
        public void CabinetLight_BlacksOutWithTheRing()
        {
            var red = 0xFF0000;
            var frame = new[] { red, red, red, red, red, red, red, red, 200 * 0x010101 };
            var rig = new LedRig { Producer = frame };
            rig.Session.Configure(100, 0, false, true);
            rig.Start();
            Assert.That(rig.RunUntil(() => rig.Last(OniimaiProtocol.LedCabinetCommand)?[4] == 200 && rig.Rgb(0) == red),
                Is.True, "the cabinet light shows the game's level");
            var level = rig.Last(OniimaiProtocol.LedCabinetCommand)!;
            Assert.That(level[5] == 200 && level[6] == 200, Is.True, "every FET output receives the level");
            rig.Session.SetForeground(false);
            Assert.That(rig.RunUntil(() => rig.Last(OniimaiProtocol.LedCabinetCommand)?[4] == 0 && rig.Rgb(0) == 0),
                Is.True, "a pause switches the cabinet light off with the ring");
            rig.Session.SetForeground(true);
            Assert.That(rig.RunUntil(() => rig.Last(OniimaiProtocol.LedCabinetCommand)?[4] == 200),
                Is.True, "resuming restores the cabinet level");
            rig.Session.Stop(rig.Now);
            Assert.That(rig.RunUntil(() => rig.Last(OniimaiProtocol.LedCabinetCommand)?[4] == 0 && rig.Rgb(7) == 0),
                Is.True, "stopping switches the cabinet light off with the ring");
        }

        /// <summary>
        /// Codex round 3 case: a lit ceiling report carries its frame's game renewal time, so Java darkens it by the
        /// game's deadline however late it was written; black carries none.
        /// </summary>
        [Test]
        public void Ceiling_CarriesGameRenewalTime()
        {
            // The frame was renewed at 0 ms, but the IO4 handle only opens at 700 ms: the report written then is old.
            var rig = new CeilingRig { Handle = 0 };
            var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
            rig.Output.SubmitFrame(red, 0);
            rig.Run(700);
            rig.Handle = 1;
            rig.Run(OniimaiCeilingOutput.FrameIntervalMs);
            Assert.That(rig.Transport.Writes, Is.EqualTo(1), "the aged lit report is written");
            Assert.That(rig.Transport.Rgb, Is.Not.EqualTo(0));
            Assert.That(rig.Transport.RenewedAt[0], Is.EqualTo(0), "it carries the frame's renewal time, not the write time");
            rig.Run(OniimaiCeilingOutput.FreshnessMs);
            Assert.That(rig.Transport.Rgb, Is.EqualTo(0));
            Assert.That(rig.Transport.RenewedAt[rig.Transport.RenewedAt.Count - 1], Is.EqualTo(-1), "black carries none");

            var driverRig = new DriverRig(new OniimaiAndroidUsbDriver(true, false));
            driverRig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.Io4Slot, 2, 1, 0, Array.Empty<byte>()),
                DriverRig.Binding, 10);
            var colors = new Color[8];
            colors[0] = new Color(1, 0, 0);
            driverRig.Driver.SetLighting(colors, 0, 300);
            var sink = new RecordingSink();
            driverRig.Driver.FlushOutput(1000, sink);
            Assert.That(sink.Payloads, Has.Count.EqualTo(1));
            Assert.That(sink.FrameRenewals[0], Is.EqualTo(300), "the lit ceiling frame carries its game renewal time");
        }


        /// <summary>
        /// Codex round 4 case: red is the only color submitted to the IO4 ceiling when black is requested between two
        /// write checks. The renewal of the black request must never renew the red still shown; black is written by the
        /// next check with its own renewal time, and only renewals of the written color are offered.
        /// </summary>
        [Test]
        public void Ceiling_RenewsOnlyTheWrittenColor()
        {
            var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
            var black = new int[OniimaiProtocol.LightingFrameLength];
            var output = new OniimaiCeilingOutput();
            var transport = new FakeCeilingTransport();
            output.SubmitFrame(red, 0);
            output.Update(1, 0, transport);
            Assert.That(transport.Writes, Is.EqualTo(1));
            Assert.That(transport.Rgb, Is.EqualTo(0xFF0000), "red is written");
            Assert.That(output.TryTakeRenewal(out var redRenewal), Is.True, "the renewal of the written red is offered");
            Assert.That(redRenewal, Is.EqualTo(0));
            output.SubmitFrame(black, 10);
            output.Update(1, 10, transport);
            Assert.That(transport.Writes, Is.EqualTo(1), "black waits for the next write check");
            Assert.That(output.TryTakeRenewal(out _), Is.False, "a black request never renews the red still shown");
            output.Update(1, OniimaiCeilingOutput.FrameIntervalMs, transport);
            Assert.That(transport.Writes, Is.EqualTo(2));
            Assert.That(transport.Rgb, Is.EqualTo(0));
            Assert.That(transport.RenewedAt[1], Is.EqualTo(10), "black is written with its own renewal time");
            Assert.That(output.TryTakeRenewal(out var blackRenewal), Is.True, "then black's renewal is offered");
            Assert.That(blackRenewal, Is.EqualTo(10));
            output.SubmitFrame(black, 20);
            Assert.That(output.TryTakeRenewal(out var again), Is.True, "a renewal of the written color is offered at once");
            Assert.That(again, Is.EqualTo(20));
            output.SubmitFrame(red, 30);
            Assert.That(output.TryTakeRenewal(out _), Is.False, "a red request never renews the black still shown");

            // The driver forwards no renewal for a color it has not submitted.
            var driverRig = new DriverRig(new OniimaiAndroidUsbDriver(true, false));
            driverRig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.Io4Slot, 2, 1, 0, Array.Empty<byte>()),
                DriverRig.Binding, 10);
            var colors = new Color[8];
            colors[0] = new Color(1, 0, 0);
            driverRig.Driver.SetLighting(colors, 0, 300);
            var sink = new RecordingSink();
            driverRig.Driver.FlushOutput(1000, sink);
            Assert.That(sink.Payloads, Has.Count.EqualTo(1));
            Assert.That(sink.FrameRenewals[0], Is.EqualTo(300), "the driver submits red renewed at 300 ms");
            driverRig.Driver.SetLighting(new Color[8], 0, 310);
            driverRig.Driver.FlushOutput(1010, sink);
            Assert.That(sink.Payloads, Has.Count.EqualTo(1));
            Assert.That(sink.Renewals, Has.No.Member(310L), "a black request before the next write check emits no renewal of red");
            driverRig.Driver.FlushOutput(1000 + OniimaiCeilingOutput.FrameIntervalMs, sink);
            Assert.That(sink.Payloads, Has.Count.EqualTo(2));
            Assert.That(sink.FrameRenewals[1], Is.EqualTo(310), "black is submitted with its own renewal time");
        }

        /// <summary>
        /// Codex round 4 case: with 300 ms ACKs the board shows red, then all eight lamps are requested black for 20
        /// seconds while only the level of the disabled cabinet light changes. The dark batch must write lamps 0 to 7
        /// once and commit, instead of restarting at every expiry.
        /// </summary>
        [Test]
        public void RingFrame_SustainedBlackCommitsUnderSlowAcks()
        {
            var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
            var rig = new LedRig { ReplyDelayMs = 300, Producer = red };
            rig.Start();
            Assert.That(rig.RunUntil(() => rig.Session.IsReady, 3000), Is.True, "the slow board handshakes");
            Assert.That(rig.RunUntil(() => rig.Session.SentFrames > 0, 10000), Is.True);
            Assert.That(rig.Rgb(7), Is.EqualTo(0xFF0000), "the board shows red");
            var black = new int[OniimaiProtocol.LightingFrameLength];
            var from = rig.Transport.Packets.Count;
            rig.Producer = black;
            for (var step = 0; step < 200; step++)
            {
                // The disabled cabinet brightness changes with every frame; the board never shows it.
                black[OniimaiProtocol.RingLampCount] = (step % 255 + 1) * 0x010101;
                rig.Run(100);
            }
            var lamps = new int[OniimaiProtocol.RingLampCount];
            var writes = RingWrites(rig, from, lamps, out var darkCommit);
            Assert.That(writes, Is.EqualTo(OniimaiProtocol.RingLampCount), "each lamp is written black once");
            Assert.That(lamps, Is.All.EqualTo(0), "lamps 0 to 7 are all written black");
            Assert.That(darkCommit, Is.GreaterThan(0), "the dark batch is committed");
        }

        /// <summary>
        /// A renewal of the staged ring colors keeps a lit batch fresh with 300 ms ACKs although the level of the
        /// disabled cabinet light, which the board never shows, changes with every frame: red is committed without a
        /// restart.
        /// </summary>
        [Test]
        public void RingFrame_DisabledCabinetLevelNeverBreaksRenewal()
        {
            var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
            var rig = new LedRig { ReplyDelayMs = 300, Producer = red };
            rig.Start();
            Assert.That(rig.RunUntil(() => rig.Session.IsReady, 3000), Is.True, "the slow board handshakes");
            for (var step = 0; step < 60; step++)
            {
                red[OniimaiProtocol.RingLampCount] = (step % 255 + 1) * 0x010101;
                rig.Run(100);
            }
            var lamps = new int[OniimaiProtocol.RingLampCount];
            var writes = RingWrites(rig, 0, lamps, out _);
            Assert.That(rig.Session.SentFrames, Is.GreaterThan(0), "the renewed red batch is committed");
            Assert.That(lamps, Is.All.EqualTo(0xFF0000), "it commits red");
            Assert.That(writes, Is.EqualTo(OniimaiProtocol.RingLampCount), "without restarting");
        }

        /// <summary>
        /// A dark ring batch is the safe state: requested once and never renewed, it still finishes all eight lamps and
        /// its commit with 300 ms ACKs instead of restarting at its deadline; only a fresh frame that lights a lamp
        /// replaces it at its deadline.
        /// </summary>
        [Test]
        public void RingFrame_DarkBatchFinishesUnlessLitFrameReplacesIt()
        {
            var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
            var rig = new LedRig { ReplyDelayMs = 300, Producer = red };
            rig.Start();
            Assert.That(rig.RunUntil(() => rig.Session.IsReady, 3000), Is.True, "the slow board handshakes");
            Assert.That(rig.RunUntil(() => rig.Session.SentFrames > 0, 10000), Is.True, "the board shows red");
            rig.Producer = null;
            var from = rig.Transport.Packets.Count;
            rig.Session.SubmitFrame(new int[OniimaiProtocol.LightingFrameLength], rig.Now);
            rig.Run(6000);
            var lamps = new int[OniimaiProtocol.RingLampCount];
            var writes = RingWrites(rig, from, lamps, out var darkCommit);
            Assert.That(writes, Is.EqualTo(OniimaiProtocol.RingLampCount), "the dark batch finishes without a restart");
            Assert.That(darkCommit, Is.GreaterThan(0), "and is committed");

            // A fresh green frame requested while a dark batch is staged replaces it at the dark batch's deadline.
            var lit = new LedRig { ReplyDelayMs = 300, Producer = red };
            lit.Start();
            Assert.That(lit.RunUntil(() => lit.Session.IsReady, 3000), Is.True, "the second slow board handshakes");
            Assert.That(lit.RunUntil(() => lit.Session.SentFrames > 0, 10000), Is.True, "the second board shows red");
            lit.Producer = null;
            var litFrom = lit.Transport.Packets.Count;
            var darkAt = lit.Now;
            lit.Session.SubmitFrame(new int[OniimaiProtocol.LightingFrameLength], darkAt);
            lit.Run(400);
            lit.Producer = new[] { 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0 };
            lit.Run(6000);
            var greenAt = -1L;
            for (var i = litFrom; i < lit.Transport.Packets.Count && greenAt < 0; i++)
            {
                var body = OniimaiFixtures.Decode(lit.Transport.Packets[i]);
                if (body[3] == OniimaiProtocol.LedSetColorCommand && body[6] == 0xFF)
                {
                    greenAt = lit.Transport.Times[i];
                }
            }
            RingWrites(lit, litFrom, lamps, out var litDarkCommit);
            Assert.That(litDarkCommit, Is.EqualTo(-1), "the dark batch replaced by green never commits");
            Assert.That(greenAt, Is.InRange(darkAt + OniimaiLedSession.FreshnessMs, darkAt + OniimaiLedSession.FreshnessMs + 399),
                "green replaces it at the dark batch's deadline");
            for (var i = 0; i < OniimaiProtocol.RingLampCount; i++)
            {
                Assert.That(lit.Rgb(i), Is.EqualTo(0x00FF00), $"lamp {i} ends green");
            }
        }

        /// <summary>
        /// Codex round 5 case: with 300 ms ACKs the board shows red, the game stops renewing it, and the automatic
        /// blackout of the expired red frame begins. Green is then renewed for 2,700 ms. The automatic blackout only
        /// stands in for a missing frame, so green replaces it at the next command boundary and is committed before
        /// anything dark is; once green expires as well the ring is blacked out and committed dark.
        /// </summary>
        [Test]
        public void RingFrame_FreshLightReplacesAutomaticBlackout()
        {
            var red = new[] { 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0xFF0000, 0 };
            var green = new[] { 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00, 0 };
            var rig = new LedRig { ReplyDelayMs = 300, Producer = red };
            rig.Start();
            Assert.That(rig.RunUntil(() => rig.Session.IsReady, 3000), Is.True, "the slow board handshakes");
            Assert.That(rig.RunUntil(() => rig.Session.SentFrames > 0, 10000), Is.True, "the board shows red");
            rig.Producer = null;
            var from = rig.Transport.Packets.Count;
            Assert.That(rig.RunUntil(() => FirstLampWrite(rig, from, 0) >= 0, 3000), Is.True,
                "the expired red frame is blacked out automatically");
            var blackAt = FirstLampWrite(rig, from, 0);
            rig.Producer = green;
            rig.Run(2700);
            rig.Producer = null;
            rig.Run(8000);
            var greenAt = FirstLampWrite(rig, from, 0x00FF00);
            var lamps = new int[OniimaiProtocol.RingLampCount];
            var firstCommit = FirstCommit(rig, from, lamps);
            Assert.That(greenAt, Is.InRange(blackAt + 1, blackAt + rig.ReplyDelayMs + 1),
                "green replaces the automatic blackout at its next command boundary");
            Assert.That(firstCommit, Is.GreaterThan(greenAt), "the first commit after red follows the green lamps");
            Assert.That(lamps, Is.All.EqualTo(0x00FF00), "and commits green, not the interrupted blackout");
            RingWrites(rig, from, lamps, out var darkCommit);
            Assert.That(darkCommit, Is.GreaterThan(firstCommit), "the ring is committed dark only after green expired");
            for (var i = 0; i < OniimaiProtocol.RingLampCount; i++)
            {
                Assert.That(rig.Rgb(i), Is.EqualTo(0), $"lamp {i} ends dark");
            }
        }

        /// <summary>Returns the time of the first ring lamp write of a color from a packet index on.</summary>
        /// <param name="rig">The rig.</param>
        /// <param name="from">The first packet index.</param>
        /// <param name="rgb">The packed color.</param>
        /// <returns>The write time, or -1.</returns>
        private static long FirstLampWrite(LedRig rig, int from, int rgb)
        {
            for (var i = from; i < rig.Transport.Packets.Count; i++)
            {
                var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
                if (body[3] == OniimaiProtocol.LedSetColorCommand && ((body[5] << 16) | (body[6] << 8) | body[7]) == rgb)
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
        private static long FirstCommit(LedRig rig, int from, int[] lamps)
        {
            Array.Fill(lamps, -1);
            for (var i = from; i < rig.Transport.Packets.Count; i++)
            {
                var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
                if (body[3] == OniimaiProtocol.LedSetColorCommand)
                {
                    lamps[body[4]] = (body[5] << 16) | (body[6] << 8) | body[7];
                }
                else if (body[3] == OniimaiProtocol.LedCommitCommand)
                {
                    return rig.Transport.Times[i];
                }
            }
            return -1;
        }

        /// <summary>
        /// Codex round 4 case: an IO4 neutral report captured at 2000 ms is applied, then a touch neutral report
        /// captured at 10 ms arrives out of order. Arming judges it against the latest time observed, 2000 ms, so it
        /// never arms input, and an IO4 press at 2010 ms never clicks while touch is offline. The inclusive 500 ms
        /// boundary holds both in order and out of order.
        /// </summary>
        [Test]
        public void OniimaiNeutralGate_OutOfOrderNeutralNeverArms()
        {
            Assert.That(OutOfOrderClicks(10, false), Is.EqualTo(0), "touch neutral at 10 ms after IO4 neutral at 2000 ms never arms input");
            Assert.That(OutOfOrderClicks(10, true), Is.EqualTo(0), "nor does it in the batch after the IO4 report");
            Assert.That(OutOfOrderClicks(1500, false), Is.EqualTo(1), "a touch neutral report 500 ms older than the IO4 report arms input");
            Assert.That(OutOfOrderClicks(1499, false), Is.EqualTo(0), "one 501 ms older never does");
            Assert.That(InOrderClicks(1500), Is.EqualTo(1), "in order, IO4 neutral 500 ms after touch neutral arms input");
            Assert.That(InOrderClicks(1499), Is.EqualTo(0), "in order, 501 ms after never does");
            // An older report of the same source moves neither its capture time nor its neutral time back.
            Assert.That(SameSourceOutOfOrderClicks(10, out var buttonsUntil), Is.EqualTo(0),
                "an IO4 neutral report captured at 10 ms, after its press at 2000 ms, is no fresh neutral report");
            Assert.That(buttonsUntil, Is.EqualTo(2000 + AndroidUsbInputSources.StaleMs),
                "the IO4 source stays valid from its latest capture at 2000 ms");
        }

        /// <summary>
        /// Codex round 5 case: touch neutral at 1990 ms, IO4 held at 2000 ms, then an IO4 neutral report captured at
        /// 1999 ms, and IO4 held at 2010 ms. The strictly older neutral report is ignored entirely, so it neither
        /// releases IO4 nor arms input, and the press at 2010 ms never clicks. A neutral report captured in the same
        /// millisecond as the press still applies in order.
        /// </summary>
        [Test]
        public void OniimaiNeutralGate_OlderSameSourceReportIsIgnored()
        {
            Assert.That(SameSourceOutOfOrderClicks(1999, out var buttonsUntil), Is.EqualTo(0),
                "an IO4 neutral report captured 1 ms before the applied press never releases it or arms input");
            Assert.That(buttonsUntil, Is.EqualTo(2000 + AndroidUsbInputSources.StaleMs),
                "the IO4 source stays valid from its latest capture at 2000 ms");
            Assert.That(SameSourceOutOfOrderClicks(2000, out _), Is.EqualTo(1),
                "a neutral report captured in the same millisecond applies in order, so the later press clicks");
        }

        /// <summary>
        /// Codex round 6 case: on an armed IO4 handle, a button held at 2000 ms expires at 2501 ms, then an IO4 neutral
        /// report captured at 1999 ms arrives, and the still-held button reports at 2510 ms. The expiry releases the
        /// button but keeps the ordering time of the press, so the older neutral report never opens the gate the expiry
        /// closed and the report at 2510 ms clicks nothing. A neutral report captured in the same millisecond as the
        /// press still applies.
        /// </summary>
        [Test]
        public void OniimaiNeutralGate_OlderNeutralAfterExpiryIsIgnored()
        {
            Assert.That(ExpiredOutOfOrderClicks(1999, out var pressClicks), Is.EqualTo(0),
                "an IO4 neutral report captured 1 ms before the expired press never opens the gate");
            Assert.That(pressClicks, Is.EqualTo(1), "the armed press at 2000 ms clicked once");
            Assert.That(ExpiredOutOfOrderClicks(2000, out _), Is.EqualTo(1),
                "a neutral report captured in the same millisecond as the expired press opens the gate in order");
        }

        /// <summary>
        /// Only snapshot sources ignore a strictly older report: a source the caller accumulates from events in record
        /// order, such as owned keys, applies its latest report whatever its capture time, so no key stays held.
        /// </summary>
        [Test]
        public void InputSources_OnlySnapshotsIgnoreOlderReports()
        {
            Assert.That(HeldAfterOlderRelease(true), Is.True, "a snapshot source keeps its newer held state");
            Assert.That(HeldAfterOlderRelease(false), Is.False, "an accumulated source applies the newer release");
        }

        /// <summary>Holds button 0 of one source at 2000 ms, then reports it released with a capture time of 1999 ms.</summary>
        /// <param name="snapshots">Whether the source reports snapshots.</param>
        /// <returns>Whether button 0 is held at the end of the batch.</returns>
        private static bool HeldAfterOlderRelease(bool snapshots)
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

        /// <summary>Returns the levels of the cabinet commands written to the LED handle from an index on.</summary>
        /// <param name="java">The simulated Java transport.</param>
        /// <param name="led">The LED handle.</param>
        /// <param name="from">The first submission index to read.</param>
        /// <returns>
        /// The level of each cabinet command; a command with unequal FET outputs or without its exact ACK fails.
        /// </returns>
        private static List<int> CabinetLevels(FakeJavaUsbTransport java, long led, int from)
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
                if (body[3] != OniimaiProtocol.LedCabinetCommand)
                {
                    continue;
                }
                Assert.That(submit.Kind, Is.EqualTo((int)AndroidUsbSubmitKind.Command), "a cabinet command is framed");
                Assert.That(OniimaiFixtures.Same(submit.ExpectedReply,
                    OniimaiFixtures.Ack(body[0], body[3], 1, 1, Array.Empty<byte>())), Is.True,
                    "a cabinet command carries its exact ACK");
                Assert.That(body[4] == body[5] && body[5] == body[6], Is.True,
                    "a cabinet command sets three equal FET outputs");
                levels.Add(body[4]);
            }
            return levels;
        }

        /// <summary>
        /// Returns the ring lamp writes and the first dark commit in the packets a fake LED board received from an index
        /// on.
        /// </summary>
        /// <param name="rig">The rig.</param>
        /// <param name="from">The first packet index.</param>
        /// <param name="lamps">Receives the latest color written to each ring lamp.</param>
        /// <param name="darkCommitAt">Receives the time of the first commit that shows every ring lamp dark, or -1.</param>
        /// <returns>The number of lamp writes.</returns>
        private static int RingWrites(LedRig rig, int from, int[] lamps, out long darkCommitAt)
        {
            var writes = 0;
            darkCommitAt = -1;
            Array.Fill(lamps, -1);
            for (var i = from; i < rig.Transport.Packets.Count; i++)
            {
                var body = OniimaiFixtures.Decode(rig.Transport.Packets[i]);
                if (body[3] == OniimaiProtocol.LedSetColorCommand)
                {
                    lamps[body[4]] = (body[5] << 16) | (body[6] << 8) | body[7];
                    writes++;
                }
                else if (body[3] == OniimaiProtocol.LedCommitCommand && darkCommitAt < 0
                    && Array.TrueForAll(lamps, rgb => rgb == 0))
                {
                    darkCommitAt = rig.Transport.Times[i];
                }
            }
            return writes;
        }

        /// <summary>Delivers IO4 neutral at 2000 ms, then an older touch neutral report, then an IO4 press at 2010 ms.</summary>
        /// <param name="touchAt">The capture time of the touch neutral report.</param>
        /// <param name="nextBatch">Whether the touch report comes in the batch after the IO4 report instead of the same one.</param>
        /// <returns>The number of clicks of the IO4 press.</returns>
        private static int OutOfOrderClicks(long touchAt, bool nextBatch)
        {
            var rig = new DriverRig(new OniimaiAndroidUsbDriver(true, false));
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>()),
                DriverRig.Binding, 0);
            if (nextBatch)
            {
                rig.Apply(DriverRig.Open(), w => w
                    .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 3, 2000, OniimaiFixtures.Io4Report(0, false)),
                    DriverRig.Binding, 2000);
                rig.Apply(DriverRig.Open(), w => w
                    .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 4, touchAt, OniimaiFixtures.TouchFrame(0)),
                    DriverRig.Binding, 2000);
            }
            else
            {
                rig.Apply(DriverRig.Open(), w => w
                    .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 3, 2000, OniimaiFixtures.Io4Report(0, false))
                    .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 4, touchAt, OniimaiFixtures.TouchFrame(0)),
                    DriverRig.Binding, 2000);
            }
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 5, 2010, OniimaiFixtures.Io4Report(1, false)),
                DriverRig.Binding, 2010);
            return rig.Input.ButtonClicks[0];
        }

        /// <summary>
        /// Delivers touch neutral at 1990 ms, an IO4 press at 2000 ms and then, out of order, an IO4 neutral report
        /// captured at or before 2000 ms, followed by an IO4 press at 2010 ms.
        /// </summary>
        /// <param name="neutralAt">The capture time of the IO4 neutral report.</param>
        /// <param name="buttonsUntilMs">Receives the IO4 deadline the diagnostics publish after the out-of-order report.</param>
        /// <returns>The number of clicks of the IO4 press at 2010 ms.</returns>
        private static int SameSourceOutOfOrderClicks(long neutralAt, out long buttonsUntilMs)
        {
            var rig = new DriverRig(new OniimaiAndroidUsbDriver(true, false));
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>()),
                DriverRig.Binding, 0);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 3, 1990, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 4, 2000, OniimaiFixtures.Io4Report(1, false))
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 5, neutralAt, OniimaiFixtures.Io4Report(0, false)),
                DriverRig.Binding, 2000);
            buttonsUntilMs = rig.Driver.GetDiagnostics(2000).ButtonsUntilMs;
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 6, 2010, OniimaiFixtures.Io4Report(1, false)),
                DriverRig.Binding, 2010);
            return rig.Input.ButtonClicks[0];
        }

        /// <summary>
        /// Arms input with touch and IO4 neutral at 1990 ms, holds IO4 button 0 at 2000 ms, lets IO4 expire at the
        /// 2501 ms cutoff, then delivers an IO4 neutral report captured at a given time and an IO4 press at 2510 ms.
        /// </summary>
        /// <param name="neutralAt">The capture time of the IO4 neutral report delivered after the expiry.</param>
        /// <param name="pressClicks">Receives the number of clicks of the press at 2000 ms.</param>
        /// <returns>The number of clicks of the IO4 press at 2510 ms.</returns>
        private static int ExpiredOutOfOrderClicks(long neutralAt, out int pressClicks)
        {
            var rig = new DriverRig(new OniimaiAndroidUsbDriver(true, false));
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>()),
                DriverRig.Binding, 0);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 3, 1990, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 4, 1990, OniimaiFixtures.Io4Report(0, false)),
                DriverRig.Binding, 1990);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 5, 2000, OniimaiFixtures.Io4Report(1, false)),
                DriverRig.Binding, 2000);
            pressClicks = rig.Input.ButtonClicks[0];
            // No IO4 report for more than StaleMs: the held button expires and the source waits for a neutral report.
            rig.Apply(DriverRig.Open(), DriverRig.Binding, 2001 + AndroidUsbInputSources.StaleMs);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 6, neutralAt, OniimaiFixtures.Io4Report(0, false)),
                DriverRig.Binding, 2505);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 7, 2510, OniimaiFixtures.Io4Report(1, false)),
                DriverRig.Binding, 2510);
            return rig.Input.ButtonClicks[0];
        }

        /// <summary>Delivers touch neutral, then IO4 neutral at 2000 ms, then an IO4 press at 2010 ms, all in capture order.</summary>
        /// <param name="touchAt">The capture time of the touch neutral report.</param>
        /// <returns>The number of clicks of the IO4 press.</returns>
        private static int InOrderClicks(long touchAt)
        {
            var rig = new DriverRig(new OniimaiAndroidUsbDriver(true, false));
            rig.Apply(DriverRig.Open(AndroidUsbBatchFlags.Reset), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.TouchSlot, 1, 1, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.Io4Slot, 2, 2, 0, Array.Empty<byte>()),
                DriverRig.Binding, 0);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 3, touchAt, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 4, 2000, OniimaiFixtures.Io4Report(0, false)),
                DriverRig.Binding, 2000);
            rig.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.HidReport, OniimaiAndroidUsbBinding.Io4Slot, 2, 5, 2010, OniimaiFixtures.Io4Report(1, false)),
                DriverRig.Binding, 2010);
            return rig.Input.ButtonClicks[0];
        }

        /// <summary>A failed first open of the LED port is retried on its backoff; the ceiling alone is not the lights.</summary>
        [Test]
        public void FailedLedOpen_RetriesAndOnlyRingSessionConnects()
        {
            var java = new FakeJavaUsbTransport();
            var workerMs = 0L;
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => workerMs, false);
            var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
            device.OnPreUpdate();
            var touch = java.Bind(attachment, OniimaiAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(OniimaiAndroidUsbBinding.Io4Slot);
            var failed = java.FailOpen(OniimaiAndroidUsbBinding.LedSlot);
            java.Stream(OniimaiAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
            java.Hid(OniimaiAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
            java.FailReopens = 1;
            java.ReopenClock = () => workerMs;
            device.OnPreUpdate();
            var worker = device.AcknowledgedWorker;
            Assert.That(worker, Is.Not.Null, "a failed first open still starts the LED worker");

            var colors = new Color[8];
            colors[0] = new Color(1, 0, 0);
            device.LedDevice.WriteLeds(colors, 0);
            device.OnPreUpdate();
            device.OnPreUpdate();
            Assert.That(java.Writes(io4).Count > 0 && !device.IsLedConnected, Is.True,
                "with only the ceiling HID open the lights are not connected");

            for (var i = 0; i < 4000 && !worker!.IsReady; i++)
            {
                workerMs += 5;
                worker.Pump(0);
            }
            Assert.That(worker!.IsReady, Is.True, "the LED port opens on a retry");
            Assert.That(java.ReopenTimes, Has.Count.EqualTo(2));
            Assert.That(java.ReopenTimes[1] - java.ReopenTimes[0], Is.GreaterThanOrEqualTo(1000), "one-second backoff");
            Assert.That(java.StaleReopens, Is.EqualTo(0));
            Assert.That(java.Submits.Exists(s => s.Kind == (int)AndroidUsbSubmitKind.Open && s.Handle == failed), Is.True);
            device.OnPreUpdate();
            Assert.That(device.IsLedConnected, Is.True, "the ready ring session connects the lights");
        }

        /// <summary>A ring frame renewed at 1016 ms that the worker first sees at 4000 ms is dark, never red.</summary>
        [Test]
        public void RingFrame_ExpiresByGameRenewalTime()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, () => java.Cutoff, false);
            var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
            device.OnPreUpdate();
            var touch = java.Bind(attachment, OniimaiAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(OniimaiAndroidUsbBinding.Io4Slot);
            var led = java.Open(OniimaiAndroidUsbBinding.LedSlot);
            java.Stream(OniimaiAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
            java.Hid(OniimaiAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
            device.OnPreUpdate();
            var worker = device.AcknowledgedWorker!;
            for (var i = 0; i < 40; i++)
            {
                java.Cutoff += 5;
                worker.Pump(0);
            }
            var colors = new Color[8];
            colors[0] = new Color(1, 0, 0);
            device.LedDevice.WriteLeds(colors, 0);
            var renewedAt = java.Cutoff;
            device.OnPreUpdate();
            var renew = java.Submits.FindLast(s => s.Kind == (int)AndroidUsbSubmitKind.Renew && s.Handle == io4);
            Assert.That(BinaryPrimitives.ReadInt64LittleEndian(renew.Payload), Is.EqualTo(renewedAt),
                "the ceiling renews Java's frame lifetime with the game's renewal time");
            var before = java.Commands(led).FindAll(c => c == OniimaiProtocol.LedSetColorCommand).Count;
            java.Cutoff = renewedAt + (4000 - 1016);
            for (var i = 0; i < 20; i++)
            {
                java.Cutoff += 5;
                worker.Pump(0);
            }
            Assert.That(java.Commands(led).FindAll(c => c == OniimaiProtocol.LedSetColorCommand).Count, Is.EqualTo(before),
                "a stale frame is rendered dark");
        }

        /// <summary>Stopping the worker returns at once while it blocks in Java; its thread leaves and detaches.</summary>
        [Test]
        public void Worker_StopsWithoutBlocking()
        {
            foreach (var opened in new[] { true, false })
            {
                var java = new BlockingUsbTransport();
                var worker = new AndroidUsbAcknowledgedWorker(java, 5, OniimaiAndroidUsbBinding.LedSlot, 21, opened,
                    new OniimaiAndroidUsbDriver(true, false), null, true);
                Assert.That(java.Blocked.Wait(2000), Is.True, "the worker blocks in Java");
                var watch = Stopwatch.StartNew();
                worker.Dispose();
                Assert.That(watch.Elapsed.TotalMilliseconds, Is.LessThan(10), "stopping never waits for the thread");
                var calls = java.Calls;
                java.Release.Set();
                Assert.That(java.Detached.Wait(2000) && SpinWait.SpinUntil(() => worker.IsExited, 2000), Is.True,
                    "the thread leaves and detaches");
                Assert.That(java.Calls, Is.EqualTo(calls), "no Java call follows the stop");
            }
        }

        /// <summary>A touch captured at 1500 ms is published valid through 2000 ms, not 2500 ms.</summary>
        [Test]
        public void Diagnostics_PublishCaptureDeadlines()
        {
            var java = new FakeJavaUsbTransport();
            using var device = new AndroidUsbControllerDevice(java, () => 0f, () => false, null, null, false);
            var attachment = java.Attach(UsbFixtures.Oniimai("/dev/o", true, true));
            device.OnPreUpdate();
            var touch = java.Bind(attachment, OniimaiAndroidUsbBinding.TouchSlot);
            var io4 = java.Open(OniimaiAndroidUsbBinding.Io4Slot);
            java.Stream(OniimaiAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(0));
            java.Hid(OniimaiAndroidUsbBinding.Io4Slot, io4, OniimaiFixtures.Io4Report(0, false));
            device.OnPreUpdate();
            java.Cutoff = 1500;
            java.Dashboard = 7;
            java.Stream(OniimaiAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(1L << 3));
            device.OnPreUpdate();
            Assert.That(java.Diagnostics[java.Diagnostics.Count - 1].TouchUntil, Is.EqualTo(2000));

            // Codex case: a capture at 1600 ms with the same held mask moves the driver's deadline to 2100 ms, and the
            // dashboard follows at once, so a later Unity stall cannot expire it early.
            java.Cutoff = 1600;
            java.Stream(OniimaiAndroidUsbBinding.TouchSlot, touch, OniimaiFixtures.TouchFrame(1L << 3));
            device.OnPreUpdate();
            Assert.That(java.Diagnostics[java.Diagnostics.Count - 1].TouchUntil, Is.EqualTo(2100),
                "the moved deadline is published");
        }

        /// <summary>Creates an armed keyboard-mode onii-mai rig that holds key slot 2.</summary>
        /// <returns>The rig.</returns>
        private static DriverRig ArmedKeyboard()
        {
            var keyboard = new DriverRig(new OniimaiAndroidUsbDriver(false, true));
            keyboard.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.TouchSlot, 1, 0, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 1, 1, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.KeyEvent, 255, 0, 2, 2, new byte[] { 2, 1 }));
            return keyboard;
        }

        /// <summary>256 center taps in one batch publish 255 clicks.</summary>
        [Test]
        public void CenterClicks_SaturateAt255()
        {
            var rig = DriverRig.ArmedOniimai();
            rig.Apply(DriverRig.Open(), w =>
            {
                for (var i = 0; i < 256; i++)
                {
                    var c = i % 2 == 0 ? AndroidControllerFrame.RawC1Index : AndroidControllerFrame.RawC2Index;
                    w.Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 2 * i + 10, 5,
                        OniimaiFixtures.TouchFrame(1L << c));
                    w.Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 2 * i + 11, 5,
                        OniimaiFixtures.TouchFrame(0));
                }
            }, DriverRig.Binding, 5);
            Assert.That(rig.Input.TouchClicks[AndroidControllerFrame.RawC1Index], Is.EqualTo(255));
        }

        /// <summary>A Java transport whose wait or reopen blocks until released.</summary>
        private sealed class BlockingUsbTransport : IAndroidUsbControllerTransport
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
}
