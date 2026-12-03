#nullable enable
using System;
using System.Collections.Generic;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;
using UnityEngine;

[assembly: AndroidUsbProfile(typeof(DaoAndroidUsbProfileFactory), DaoAndroidUsbProfile.Priority)]

namespace MajdataPlay.IO
{
    /// <summary>Creates the <see cref="DaoAndroidUsbProfile"/>; named by its assembly registration.</summary>
#if UNITY_5_3_OR_NEWER
    [UnityEngine.Scripting.Preserve]
#endif
    internal sealed class DaoAndroidUsbProfileFactory : IAndroidUsbControllerProfileFactory
    {
        /// <summary>Creates the factory.</summary>
#if UNITY_5_3_OR_NEWER
        [UnityEngine.Scripting.Preserve]
#endif
        public DaoAndroidUsbProfileFactory()
        {
        }

        /// <summary>Creates the profile.</summary>
        /// <returns>A new <see cref="DaoAndroidUsbProfile"/>.</returns>
        public IAndroidUsbControllerProfile Create()
        {
            return new DaoAndroidUsbProfile();
        }
    }

    /// <summary>
    /// The Dao controller on the Android USB host. Java only transports raw HID reports; the shared
    /// <see cref="DaoProtocol"/> codec decodes input and encodes output exactly as the Windows HidSharp device does.
    /// The controller is a composite device: interface 0 carries the numbered gameplay reports, while other HID
    /// interfaces, such as the configuration utility's diagnostic interface, are never bound. Input uses report ID 1,
    /// and LED output uses output report ID 1, sized to the descriptor, when the interface declares it.
    /// </summary>
    internal sealed class DaoAndroidUsbProfile : IAndroidUsbControllerProfile
    {
        /// <summary>The profile identifier.</summary>
        internal const string ProfileId = "dao";
        /// <summary>The matching priority: after the General profile, like the former Java registry.</summary>
        internal const int Priority = 200;
        /// <summary>The default Dao vendor ID.</summary>
        internal const int VendorId = 0x0E8F;
        /// <summary>The default Dao product ID.</summary>
        internal const int ProductId = 0x1224;
        /// <summary>The interface number of the gameplay HID interface.</summary>
        internal const int GameplayInterfaceId = 0;
        /// <summary>The report ID of the gameplay input and LED output reports.</summary>
        internal const int GameplayReportId = 1;
        /// <summary>The shortest compatible input report payload, excluding the report-ID byte.</summary>
        internal const int MinInputPayload = DaoProtocol.MinInputReportLength - 1;
        /// <summary>The shortest compatible output report payload, excluding the report-ID byte.</summary>
        internal const int MinOutputPayload = DaoProtocol.MinOutputReportLength - 1;

        /// <summary>
        /// The candidate rule: the Dao vendor and product ID. The kernel HID driver owns the gameplay interface, so its
        /// report descriptor is read by briefly claiming that interface; the other HID interfaces keep their shallow
        /// metadata and are never claimed for a probe.
        /// </summary>
        private static readonly AndroidUsbCandidateRule[] s_rules =
        {
            AndroidUsbCandidateRule.ForDeviceWithHidProbe(VendorId, ProductId, GameplayInterfaceId),
        };

        /// <inheritdoc />
        public string Id => ProfileId;

        /// <inheritdoc />
        public IReadOnlyList<AndroidUsbCandidateRule> CandidateRules => s_rules;

        /// <summary>
        /// Matches a device; HID report descriptors are only readable with the permission. The Dao HID report carries
        /// every button and sensor, so the input mode does not change the binding.
        /// </summary>
        /// <param name="device">The device.</param>
        /// <param name="inputMode">The user's button source; ignored.</param>
        /// <returns>The match result.</returns>
        public AndroidUsbProfileMatch Match(AndroidUsbDeviceDescriptor device, AndroidUsbInputMode inputMode)
        {
            if (device.VendorId != VendorId || device.ProductId != ProductId)
            {
                return AndroidUsbProfileMatch.Unsupported;
            }
            if (!device.IsPermitted)
            {
                return AndroidUsbProfileMatch.AwaitingPermission;
            }
            AndroidUsbInterfaceDescriptor? found = null;
            foreach (var candidate in device.Interfaces)
            {
                if (!IsCompatible(candidate))
                {
                    continue;
                }
                if (found is not null)
                {
                    return AndroidUsbProfileMatch.Ambiguous;
                }
                found = candidate;
            }
            return found is null ? AndroidUsbProfileMatch.Unsupported : AndroidUsbProfileMatch.Of(new DaoAndroidUsbBinding(device, found));
        }

