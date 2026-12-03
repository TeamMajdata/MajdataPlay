#nullable enable
using System;
using System.Collections.Generic;
using MajdataPlay.IO;
using MajdataPlay.IO.AndroidController;

/// <summary>Builds USB descriptor fixtures like the Java ControllerProfileRegistryTest.</summary>
internal static class UsbFixtures
{
    /// <summary>
    /// The golden version-1 batch: flags Reset | InputOpen, revision 0x0102030405060708, attachment 7, binding 3,
    /// dashboard 9, status 6, cutoff 1000, binding plan 5, then a 9-byte stream record of slot 0 and a 2-byte HID
    /// record of slot 1. Java's batch writer must produce the same bytes.
    /// </summary>
    internal const string GoldenBatchHex =
        "01 0A 3C 00 08 07 06 05 04 03 02 01 07 00 00 00 00 00 00 00 03 00 00 00 00 00 00 00 "
        + "09 00 00 00 00 00 00 00 06 00 00 00 E8 03 00 00 00 00 00 00 02 00 00 00 05 00 00 00 00 00 00 00 "
        + "01 00 00 00 11 00 00 00 00 00 00 00 01 00 00 00 00 00 00 00 DE 03 00 00 00 00 00 00 09 00 00 00 "
        + "28 00 00 00 00 00 00 00 29 "
        + "02 01 00 00 12 00 00 00 00 00 00 00 02 00 00 00 00 00 00 00 E3 03 00 00 00 00 00 00 02 00 00 00 "
        + "01 02";

    /// <summary>
    /// The golden version-1 key overflow batch: 129 owned key events overflowed Java's 128-event key queue, so the
    /// queued events were replaced by one key state record. Flags Reset | InputOpen | RecordsDropped, attachment 7,
    /// binding 3, dashboard 9, status 6, cutoff 1000, no binding plan, then a key state record of slot 255 with
    /// sequence 129, capture 228 and the four-byte little-endian held mask of managed button slot 5. Java's batch
    /// writer must produce the same bytes.
    /// </summary>
    internal const string GoldenKeyStateBatchHex =
        "01 0B 3C 00 00 00 00 00 00 00 00 00 07 00 00 00 00 00 00 00 03 00 00 00 00 00 00 00 "
        + "09 00 00 00 00 00 00 00 06 00 00 00 E8 03 00 00 00 00 00 00 01 00 00 00 00 00 00 00 00 00 00 00 "
        + "09 FF 00 00 00 00 00 00 00 00 00 00 81 00 00 00 00 00 00 00 E4 00 00 00 00 00 00 00 04 00 00 00 "
        + "20 00 00 00";

    /// <summary>Creates an IN endpoint at address 0x81.</summary>
    /// <param name="type">The transfer type.</param>
    /// <returns>The endpoint.</returns>
    internal static AndroidUsbEndpointDescriptor In(int type)
    {
        return new AndroidUsbEndpointDescriptor(0x81, type, 64);
    }

    /// <summary>Creates an OUT endpoint at address 0x01.</summary>
    /// <param name="type">The transfer type.</param>
    /// <returns>The endpoint.</returns>
    internal static AndroidUsbEndpointDescriptor Out(int type)
    {
        return new AndroidUsbEndpointDescriptor(0x01, type, 64);
    }

    /// <summary>Creates a HID interface.</summary>
    /// <param name="id">The interface number.</param>
    /// <param name="name">The interface string, or null.</param>
    /// <param name="reports">The report layout, or null.</param>
    /// <param name="endpoints">The endpoints.</param>
    /// <returns>The interface.</returns>
    internal static AndroidUsbInterfaceDescriptor Hid(int id, string? name, AndroidUsbHidReportLayout? reports,
                                                      params AndroidUsbEndpointDescriptor[] endpoints)
    {
        return new AndroidUsbInterfaceDescriptor(id, 0, 3, 0, 0, name, -1, reports, endpoints);
    }

