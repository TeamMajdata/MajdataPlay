#nullable enable
using System;
using System.Collections.Generic;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using UnityEngine;

internal static partial class Program
{
    /// <summary>
    /// Checks the Android USB controller session through the linked production sources: live installation in
    /// <see cref="GameDeviceManager"/> beside an existing device, a single poll per frame, Maimoller reports decoded by
    /// the shared Dao codec, Dao LED output, and exact restoration on removal.
    /// </summary>
    static void VerifyAndroidUsbController()
    {
        ResetDeviceFactory();
        var ring = new FakeRing();
        typeof(GameDeviceManager).GetProperty("ButtonRing")!.SetValue(null, ring);
        var transport = new FakeAndroidUsbTransport { Profile = AndroidUsbControllerDevice.MaimollerProfileId };
        try
        {
            var republished = 0;
            Action count = () => republished++;
            GameDeviceManager.DevicesRepublished += count;
            var controller = GameDeviceManager.SetAndroidUsbController(transport)!;
            Check(controller != null && republished == 1, "Android USB session installs and republishes");
            Check(ReferenceEquals(GameDeviceManager.ButtonRing, controller!.ButtonRing)
                && ReferenceEquals(GameDeviceManager.TouchPanel, controller.TouchPanel)
                && ReferenceEquals(GameDeviceManager.LedDevice, controller.LedDevice), "Android USB session publishes three views");
            Check(ReferenceEquals(GameDeviceManager.FallbackButtonRing, ring), "Android USB session keeps the previous ring as fallback");

            var report = new byte[DaoProtocol.MinInputReportLength];
            report[1] = 0x80;
            report[6] = 0x01;
            transport.Batches.Enqueue(Batch(report, new byte[DaoProtocol.MinInputReportLength]));
            var colors = new Color[8];
            colors[2] = new Color(1, 0, 0);
            controller.LedDevice.WriteLeds(colors, 200);
            GameDeviceManager.OnPreUpdate();
            Check(transport.Polls == 1, "Android USB session is polled once for three views");
            Check(controller.TouchPanel.SensorClicks[7] == 1 && !controller.TouchPanel.IsSensorCurrentlyOn(7),
                "Maimoller tap inside one batch is one click without held state");
            Check(controller.ButtonRing.ButtonClicks[0] == 1, "Maimoller ring press is one click");
            var expected = new byte[DaoProtocol.MinOutputReportLength];
            DaoProtocol.EncodeOutput(expected, 0, colors, 200, 1f);
            Check(transport.Outputs.Count == 1 && SameBytes(transport.Outputs[0], expected), "Maimoller lights use the Dao encoder");

            var sensorClicks = new int[AndroidControllerFrame.LogicalSensorCount];
            sensorClicks[7] = 1;
            controller.TouchPanel.MergeClicks(sensorClicks);
            Check(sensorClicks[7] == 1, "Simultaneous phone and controller taps count once");

            GameDeviceManager.SetAndroidUsbController(null);
            GameDeviceManager.DevicesRepublished -= count;
            Check(republished == 2, "Android USB session removal republishes once");
            Check(GameDeviceManager.AndroidUsbController == null && ReferenceEquals(GameDeviceManager.ButtonRing, ring)
                && GameDeviceManager.TouchPanel == null && GameDeviceManager.LedDevice == null
                && GameDeviceManager.FallbackButtonRing == null, "Android USB session removal restores the previous devices");
            Check(transport.EnableCalls.Count == 2 && transport.EnableCalls[0] && !transport.EnableCalls[1],
                "Android USB session starts and stops Java once");
            GameDeviceManager.OnPreUpdate();
            Check(transport.Polls == 1, "Removed Android USB session is not ticked");
        }
        finally
        {
            GameDeviceManager.SetAndroidUsbController(null);
            ResetDeviceFactory();
        }
    }