        /// <summary>
        /// Returns whether an interface is the Dao gameplay HID interface: interface <see cref="GameplayInterfaceId"/>
        /// in alternate setting 0, with an interrupt IN endpoint and a numbered report layout whose input report
        /// <see cref="GameplayReportId"/> has at least <see cref="MinInputPayload"/> payload bytes. Output reports are
        /// optional, as for the standalone device.
        /// </summary>
        /// <param name="descriptor">The interface.</param>
        /// <returns>True for the gameplay interface.</returns>
        internal static bool IsCompatible(AndroidUsbInterfaceDescriptor descriptor)
        {
            if (descriptor.Id != GameplayInterfaceId || descriptor.AlternateSetting != 0)
            {
                return false;
            }
            if (!descriptor.IsHid || descriptor.HidReports is null || !descriptor.HidReports.IsNumbered)
            {
                return false;
            }
            if (descriptor.FindEndpoint(AndroidUsbEndpointDescriptor.TypeInterrupt, true) is null)
            {
                return false;
            }
            foreach (var report in descriptor.HidReports.InputReports)
            {
                if (report.ReportId == GameplayReportId && report.PayloadSize >= MinInputPayload)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Returns the output report that carries a Dao LED frame.</summary>
        /// <param name="descriptor">The interface.</param>
        /// <param name="report">
        /// Receives output report <see cref="GameplayReportId"/> of a numbered layout when it has at least
        /// <see cref="MinOutputPayload"/> payload bytes.
        /// </param>
        /// <returns>True when such a report exists.</returns>
        internal static bool TryFindOutputReport(AndroidUsbInterfaceDescriptor descriptor, out AndroidUsbHidReport report)
        {
            report = default;
            if (descriptor.HidReports is null || !descriptor.HidReports.IsNumbered)
            {
                return false;
            }
            foreach (var candidate in descriptor.HidReports.OutputReports)
            {
                if (candidate.ReportId == GameplayReportId && candidate.PayloadSize >= MinOutputPayload)
                {
                    report = candidate;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Returns whether an input report is a Dao gameplay report that can be decoded.</summary>
        /// <param name="report">The input report, including the report-ID byte.</param>
        /// <returns>
        /// True when the report holds at least <see cref="DaoProtocol.MinInputReportLength"/> bytes and starts with
        /// report ID <see cref="GameplayReportId"/>.
        /// </returns>
        internal static bool IsGameplayInput(ReadOnlySpan<byte> report)
        {
            return report.Length >= DaoProtocol.MinInputReportLength && report[0] == GameplayReportId;
        }

        /// <summary>
        /// Sizes an encoded output report to the descriptor, like the standalone HID path: the report-ID slot receives the
        /// descriptor's output report ID, and the payload is truncated or zero-padded to the declared size.
        /// </summary>
        /// <param name="report">The encoded report; byte 0 is the report-ID slot.</param>
        /// <param name="reportId">The descriptor's output report ID, zero when unnumbered.</param>
        /// <param name="sized">Receives the sized report: the declared payload size plus one byte.</param>
        /// <exception cref="ArgumentException"><paramref name="report"/> or <paramref name="sized"/> is empty.</exception>
        internal static void SizeOutput(ReadOnlySpan<byte> report, int reportId, Span<byte> sized)
        {
            if (report.IsEmpty || sized.IsEmpty)
            {
                throw new ArgumentException("A HID output report holds at least the report-ID slot.");
            }
            sized.Clear();
            sized[0] = (byte)reportId;
            var payload = Math.Min(sized.Length - 1, report.Length - 1);
            report.Slice(1, payload).CopyTo(sized.Slice(1));
        }
    }

    /// <summary>The verified HID interface of one Dao controller and its open plan.</summary>
    internal sealed class DaoAndroidUsbBinding : AndroidUsbControllerBinding
    {
        /// <summary>The managed slot of the HID channel.</summary>
        internal const int HidSlot = 0;
        /// <summary>The first delay before an output write is retried, in milliseconds.</summary>
        internal const int FirstOutputRetryMs = 250;
        /// <summary>The longest delay between output write retries, in milliseconds.</summary>
        internal const int MaxOutputRetryMs = 4000;
        /// <summary>The deadline of the terminal blackout write, in milliseconds.</summary>
        internal const int TerminalWriteDeadlineMs = 1000;
        /// <summary>
        /// How often Java writes an unchanged lit frame again, in milliseconds: the controller falls back to its idle
        /// lights after about 500 ms without an LED write.
        /// </summary>
        internal const int OutputRefreshIntervalMs = 400;

        /// <summary>Creates a binding.</summary>
        /// <param name="device">The device.</param>
        /// <param name="hid">The compatible HID interface.</param>
        internal DaoAndroidUsbBinding(AndroidUsbDeviceDescriptor device, AndroidUsbInterfaceDescriptor hid)
            : base(DaoAndroidUsbProfile.ProfileId, device)
        {
            Hid = hid;
            HasOutput = DaoAndroidUsbProfile.TryFindOutputReport(hid, out var report);
            OutputReportId = HasOutput ? report.ReportId : -1;
            OutputReportLength = HasOutput ? report.PayloadSize + 1 : 0;
        }

        /// <summary>Gets the compatible HID interface.</summary>
        internal AndroidUsbInterfaceDescriptor Hid { get; }
        /// <summary>Gets whether the controller accepts LED output reports.</summary>
        internal bool HasOutput { get; }
        /// <summary>Gets the LED output report ID, zero when unnumbered, or -1 without output.</summary>
        internal int OutputReportId { get; }
        /// <summary>Gets the LED output report length including the report-ID slot, or zero without output.</summary>
        internal int OutputReportLength { get; }

        /// <summary>
        /// Creates the plan: one HID channel with numbered gameplay input report <see cref="DaoAndroidUsbProfile.GameplayReportId"/>,
        /// which Java rechecks before opening, and latest-frame LED output on a 250 ms to 4 s retry,
        /// refreshed every <see cref="OutputRefreshIntervalMs"/> while lit, and a prearmed descriptor-sized blackout
        /// report. That HID output is the ring lighting, so its health is the lights' connection.
        /// </summary>
        /// <returns>The plan.</returns>
        internal override AndroidUsbOpenPlan CreateOpenPlan()
        {
            var layout = Hid.HidReports!;
            var output = Hid.FindEndpoint(AndroidUsbEndpointDescriptor.TypeInterrupt, false);
            var channel = new AndroidUsbChannelPlan(HidSlot, AndroidUsbTransferKind.Hid, Hid.Id)
            {
                InEndpoint = Hid.FindEndpoint(AndroidUsbEndpointDescriptor.TypeInterrupt, true)!.Address,
                OutEndpoint = output is null ? -1 : output.Address,
                HidNumbered = layout.IsNumbered,
                HidInputReportLength = layout.MaxInputReportLength,
                HidInputReportId = DaoAndroidUsbProfile.GameplayReportId,
                HidInputMinPayload = DaoAndroidUsbProfile.MinInputPayload,
            };
            if (HasOutput)
            {
                var dark = new byte[OutputReportLength];
                dark[0] = (byte)OutputReportId;
                var blackout = new[] { new AndroidUsbTerminalStep(dark, null, TerminalWriteDeadlineMs) };
                channel.HidOutputReportId = OutputReportId;
                channel.HidOutputReportLength = OutputReportLength;
                channel.OutputPolicy = AndroidUsbOutputPolicy.LatestFrame;
                channel.OutputRetryFirstMs = FirstOutputRetryMs;
                channel.OutputRetryMaxMs = MaxOutputRetryMs;
                channel.RefreshIntervalMs = OutputRefreshIntervalMs;
                channel.PauseSteps = blackout;
                channel.CloseSteps = blackout;
            }
            return new AndroidUsbOpenPlan(ProfileId, Device.Attachment, new[] { channel }, -1, Array.Empty<AndroidUsbKeyRoute>())
            {
                RingLightingSlot = HidSlot,
            };
        }

        /// <summary>Creates the driver of one opened binding generation.</summary>
        /// <returns>A new <see cref="DaoAndroidUsbDriver"/>.</returns>
        internal override IAndroidUsbDriver CreateDriver()
        {
            return new DaoAndroidUsbDriver(OutputReportId, OutputReportLength);
        }
    }

    /// <summary>
    /// The driver of one Dao binding generation. Every HID report holds the complete touch and button state and

    /// is observed in order; the change-only reports keep the held state through an empty batch, and a report that
    /// cannot be decoded is skipped. After a reset that awaits neutral, input arms with the first report that holds
    /// everything released. The desired lighting is encoded once per change, and again for a new binding, so raw bytes
    /// of an earlier controller never reach this one.
    /// </summary>
    internal sealed class DaoAndroidUsbDriver : IAndroidUsbDriver
    {
        /// <summary>The HID source.</summary>
        private const int HidSource = 0;

        /// <summary>The held input.</summary>
        private readonly AndroidUsbInputSources _sources = new(1, false);
        /// <summary>The touch states of one decoded report.</summary>
        private readonly bool[] _reportTouch = new bool[DaoProtocol.SensorCount];
        /// <summary>The button states of one decoded report.</summary>
        private readonly bool[] _reportButtons = new bool[DaoProtocol.ButtonCount];
        /// <summary>The encoded output report before sizing, at least as long as the descriptor's output report.</summary>
        private readonly byte[] _encoded;
        /// <summary>The descriptor-sized output report, or an empty array without output.</summary>
        private readonly byte[] _output;
        /// <summary>The latest ring colors.</summary>
        private readonly Color[] _colors = new Color[DaoProtocol.RingLedCount];
        /// <summary>The output report ID, or -1 without output.</summary>
        private readonly int _outputReportId;
        /// <summary>The latest cabinet brightness.</summary>
        private byte _cabinet;
        /// <summary>Whether lighting was set at least once.</summary>
        private bool _hasLighting;
        /// <summary>Whether the latest output report has not been accepted yet.</summary>
        private bool _outputPending;
        /// <summary>The current handle of the HID channel, or zero.</summary>
        private long _handle;
        /// <summary>Whether this driver logged its first output report that lights anything.</summary>
        private bool _litReportLogged;

        /// <summary>The leading output report bytes logged once: the report ID, the ring colors and the cabinet lights.</summary>
        private const int LoggedReportBytes = 32;

        /// <summary>Creates a released driver.</summary>
        /// <param name="outputReportId">The LED output report ID, zero when unnumbered, or -1 without output.</param>
        /// <param name="outputReportLength">The LED output report length including the report-ID slot.</param>
        internal DaoAndroidUsbDriver(int outputReportId, int outputReportLength)
        {
            _outputReportId = outputReportId;
            _output = outputReportId < 0 ? Array.Empty<byte>() : new byte[outputReportLength];
            // A long report carries the body and side brightness too, so the encoder sees the descriptor's length.
            _encoded = new byte[Math.Max(DaoProtocol.MinOutputReportLength, _output.Length)];
            _sources.Configure(HidSource, false, true, true);
        }

        /// <inheritdoc />
        public string ProfileId => DaoAndroidUsbProfile.ProfileId;
        /// <inheritdoc />
        public bool IsTouchConnected => _handle != 0;
        /// <inheritdoc />
        public bool IsButtonConnected => _handle != 0;
        /// <summary>Gets whether a lighting report waits to be accepted.</summary>
        internal bool IsOutputPending => _outputPending;

        /// <inheritdoc />
        public void Reset(AndroidControllerInputState input, bool awaitNeutral)
        {
            _sources.Reset(input, awaitNeutral);
        }

        /// <inheritdoc />
        public void BeginBatch(AndroidControllerInputState input, long cutoffMs)
        {
            _sources.Begin(input);
        }

        /// <inheritdoc />
        public void Consume(AndroidControllerInputState input, in AndroidUsbBatchRecord record)
        {
            if (record.Slot != DaoAndroidUsbBinding.HidSlot)
            {
                return;
            }
            switch (record.Kind)
            {
                case AndroidUsbRecordKind.Opened:
                    _handle = record.Handle;
                    _sources.Release(input, HidSource);
                    // A reopened handle receives the current lights again.
                    _outputPending = _hasLighting && _outputReportId >= 0;
                    return;
                case AndroidUsbRecordKind.Closed:
                case AndroidUsbRecordKind.Failed:
                    if (record.Handle == _handle)
                    {
                        _handle = 0;
                        _sources.Release(input, HidSource);
                    }
                    return;
            }
            if (_handle == 0 || record.Handle != _handle)
            {
                return;
            }
            if (record.Kind == AndroidUsbRecordKind.Gap)
            {
                _sources.MarkGap(HidSource);
                return;
            }
            // A report of another ID, such as a stray diagnostic report, never changes the held state.
            if (record.Kind != AndroidUsbRecordKind.HidReport || !DaoAndroidUsbProfile.IsGameplayInput(record.Payload)
                || !DaoProtocol.TryDecodeInput(record.Payload, _reportTouch, _reportButtons))
            {
                return;
            }
            var touch = 0L;
            for (var i = 0; i < _reportTouch.Length; i++)
            {
                if (_reportTouch[i])
                {
                    touch |= 1L << i;
                }
            }
            var buttons = 0;
            for (var i = 0; i < _reportButtons.Length; i++)
            {
                if (_reportButtons[i])
                {
                    buttons |= 1 << i;
                }
            }
            _sources.Report(input, HidSource, touch, buttons, record.CaptureMs);
        }

        /// <inheritdoc />
        public void EndBatch(AndroidControllerInputState input, long cutoffMs)
        {
            _sources.End(input, cutoffMs);
        }

        /// <inheritdoc />
        public bool TryTakeChannelFailure(out int slot, out long handle)
        {
            slot = -1;
            handle = 0;
            return false;
        }

        /// <inheritdoc />
        public void SetLighting(ReadOnlySpan<Color> ringColors, byte cabinetBrightness, long nowMs)
        {
            if (ringColors.Length < _colors.Length)
            {
                throw new ArgumentException("Eight ring colors are required.", nameof(ringColors));
            }
            var changed = !_hasLighting || _cabinet != cabinetBrightness;
            for (var i = 0; i < _colors.Length; i++)
            {
                if (_colors[i] != ringColors[i])
                {
                    _colors[i] = ringColors[i];
                    changed = true;
                }
            }
            _cabinet = cabinetBrightness;
            _hasLighting = true;
            if (!changed || _outputReportId < 0)
            {
                return;
            }
            DaoProtocol.EncodeOutput(_encoded, 0, _colors, _cabinet, 1f);
            DaoAndroidUsbProfile.SizeOutput(_encoded, _outputReportId, _output);
            _outputPending = true;
            LogFirstLitReport();
        }

        /// <summary>
        /// Logs the leading bytes of this binding's first encoded output report that lights anything, once, so the
        /// encoded bytes can be checked on a device. It runs when the report is encoded, before it is submitted to Java,
        /// so it does not prove that the controller received the report.
        /// </summary>
        private void LogFirstLitReport()
        {
            if (_litReportLogged || _output.Length <= 1)
            {
                return;
            }
            var lit = false;
            for (var i = 1; i < _output.Length && !lit; i++)
            {
                lit = _output[i] != 0;
            }
            if (!lit)
            {
                return;
            }
            _litReportLogged = true;
            var count = Math.Min(LoggedReportBytes, _output.Length);
            MajDebug.LogInfo(nameof(DaoAndroidUsbDriver),
                $"First encoded lit output report (bytes 0..{count - 1} of {_output.Length}): {BitConverter.ToString(_output, 0, count)}");
        }

        /// <summary>Copies the descriptor-sized lighting report.</summary>
        /// <param name="report">Receives the report.</param>
        /// <returns>The report length, zero without output.</returns>
        internal int CopyOutput(Span<byte> report)
        {
            _output.AsSpan().CopyTo(report);
            return _output.Length;
        }

        /// <inheritdoc />
        public void FlushOutput(long nowMs, IAndroidUsbOutputSink sink)
        {
            if (sink is null)
            {
                throw new ArgumentNullException(nameof(sink));
            }
            if (!_outputPending || _handle == 0)
            {
                return;
            }
            if (sink.Submit(DaoAndroidUsbBinding.HidSlot, _handle, _output))
            {
                _outputPending = false;
            }
        }

        /// <inheritdoc />
        public AndroidUsbDriverDiagnostics GetDiagnostics(long nowMs)
        {
            // A change-only stream never goes stale, so its held state stays valid until the next report.
            var live = _handle != 0;
            return new AndroidUsbDriverDiagnostics(_sources.PeekTouch(nowMs), _sources.PeekButtons(nowMs),
                _sources.PeekGated(nowMs), live, live);
        }
    }
}