    /// <summary>Creates a CDC ACM control interface.</summary>
    /// <param name="id">The interface number.</param>
    /// <param name="name">The interface string, or null.</param>
    /// <param name="data">The union data interface, or -1.</param>
    /// <returns>The interface.</returns>
    internal static AndroidUsbInterfaceDescriptor Cdc(int id, string? name, int data)
    {
        return new AndroidUsbInterfaceDescriptor(id, 0, 2, 2, 1, name, data, null, new[] { In(3) });
    }

    /// <summary>Creates a CDC data interface with bulk IN and OUT.</summary>
    /// <param name="id">The interface number.</param>
    /// <returns>The interface.</returns>
    internal static AndroidUsbInterfaceDescriptor Data(int id)
    {
        return new AndroidUsbInterfaceDescriptor(id, 0, 10, 0, 0, null, -1, null, new[] { In(2), Out(2) });
    }

    /// <summary>The interfaces of the recorded onii-mai controller.</summary>
    /// <param name="names">Whether the interface strings are known.</param>
    /// <returns>The interfaces.</returns>
    internal static List<AndroidUsbInterfaceDescriptor> OniimaiInterfaces(bool names)
    {
        return new List<AndroidUsbInterfaceDescriptor>
        {
            Hid(0, names ? "I/O CONTROL BD;15257;01;90;1831;6679A;00;GOUT=14_ADIN=8,E_ROTIN=4_COININ=2_SWIN=2,E_UQ1=41,6;" : null,
                null, In(3), Out(3)),
            Hid(1, names ? "onii-mai Keyboard" : null, null, In(3)),
            Hid(2, names ? "onii-mai NFC" : null, null, In(3)),
            Cdc(3, names ? "onii-mai Touch" : null, 4),
            Data(4),
            Cdc(5, names ? "onii-mai LED" : null, 6),
            Data(6),
            Cdc(7, names ? "onii-mai Command" : null, 8),
            Data(8),
        };
    }

    /// <summary>The recorded onii-mai controller: SEGA, "onii-mai controller", IO4-mode 3235:33.</summary>
    /// <param name="path">The device path.</param>
    /// <param name="permitted">Whether the permission is granted; the device strings are known only then.</param>
    /// <param name="names">Whether the interface strings are known.</param>
    /// <param name="attachment">The attachment token.</param>
    /// <param name="denied">Whether the permission was denied during this attachment.</param>
    /// <returns>The device.</returns>
    internal static AndroidUsbDeviceDescriptor Oniimai(string path, bool permitted, bool names, long attachment = 1,
                                                       bool denied = false)
    {
        return new AndroidUsbDeviceDescriptor(attachment, path, 3235, 33, permitted ? "SEGA" : null,
            permitted ? "onii-mai controller" : null, permitted, denied, OniimaiInterfaces(names));
    }

    /// <summary>Creates a device.</summary>
    /// <param name="path">The device path.</param>
    /// <param name="vendorId">The vendor ID.</param>
    /// <param name="productId">The product ID.</param>
    /// <param name="manufacturer">The manufacturer string, or null.</param>
    /// <param name="product">The product string, or null.</param>
    /// <param name="permitted">Whether the permission is granted.</param>
    /// <param name="interfaces">The interfaces.</param>
    /// <returns>The device.</returns>
    internal static AndroidUsbDeviceDescriptor Device(string path, int vendorId, int productId, string? manufacturer,
                                                      string? product, bool permitted,
                                                      List<AndroidUsbInterfaceDescriptor> interfaces)
    {
        return new AndroidUsbDeviceDescriptor(1, path, vendorId, productId, manufacturer, product, permitted, false, interfaces);
    }

    /// <summary>Creates a Maimoller device without strings.</summary>
    /// <param name="path">The device path.</param>
    /// <param name="permitted">Whether the permission is granted.</param>
    /// <param name="interfaces">The interfaces.</param>
    /// <returns>The device.</returns>
    internal static AndroidUsbDeviceDescriptor Maimoller(string path, bool permitted,
                                                         params AndroidUsbInterfaceDescriptor[] interfaces)
    {
        return Maimoller(path, permitted, 1, interfaces);
    }

