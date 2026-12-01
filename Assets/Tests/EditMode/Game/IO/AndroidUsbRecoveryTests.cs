#nullable enable
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Threading;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using NUnit.Framework;
using UnityEngine;

namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies the session handoff and recovery paths of the Android USB controller on the simulated Java transport:
    /// a binding Java kept for an earlier managed consumer is opened again instead of stranding the new device, the
    /// first onii-mai binding awaits neutral through a bare reset while Dao keeps its behavior, lost records seed the
    /// held state without a click, a key overflow releases a key whose release was lost, a failed first open of the LED
    /// port is retried and only the ring session reports the lights connected, the ring and ceiling expire by the
    /// game's renewal time, the output worker stops without blocking, the dashboard deadlines are exact, and center
    /// clicks saturate at 255.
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

        /// <summary>The key state after a key overflow releases a key whose key-up was dropped.</summary>
        [Test]
        public void KeyState_ReleasesLostKeyUp()
        {
            var keyboard = new DriverRig(new OniimaiAndroidUsbDriver(false, true));
            keyboard.Apply(DriverRig.Open(), w => w
                .Add(AndroidUsbRecordKind.Opened, OniimaiAndroidUsbBinding.TouchSlot, 1, 0, 0, Array.Empty<byte>())
                .Add(AndroidUsbRecordKind.StreamData, OniimaiAndroidUsbBinding.TouchSlot, 1, 1, 1, OniimaiFixtures.TouchFrame(0))
                .Add(AndroidUsbRecordKind.KeyEvent, 255, 0, 2, 2, new byte[] { 2, 1 }));
            Assert.That(keyboard.Input.ButtonStates[2], Is.True, "a key is held");
            var mask = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(mask, 1 << 5);
            keyboard.Apply(DriverRig.Open(AndroidUsbBatchFlags.RecordsDropped), w => w
                .Add(AndroidUsbRecordKind.KeyState, 255, 0, 3, 3, mask));
            keyboard.Apply(DriverRig.Open(), DriverRig.Binding, 2000);
            Assert.That(!keyboard.Input.ButtonStates[2] && keyboard.Input.ButtonStates[5], Is.True,
                "the authoritative key state releases the key and holds the new one");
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