    /// <summary>
    /// Checks that a Maimoller overflow whose retained report is too short to decode releases the held state, while an
    /// overflow with a valid retained report rebuilds it without a new press.
    /// </summary>
    static void VerifyAndroidUsbOverflowResync()
    {
        var transport = new FakeAndroidUsbTransport { Profile = AndroidUsbControllerDevice.MaimollerProfileId };
        using var device = new AndroidUsbControllerDevice(transport, () => 0f, () => false);
        var held = new byte[DaoProtocol.MinInputReportLength];
        held[1] = 0x80;
        held[6] = 0x01;
        transport.Batches.Enqueue(Batch(held));
        device.OnPreUpdate();
        Check(device.TouchPanel.IsSensorCurrentlyOn(7) && device.ButtonRing.IsButtonCurrentlyOn(0),
            "Maimoller held sensor and button before the overflow");

        var dropped = (byte)AndroidUsbControllerDevice.HidReportsDroppedFlag;
        transport.Batches.Enqueue(FlaggedBatch(dropped, new byte[] { 0, 1 }));
        device.OnPreUpdate();
        Check(!device.TouchPanel.IsSensorCurrentlyOn(7) && !device.ButtonRing.IsButtonCurrentlyOn(0),
            "Maimoller overflow with only a short report clears the stale held state");
        device.OnPreUpdate();
        Check(!device.TouchPanel.IsSensorCurrentlyOn(7), "Maimoller stale held state is never republished");

        transport.Batches.Enqueue(Batch(held));
        device.OnPreUpdate();
        transport.Batches.Enqueue(FlaggedBatch(dropped, held));
        device.OnPreUpdate();
        Check(device.TouchPanel.IsSensorCurrentlyOn(7) && device.TouchPanel.SensorClicks[7] == 0,
            "Maimoller overflow with a valid retained report keeps the held state without a new press");
    }

    /// <summary>Builds a Java HID report batch without flags for connection generation 1.</summary>
    /// <param name="reports">The reports in arrival order.</param>
    /// <returns>The batch as the generated wrapper returns it.</returns>
    static sbyte[] Batch(params byte[][] reports)
    {
        return FlaggedBatch(0, reports);
    }

    /// <summary>Builds a Java HID report batch for connection generation 1.</summary>
    /// <param name="flags">The batch flags.</param>
    /// <param name="reports">The reports in arrival order.</param>
    /// <returns>The batch as the generated wrapper returns it.</returns>
    static sbyte[] FlaggedBatch(byte flags, params byte[][] reports)
    {
        var bytes = new List<sbyte> { unchecked((sbyte)flags), 0, 0, 0, 1 };
        foreach (var report in reports)
        {
            bytes.Add((sbyte)report.Length);
            foreach (var value in report)
            {
                bytes.Add(unchecked((sbyte)value));
            }
        }
        return bytes.ToArray();
    }

    /// <summary>Compares a wrapper byte array with bytes.</summary>
    /// <param name="actual">The signed bytes.</param>
    /// <param name="expected">The unsigned bytes.</param>
    /// <returns>True when both hold the same values.</returns>
    static bool SameBytes(sbyte[] actual, byte[] expected)
    {
        if (actual.Length != expected.Length)
        {
            return false;
        }
        for (var i = 0; i < actual.Length; i++)
        {
            if (unchecked((byte)actual[i]) != expected[i])
            {
                return false;
            }
        }
        return true;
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
        public bool IsButtonCurrentlyOn(int index)
        {
            return false;
        }
    }

    /// <summary>Replays scripted HID batches and records the calls of the device.</summary>
    sealed class FakeAndroidUsbTransport : IAndroidUsbControllerTransport
    {
        /// <summary>Gets or sets the bound profile.</summary>
        public string Profile { get; set; } = string.Empty;
        /// <summary>Gets the batches returned by the next report reads.</summary>
        public Queue<sbyte[]> Batches { get; } = new();
        /// <summary>Gets the delivered output reports.</summary>
        public List<sbyte[]> Outputs { get; } = new();
        /// <summary>Gets the session switch calls.</summary>
        public List<bool> EnableCalls { get; } = new();
        /// <summary>Gets the number of input reads.</summary>
        public int Polls { get; private set; }

        /// <inheritdoc/>
        public void SetEnabled(bool enabled)
        {
            EnableCalls.Add(enabled);
        }
        /// <inheritdoc/>
        public long[]? PollInput()
        {
            Polls++;
            return new long[AndroidControllerFrame.FrameLength];
        }
        /// <inheritdoc/>
        public sbyte[]? PollHidReports()
        {
            Polls++;
            return Batches.Count > 0 ? Batches.Dequeue() : Batch();
        }
        /// <inheritdoc/>
        public void ReportDecodedInput(long buttons, long touch)
        {
        }
        /// <inheritdoc/>
        public bool SubmitHidOutput(sbyte[] report)
        {
            Outputs.Add((sbyte[])report.Clone());
            return true;
        }
        /// <inheritdoc/>
        public bool SubmitLights(int[] rgb)
        {
            return false;
        }
        /// <inheritdoc/>
        public int ControllerStatus()
        {
            return AndroidUsbControllerDevice.StatusConnected;
        }
        /// <inheritdoc/>
        public string ControllerProfile()
        {
            return Profile;
        }
        /// <inheritdoc/>
        public bool LightsConnected()
        {
            return Outputs.Count > 0;
        }
        /// <inheritdoc/>
        public void SetTextInputFocused(bool focused)
        {
        }
    }
}