    /// <summary>Creates a Maimoller device without strings.</summary>
    /// <param name="path">The device path.</param>
    /// <param name="permitted">Whether the permission is granted.</param>
    /// <param name="attachment">The attachment token.</param>
    /// <param name="interfaces">The interfaces.</param>
    /// <returns>The device.</returns>
    internal static AndroidUsbDeviceDescriptor Maimoller(string path, bool permitted, long attachment,
                                                         params AndroidUsbInterfaceDescriptor[] interfaces)
    {
        return new AndroidUsbDeviceDescriptor(attachment, path, 0x0E8F, 0x1224, null, null, permitted, false, interfaces);
    }

    /// <summary>A Dao report layout: report ID 1 when numbered, a 7-byte input and a 25-byte output payload.</summary>
    /// <param name="numbered">Whether report IDs are declared.</param>
    /// <returns>The layout.</returns>
    internal static AndroidUsbHidReportLayout DaoLayout(bool numbered)
    {
        var id = numbered ? 1 : 0;
        return new AndroidUsbHidReportLayout(numbered, new[] { new AndroidUsbHidReport(id, 7) },
            new[] { new AndroidUsbHidReport(id, 25) });
    }

    /// <summary>Builds an 8-byte Dao input report.</summary>
    /// <param name="reportId">The report ID slot.</param>
    /// <param name="sensorsA">The A1 to A8 sensor byte.</param>
    /// <param name="ring">The ring button byte.</param>
    /// <returns>The report.</returns>
    internal static byte[] DaoReport(byte reportId, byte sensorsA, byte ring)
    {
        return new byte[] { reportId, sensorsA, 0, 0, 0, 0, ring, 0 };
    }
}

/// <summary>A minimal profile for registry ordering tests.</summary>
internal sealed class StubProfile : IAndroidUsbControllerProfile
{
    /// <summary>Creates a profile.</summary>
    /// <param name="id">The identifier.</param>
    internal StubProfile(string id)
    {
        Id = id;
    }

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public IReadOnlyList<AndroidUsbCandidateRule> CandidateRules { get; } = new[] { AndroidUsbCandidateRule.ForDevice(1, 1) };

    /// <inheritdoc />
    public AndroidUsbProfileMatch Match(AndroidUsbDeviceDescriptor device, AndroidUsbInputMode inputMode)
    {
        return AndroidUsbProfileMatch.Unsupported;
    }
}

/// <summary>Records the output operations of a driver.</summary>
internal sealed class RecordingSink : IAndroidUsbOutputSink
{
    /// <summary>Gets the slots of the submitted payloads.</summary>
    internal List<int> Slots { get; } = new();
    /// <summary>Gets the handles of the submitted payloads.</summary>
    internal List<long> Handles { get; } = new();
    /// <summary>Gets the submitted payloads.</summary>
    internal List<byte[]> Payloads { get; } = new();
    /// <summary>Gets or sets whether payloads are accepted.</summary>
    internal bool Accept { get; set; } = true;

    /// <summary>Gets the renewal times passed to <see cref="Renew"/>.</summary>
    internal List<long> Renewals { get; } = new();
    /// <summary>Gets the game renewal time of each submitted payload, -1 for one submitted without it.</summary>
    internal List<long> FrameRenewals { get; } = new();

    /// <inheritdoc />
    public bool Submit(int slot, long handle, ReadOnlySpan<byte> payload)
    {
        Slots.Add(slot);
        Handles.Add(handle);
        Payloads.Add(payload.ToArray());
        FrameRenewals.Add(-1);
        return Accept;
    }

    /// <inheritdoc />
    public bool SubmitFrame(int slot, long handle, ReadOnlySpan<byte> payload, long renewedAtMs)
    {
        Slots.Add(slot);
        Handles.Add(handle);
        Payloads.Add(payload.ToArray());
        FrameRenewals.Add(renewedAtMs);
        return Accept;
    }

    /// <inheritdoc />
    public bool Renew(int slot, long handle, long renewedAtMs)
    {
        Renewals.Add(renewedAtMs);
        return Accept;
    }
}

/// <summary>Feeds encoded batches to a driver through <see cref="AndroidUsbBatchDispatcher"/>.</summary>
internal sealed class DriverRig
{
    /// <summary>The binding generation of the rig's driver.</summary>
    internal const long Binding = 1;

    /// <summary>The next record sequence number.</summary>
    private long _sequence = 100;
    /// <summary>The latest batch cutoff.</summary>
    private long _cutoff;

    /// <summary>Creates a rig.</summary>
    /// <param name="driver">The driver.</param>
    internal DriverRig(IAndroidUsbDriver driver)
    {
        Driver = driver;
    }

    /// <summary>Gets the driver.</summary>
    internal IAndroidUsbDriver Driver { get; }
    /// <summary>Gets the game input.</summary>
    internal AndroidControllerInputState Input { get; } = new();

    /// <summary>Returns open gameplay ingress plus extra flags.</summary>
    /// <param name="extra">The extra flags.</param>
    /// <returns>The flags.</returns>
    internal static AndroidUsbBatchFlags Open(AndroidUsbBatchFlags extra = AndroidUsbBatchFlags.None)
    {
        return AndroidUsbBatchFlags.InputOpen | extra;
    }

    /// <summary>Creates an onii-mai rig with touch handle 1 and IO4 handle 2, armed by neutral reports at time zero.</summary>
    /// <returns>The rig.</returns>
    internal static DriverRig ArmedOniimai()
    {
        var rig = new DriverRig(new GeneralAndroidUsbDriver(true, false));
        rig.OpenChannels((GeneralAndroidUsbBinding.TouchSlot, 1), (GeneralAndroidUsbBinding.Io4Slot, 2));
        rig.Apply(Open(), w => w.Add(AndroidUsbRecordKind.StreamData, 0, 1, 1, 0, OniimaiFixtures.TouchFrame(0))
            .Add(AndroidUsbRecordKind.HidReport, 1, 2, 1, 0, OniimaiFixtures.Io4Report(0, false)), Binding, 0);
        return rig;
    }

    /// <summary>Applies a batch that opens channels.</summary>
    /// <param name="channels">The slots and handles.</param>
    internal void OpenChannels(params (int Slot, long Handle)[] channels)
    {
        Apply(Open(), w =>
        {
            foreach (var (slot, handle) in channels)
            {
                w.Add(AndroidUsbRecordKind.Opened, slot, handle, 0, _cutoff, Array.Empty<byte>());
            }
        });
    }

    /// <summary>Applies a batch with one touch frame of the touch slot.</summary>
    /// <param name="handle">The touch handle.</param>
    /// <param name="sensors">The held sensors.</param>
    /// <param name="captureMs">The capture time, also the cutoff.</param>
    internal void Touch(long handle, long sensors, long captureMs)
    {
        Apply(Open(), w => w.Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.TouchSlot, handle, _sequence++,
            captureMs, OniimaiFixtures.TouchFrame(sensors)), Binding, captureMs);
    }

    /// <summary>Applies a batch without records.</summary>
    /// <param name="flags">The batch flags.</param>
    /// <param name="binding">The binding generation of the batch.</param>
    /// <param name="cutoffMs">The cutoff, or -1 to keep the previous one.</param>
    /// <returns>True when applied.</returns>
    internal bool Apply(AndroidUsbBatchFlags flags, long binding = Binding, long cutoffMs = -1)
    {
        return Apply(flags, _ => { }, binding, cutoffMs);
    }

    /// <summary>Applies a batch.</summary>
    /// <param name="flags">The batch flags.</param>
    /// <param name="records">Writes the records.</param>
    /// <param name="binding">The binding generation of the batch.</param>
    /// <param name="cutoffMs">The cutoff, or -1 to keep the previous one.</param>
    /// <returns>True when applied.</returns>
    internal bool Apply(AndroidUsbBatchFlags flags, Action<AndroidUsbBatchWriter> records, long binding = Binding,
                        long cutoffMs = -1)
    {
        if (cutoffMs >= 0)
        {
            _cutoff = cutoffMs;
        }
        var writer = new AndroidUsbBatchWriter();
        records(writer);
        var batch = writer.ToArray(flags, 1, 1, binding, 0, 6, _cutoff);
        return AndroidUsbBatchDispatcher.Apply(Driver, Binding, Input, batch, out _);
    }
}
