#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace MajdataPlay.IO
{
    /// <summary>A plain snapshot of one USB endpoint.</summary>
    internal sealed class AndroidUsbEndpointDescriptor
    {
        /// <summary>The control transfer type.</summary>
        internal const int TypeControl = 0;
        /// <summary>The isochronous transfer type.</summary>
        internal const int TypeIsochronous = 1;
        /// <summary>The bulk transfer type.</summary>
        internal const int TypeBulk = 2;
        /// <summary>The interrupt transfer type.</summary>
        internal const int TypeInterrupt = 3;
        /// <summary>The direction bit of an IN endpoint address.</summary>
        internal const int DirectionIn = 0x80;

        /// <summary>Creates an endpoint descriptor.</summary>
        /// <param name="address">The endpoint address, including the direction bit.</param>
        /// <param name="type">The transfer type.</param>
        /// <param name="maxPacketSize">The maximum packet size in bytes.</param>
        internal AndroidUsbEndpointDescriptor(int address, int type, int maxPacketSize)
        {
            Address = address;
            Type = type;
            MaxPacketSize = maxPacketSize;
        }

        /// <summary>Gets the endpoint address, including the direction bit.</summary>
        internal int Address { get; }
        /// <summary>Gets the transfer type, such as <see cref="TypeInterrupt"/>.</summary>
        internal int Type { get; }
        /// <summary>Gets the maximum packet size in bytes.</summary>
        internal int MaxPacketSize { get; }
        /// <summary>Gets whether this is an IN (device to host) endpoint.</summary>
        internal bool IsIn => (Address & DirectionIn) != 0;
    }

    /// <summary>One report of a HID report layout.</summary>
    internal readonly struct AndroidUsbHidReport
    {
        /// <summary>Creates a report.</summary>
        /// <param name="reportId">The report ID, zero when the layout is unnumbered.</param>
        /// <param name="payloadSize">The payload size in bytes, excluding the report-ID byte.</param>
        internal AndroidUsbHidReport(int reportId, int payloadSize)
        {
            ReportId = reportId;
            PayloadSize = payloadSize;
        }

        /// <summary>Gets the report ID, zero when the layout is unnumbered.</summary>
        internal int ReportId { get; }
        /// <summary>Gets the payload size in bytes, excluding the report-ID byte.</summary>
        internal int PayloadSize { get; }
    }

    /// <summary>
    /// The input and output report layout of a HID interface, parsed from its report descriptor by the Java worker.
    /// Payload sizes exclude the report-ID byte, so a numbered report is one byte longer on the wire.
    /// </summary>
    internal sealed class AndroidUsbHidReportLayout
    {
        /// <summary>Creates a layout.</summary>
        /// <param name="numbered">Whether the descriptor declares report IDs.</param>
        /// <param name="inputs">The input reports.</param>
        /// <param name="outputs">The output reports.</param>
        internal AndroidUsbHidReportLayout(bool numbered, IEnumerable<AndroidUsbHidReport> inputs,
                                           IEnumerable<AndroidUsbHidReport> outputs)
        {
            IsNumbered = numbered;
            InputReports = Sorted(inputs);
            OutputReports = Sorted(outputs);
        }

        /// <summary>Gets whether the descriptor declares report IDs.</summary>
        internal bool IsNumbered { get; }
        /// <summary>Gets the input reports in ascending ID order.</summary>
        internal IReadOnlyList<AndroidUsbHidReport> InputReports { get; }
        /// <summary>Gets the output reports in ascending ID order.</summary>
        internal IReadOnlyList<AndroidUsbHidReport> OutputReports { get; }

        /// <summary>
        /// Gets the largest input report on the wire, as HidSharp reports it: the payload plus the report-ID slot, which
        /// is present for unnumbered reports too.
        /// </summary>
        internal int MaxInputReportLength => MaxLength(InputReports);
        /// <summary>Gets the largest output report on the wire, including the report-ID slot.</summary>
        internal int MaxOutputReportLength => MaxLength(OutputReports);

        /// <summary>Copies reports into a list in ascending ID order.</summary>
        /// <param name="reports">The reports.</param>
        /// <returns>The sorted list.</returns>
        private static IReadOnlyList<AndroidUsbHidReport> Sorted(IEnumerable<AndroidUsbHidReport> reports)
        {
            var list = new List<AndroidUsbHidReport>(reports);
            list.Sort((left, right) => left.ReportId.CompareTo(right.ReportId));
            return list;
        }

        /// <summary>Returns the largest wire length of some reports.</summary>
        /// <param name="reports">The reports.</param>
        /// <returns>The payload plus one, or zero without reports.</returns>
        private static int MaxLength(IReadOnlyList<AndroidUsbHidReport> reports)
        {
            var max = 0;
            foreach (var report in reports)
            {
                max = Math.Max(max, report.PayloadSize + 1);
            }
            return max;
        }
    }

    /// <summary>A plain snapshot of one USB interface, its endpoints and, for HID interfaces, its report layout.</summary>
    internal sealed class AndroidUsbInterfaceDescriptor
    {
        /// <summary>The USB communications (CDC) interface class.</summary>
        internal const int ClassCdc = 2;
        /// <summary>The USB HID interface class.</summary>
        internal const int ClassHid = 3;
        /// <summary>The USB CDC data interface class.</summary>
        internal const int ClassCdcData = 10;
        /// <summary>The CDC abstract control model subclass.</summary>
        internal const int SubclassAcm = 2;

        /// <summary>Creates an interface descriptor.</summary>
        /// <param name="id">The interface number.</param>
        /// <param name="alternateSetting">The alternate setting.</param>
        /// <param name="interfaceClass">The interface class.</param>
        /// <param name="interfaceSubclass">The interface subclass.</param>
        /// <param name="interfaceProtocol">The interface protocol.</param>
        /// <param name="name">The interface string, or null while it cannot be read.</param>
        /// <param name="cdcDataInterface">The data interface named by a CDC union functional descriptor, or -1.</param>
        /// <param name="hidReports">The HID report layout, or null.</param>
        /// <param name="endpoints">The endpoints.</param>
        internal AndroidUsbInterfaceDescriptor(int id, int alternateSetting, int interfaceClass, int interfaceSubclass,
                                               int interfaceProtocol, string? name, int cdcDataInterface,
                                               AndroidUsbHidReportLayout? hidReports,
                                               IEnumerable<AndroidUsbEndpointDescriptor> endpoints)
        {
            Id = id;
            AlternateSetting = alternateSetting;
            InterfaceClass = interfaceClass;
            InterfaceSubclass = interfaceSubclass;
            InterfaceProtocol = interfaceProtocol;
            Name = name;
            CdcDataInterface = cdcDataInterface;
            HidReports = hidReports;
            Endpoints = new List<AndroidUsbEndpointDescriptor>(endpoints);
        }

        /// <summary>Gets the interface number.</summary>
        internal int Id { get; }
        /// <summary>Gets the alternate setting.</summary>
        internal int AlternateSetting { get; }
        /// <summary>Gets the interface class.</summary>
        internal int InterfaceClass { get; }
        /// <summary>Gets the interface subclass.</summary>
        internal int InterfaceSubclass { get; }
        /// <summary>Gets the interface protocol.</summary>
        internal int InterfaceProtocol { get; }
        /// <summary>Gets the interface string, or null while it cannot be read.</summary>
        internal string? Name { get; }
        /// <summary>Gets the data interface named by a CDC union functional descriptor, or -1.</summary>
        internal int CdcDataInterface { get; }
        /// <summary>Gets the HID report layout, or null when unavailable or not a HID interface.</summary>
        internal AndroidUsbHidReportLayout? HidReports { get; }
        /// <summary>Gets the endpoints.</summary>
        internal IReadOnlyList<AndroidUsbEndpointDescriptor> Endpoints { get; }
        /// <summary>Gets whether this is a HID interface with alternate setting zero.</summary>
        internal bool IsHid => AlternateSetting == 0 && InterfaceClass == ClassHid;
        /// <summary>Gets whether this is a CDC ACM control interface with alternate setting zero.</summary>
        internal bool IsCdcControl => AlternateSetting == 0 && InterfaceClass == ClassCdc && InterfaceSubclass == SubclassAcm;
        /// <summary>Gets the interface string trimmed and lowercased invariantly, or an empty string while it is unknown.</summary>
        internal string NormalizedName => Normalize(Name);

        /// <summary>
        /// Returns the first endpoint of a transfer type and direction. A plan passes the address of the endpoint it
        /// selected to Java, which claims exactly that endpoint.
        /// </summary>

        /// <param name="type">The transfer type, such as <see cref="AndroidUsbEndpointDescriptor.TypeInterrupt"/>.</param>
        /// <param name="isIn">True for an IN endpoint.</param>
        /// <returns>The endpoint, or null.</returns>
        internal AndroidUsbEndpointDescriptor? FindEndpoint(int type, bool isIn)
        {
            foreach (var endpoint in Endpoints)
            {
                if (endpoint.Type == type && endpoint.IsIn == isIn)
                {
                    return endpoint;
                }
            }
            return null;
        }

        /// <summary>Trims and lowercases a USB string invariantly.</summary>
        /// <param name="value">The string, or null.</param>
        /// <returns>The normalized string, or an empty string for null.</returns>
        internal static string Normalize(string? value)
        {
            return value is null ? string.Empty : value.Trim().ToLowerInvariant();
        }
    }

    /// <summary>
    /// A plain snapshot of one attached USB device. Before the permission Android exposes only shallow metadata, so
    /// strings may be null; full descriptors are read on the Java worker for permitted candidates only.
    /// </summary>
    internal sealed class AndroidUsbDeviceDescriptor
    {
        /// <summary>Creates a descriptor.</summary>
        /// <param name="attachment">The process-unique attachment token.</param>
        /// <param name="devicePath">The device path, such as <c>/dev/bus/usb/001/004</c>.</param>
        /// <param name="vendorId">The USB vendor ID.</param>
        /// <param name="productId">The USB product ID.</param>
        /// <param name="manufacturer">The manufacturer string, or null.</param>
        /// <param name="product">The product string, or null.</param>
        /// <param name="permitted">Whether the app holds the USB permission.</param>
        /// <param name="denied">Whether the user denied the permission during this attachment.</param>
        /// <param name="interfaces">The interfaces of the active configuration.</param>
        internal AndroidUsbDeviceDescriptor(long attachment, string devicePath, int vendorId, int productId,
                                            string? manufacturer, string? product, bool permitted, bool denied,
                                            IEnumerable<AndroidUsbInterfaceDescriptor> interfaces)
        {
            Attachment = attachment;
            DevicePath = devicePath ?? throw new ArgumentNullException(nameof(devicePath));
            VendorId = vendorId;
            ProductId = productId;
            Manufacturer = manufacturer;
            Product = product;
            IsPermitted = permitted;
            IsDenied = denied;
            Interfaces = new List<AndroidUsbInterfaceDescriptor>(interfaces);
        }

        /// <summary>Gets the process-unique attachment token; a reattached device receives a new one.</summary>
        internal long Attachment { get; }
        /// <summary>Gets the device path, which orders a deterministic selection.</summary>
        internal string DevicePath { get; }
        /// <summary>Gets the USB vendor ID.</summary>
        internal int VendorId { get; }
        /// <summary>Gets the USB product ID.</summary>
        internal int ProductId { get; }
        /// <summary>Gets the manufacturer string, or null while it cannot be read.</summary>
        internal string? Manufacturer { get; }
        /// <summary>Gets the product string, or null while it cannot be read.</summary>
        internal string? Product { get; }
        /// <summary>Gets whether the app holds the USB permission, so strings and HID report descriptors were readable.</summary>
        internal bool IsPermitted { get; }
        /// <summary>Gets whether the user denied the permission during this attachment.</summary>
        internal bool IsDenied { get; }
        /// <summary>Gets the interfaces of the active configuration.</summary>
        internal IReadOnlyList<AndroidUsbInterfaceDescriptor> Interfaces { get; }

        /// <summary>Returns the interfaces with alternate setting zero and an interface number.</summary>
        /// <param name="id">The interface number.</param>
        /// <returns>The matching interfaces; more than one means a malformed or ambiguous descriptor.</returns>
        internal List<AndroidUsbInterfaceDescriptor> FindInterfaces(int id)
        {
            var result = new List<AndroidUsbInterfaceDescriptor>();
            foreach (var candidate in Interfaces)
            {
                if (candidate.Id == id && candidate.AlternateSetting == 0)
                {
                    result.Add(candidate);
                }
            }
            return result;
        }
    }

    /// <summary>
    /// One immutable catalogue of attached candidate devices published by Java under a revision. The JSON form is
    /// <c>{"revision":r,"pendingPermission":a,"devices":[{"attachment":a,"path":p,"vendorId":v,"productId":i,"manufacturer":s|null,
    /// "product":s|null,"permitted":b,"denied":b,"interfaces":[{"id":n,"alternate":n,"class":n,"subclass":n,
    /// "protocol":n,"name":s|null,"cdcData":n,"hid":null|{"numbered":b,"input":[{"id":n,"size":n}],
    /// "output":[{"id":n,"size":n}]},"endpoints":[{"address":n,"type":n,"maxPacket":n}]}]}]}</c>; an endpoint's
    /// direction is bit 7 of its address.
    /// </summary>
    internal sealed class AndroidUsbDescriptorSnapshot
    {
        /// <summary>Creates a snapshot.</summary>
        /// <param name="revision">The catalogue revision.</param>
        /// <param name="devices">The attached candidate devices.</param>
        /// <param name="pendingPermission">The attachment token of the outstanding permission request, or zero.</param>
        internal AndroidUsbDescriptorSnapshot(long revision, IEnumerable<AndroidUsbDeviceDescriptor> devices,
                                              long pendingPermission = 0)
        {
            Revision = revision;
            Devices = new List<AndroidUsbDeviceDescriptor>(devices);
            PendingPermission = pendingPermission;
        }

        /// <summary>Gets the catalogue revision.</summary>
        internal long Revision { get; }
        /// <summary>Gets the attachment token of the outstanding permission request, or zero; one request is asked at a time.</summary>
        internal long PendingPermission { get; }
        /// <summary>Gets the attached candidate devices.</summary>
        internal IReadOnlyList<AndroidUsbDeviceDescriptor> Devices { get; }

        /// <summary>Parses a snapshot published by Java.</summary>
        /// <param name="json">The snapshot JSON.</param>
        /// <returns>The snapshot.</returns>
        /// <exception cref="FormatException">The JSON is malformed or misses a required property.</exception>
        internal static AndroidUsbDescriptorSnapshot Parse(string json)
        {
            var root = AndroidUsbJson.Parse(json);
            var devices = new List<AndroidUsbDeviceDescriptor>();
            foreach (var device in AndroidUsbJson.Array(root, "devices"))
            {
                devices.Add(ParseDevice(device));
            }
            return new AndroidUsbDescriptorSnapshot(AndroidUsbJson.Integer(root, "revision"), devices,
                AndroidUsbJson.Integer(root, "pendingPermission", 0));
        }

        /// <summary>Parses a snapshot, reporting malformed JSON as a failure instead of an exception.</summary>
        /// <param name="json">The snapshot JSON, or null when Java superseded the revision.</param>
        /// <param name="snapshot">Receives the snapshot, or null.</param>
        /// <returns>True when parsed.</returns>
        internal static bool TryParse(string? json, out AndroidUsbDescriptorSnapshot? snapshot)
        {
            snapshot = null;
            if (json is null)
            {
                return false;
            }
            try
            {
                snapshot = Parse(json);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>Parses one device.</summary>
        /// <param name="value">The device object.</param>
        /// <returns>The device.</returns>
        /// <exception cref="FormatException">The device is malformed.</exception>
        private static AndroidUsbDeviceDescriptor ParseDevice(object? value)
        {
            var interfaces = new List<AndroidUsbInterfaceDescriptor>();
            foreach (var entry in AndroidUsbJson.Array(value, "interfaces"))
            {
                interfaces.Add(ParseInterface(entry));
            }
            var path = AndroidUsbJson.String(value, "path") ?? throw new FormatException("A device misses its path.");
            return new AndroidUsbDeviceDescriptor(AndroidUsbJson.Integer(value, "attachment"), path,
                AndroidUsbJson.Int32(value, "vendorId"), AndroidUsbJson.Int32(value, "productId"),
                AndroidUsbJson.String(value, "manufacturer"), AndroidUsbJson.String(value, "product"),
                AndroidUsbJson.Boolean(value, "permitted", false), AndroidUsbJson.Boolean(value, "denied", false),
                interfaces);
        }

        /// <summary>Parses one interface.</summary>
        /// <param name="value">The interface object.</param>
        /// <returns>The interface.</returns>
        /// <exception cref="FormatException">The interface is malformed.</exception>
        private static AndroidUsbInterfaceDescriptor ParseInterface(object? value)
        {
            var endpoints = new List<AndroidUsbEndpointDescriptor>();
            foreach (var entry in AndroidUsbJson.Array(value, "endpoints"))
            {
                endpoints.Add(new AndroidUsbEndpointDescriptor(AndroidUsbJson.Int32(entry, "address"),
                    AndroidUsbJson.Int32(entry, "type"), AndroidUsbJson.Int32(entry, "maxPacket", 0)));
            }
            AndroidUsbHidReportLayout? layout = null;
            var hid = AndroidUsbJson.Property(value, "hid");
            if (hid is not null)
            {
                layout = new AndroidUsbHidReportLayout(AndroidUsbJson.Boolean(hid, "numbered", false),
                    ParseReports(hid, "input"), ParseReports(hid, "output"));
            }
            return new AndroidUsbInterfaceDescriptor(AndroidUsbJson.Int32(value, "id"),
                AndroidUsbJson.Int32(value, "alternate", 0), AndroidUsbJson.Int32(value, "class"),
                AndroidUsbJson.Int32(value, "subclass", 0), AndroidUsbJson.Int32(value, "protocol", 0),
                AndroidUsbJson.String(value, "name"), AndroidUsbJson.Int32(value, "cdcData", -1), layout, endpoints);
        }

        /// <summary>Parses the reports of one direction.</summary>
        /// <param name="hid">The HID layout object.</param>
        /// <param name="name">The direction property name.</param>
        /// <returns>The reports.</returns>
        /// <exception cref="FormatException">A report is malformed.</exception>
        private static List<AndroidUsbHidReport> ParseReports(object? hid, string name)
        {
            var reports = new List<AndroidUsbHidReport>();
            foreach (var entry in AndroidUsbJson.Array(hid, name))
            {
                reports.Add(new AndroidUsbHidReport(AndroidUsbJson.Int32(entry, "id"), AndroidUsbJson.Int32(entry, "size")));
            }
            return reports;
        }
    }

    /// <summary>The transfer kind of one channel of an open plan.</summary>
    internal enum AndroidUsbTransferKind
    {
        /// <summary>A CDC ACM serial port: a control interface for line coding and a data interface with bulk IN and OUT.</summary>
        CdcAcm = 1,
        /// <summary>A HID interface: interrupt IN reports, and output through interrupt OUT or the control SET_REPORT fallback.</summary>
        Hid = 2,
        /// <summary>Descriptor-selected raw bulk endpoints.</summary>
        RawBulk = 3,
        /// <summary>Descriptor-selected raw interrupt endpoints.</summary>
        RawInterrupt = 4,
        /// <summary>Bounded control IN and OUT transfers on an interface, returning the transferred bytes.</summary>
        Control = 5,
    }

    /// <summary>How the output of one channel is delivered.</summary>
    internal enum AndroidUsbOutputPolicy
    {
        /// <summary>The channel carries no output.</summary>
        None = 0,
        /// <summary>Independent frames: Java keeps the latest payload, serializes writes and retries on its own backoff.</summary>
        LatestFrame = 1,
        /// <summary>Acknowledged commands: a managed worker serializes them and matches every reply.</summary>
        Acknowledged = 2,
    }

    /// <summary>One fixed step of a terminal action, executed by Java before a handle is released.</summary>
    internal sealed class AndroidUsbTerminalStep
    {
        /// <summary>Creates a step.</summary>
        /// <param name="payload">The bytes to write.</param>
        /// <param name="expectedReply">The complete reply that confirms the step, or null when the write alone confirms it.</param>
        /// <param name="deadlineMs">How long the step may take, in milliseconds.</param>
        /// <exception cref="ArgumentNullException"><paramref name="payload"/> is null.</exception>
        internal AndroidUsbTerminalStep(byte[] payload, byte[]? expectedReply, int deadlineMs)
        {
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
            ExpectedReply = expectedReply;
            DeadlineMs = deadlineMs;
        }

        /// <summary>Gets the bytes to write.</summary>
        internal byte[] Payload { get; }
        /// <summary>Gets the complete reply that confirms the step, or null when the write alone confirms it.</summary>
        internal byte[]? ExpectedReply { get; }
        /// <summary>Gets how long the step may take, in milliseconds.</summary>
        internal int DeadlineMs { get; }
    }

    /// <summary>
    /// One channel of an open plan: the managed slot, the exact interfaces, alternate setting and endpoints, the
    /// transfer kind, the failure scope and the output policy, with the CDC line settings, the HID report-ID
    /// convention and the prearmed terminal steps that apply to its kind.
    /// </summary>
    internal sealed class AndroidUsbChannelPlan
    {
        /// <summary>Creates a channel plan with the defaults of a required input channel without output.</summary>
        /// <param name="slot">The managed channel slot that tags its batch records.</param>
        /// <param name="kind">The transfer kind.</param>
        /// <param name="interfaceId">The interface to claim; the CDC control interface for <see cref="AndroidUsbTransferKind.CdcAcm"/>.</param>
        internal AndroidUsbChannelPlan(int slot, AndroidUsbTransferKind kind, int interfaceId)
        {
            Slot = slot;
            Kind = kind;
            InterfaceId = interfaceId;
        }

        /// <summary>Gets the managed channel slot that tags its batch records.</summary>
        internal int Slot { get; }
        /// <summary>Gets the transfer kind.</summary>
        internal AndroidUsbTransferKind Kind { get; }
        /// <summary>Gets the interface to claim; the CDC control interface for <see cref="AndroidUsbTransferKind.CdcAcm"/>.</summary>
        internal int InterfaceId { get; }
        /// <summary>Gets or sets the alternate setting.</summary>
        internal int AlternateSetting { get; set; }
        /// <summary>Gets or sets the CDC data interface, or -1.</summary>
        internal int DataInterfaceId { get; set; } = -1;
        /// <summary>Gets or sets the IN endpoint address, or -1.</summary>
        internal int InEndpoint { get; set; } = -1;
        /// <summary>Gets or sets the OUT endpoint address, or -1; a HID channel then writes through SET_REPORT.</summary>
        internal int OutEndpoint { get; set; } = -1;
        /// <summary>Gets or sets whether the channel is required input: its failure recovers the whole input binding.</summary>
        internal bool IsRequiredInput { get; set; } = true;
        /// <summary>Gets or sets the output policy.</summary>
        internal AndroidUsbOutputPolicy OutputPolicy { get; set; }
        /// <summary>Gets or sets the first output retry delay of <see cref="AndroidUsbOutputPolicy.LatestFrame"/>, in milliseconds.</summary>
        internal int OutputRetryFirstMs { get; set; }
        /// <summary>Gets or sets the longest output retry delay of <see cref="AndroidUsbOutputPolicy.LatestFrame"/>, in milliseconds.</summary>
        internal int OutputRetryMaxMs { get; set; }
        /// <summary>
        /// Gets or sets how long a <see cref="AndroidUsbOutputPolicy.LatestFrame"/> frame stays shown after the game's
        /// last renewal, in milliseconds, before Java darkens it with the first pause step without Unity running; zero
        /// when frames never expire.
        /// </summary>
        internal int FrameLifetimeMs { get; set; }
        /// <summary>
        /// Gets or sets how often Java writes the last written <see cref="AndroidUsbOutputPolicy.LatestFrame"/> frame
        /// again while the channel is lit and resumed, in milliseconds, for controllers that fall back to their own
        /// lights without regular writes; zero when unchanged frames are written only once.
        /// </summary>
        internal int RefreshIntervalMs { get; set; }
        /// <summary>Gets or sets the CDC baud rate, or zero.</summary>
        internal int BaudRate { get; set; }
        /// <summary>Gets or sets the CDC data bits.</summary>
        internal int DataBits { get; set; } = 8;
        /// <summary>Gets or sets the CDC stop bits.</summary>
        internal int StopBits { get; set; } = 1;
        /// <summary>Gets or sets the CDC parity, zero for none.</summary>
        internal int Parity { get; set; }
        /// <summary>Gets or sets whether DTR is asserted.</summary>
        internal bool Dtr { get; set; }
        /// <summary>Gets or sets whether RTS is asserted.</summary>
        internal bool Rts { get; set; }
        /// <summary>Gets or sets the bytes written once the reader runs, or an empty array.</summary>
        internal byte[] StartupBytes { get; set; } = System.Array.Empty<byte>();
        /// <summary>Gets or sets the bytes written before the handle closes, or an empty array.</summary>
        internal byte[] ClosingBytes { get; set; } = System.Array.Empty<byte>();
        /// <summary>Gets or sets whether HID reports are numbered; unnumbered input then receives a synthetic zero report ID.</summary>
        internal bool HidNumbered { get; set; }
        /// <summary>Gets or sets the longest HID input report on the wire, including the report-ID slot, or zero.</summary>
        internal int HidInputReportLength { get; set; }
        /// <summary>
        /// Gets or sets the HID input report ID the driver consumes, zero when unnumbered, or -1 when the driver takes
        /// every input report. Java rejects the plan before opening when a required layout no longer declares it.
        /// </summary>
        internal int HidInputReportId { get; set; } = -1;
        /// <summary>Gets or sets the fewest payload bytes, without the report-ID slot, that <see cref="HidInputReportId"/> must declare.</summary>
        internal int HidInputMinPayload { get; set; }
        /// <summary>Gets or sets the HID output report ID, or -1 without HID output.</summary>
        internal int HidOutputReportId { get; set; } = -1;
        /// <summary>Gets or sets the HID output report length including the report-ID slot, or zero.</summary>
        internal int HidOutputReportLength { get; set; }
        /// <summary>Gets or sets the steps executed on pause, before the handle is suspended in the background.</summary>
        internal IReadOnlyList<AndroidUsbTerminalStep> PauseSteps { get; set; } = System.Array.Empty<AndroidUsbTerminalStep>();
        /// <summary>Gets or sets the steps executed on close, detach or destroy, before the handle is released.</summary>
        internal IReadOnlyList<AndroidUsbTerminalStep> CloseSteps { get; set; } = System.Array.Empty<AndroidUsbTerminalStep>();
    }

    /// <summary>One key routed from the controller keyboard to a managed button slot.</summary>
    internal readonly struct AndroidUsbKeyRoute
    {
        /// <summary>Creates a route.</summary>
        /// <param name="keyCode">The Android key code.</param>
        /// <param name="buttonSlot">The managed button slot, ordered like <see cref="ButtonZone"/>.</param>
        internal AndroidUsbKeyRoute(int keyCode, int buttonSlot)
        {
            KeyCode = keyCode;
            ButtonSlot = buttonSlot;
        }

        /// <summary>Gets the Android key code.</summary>
        internal int KeyCode { get; }
        /// <summary>Gets the managed button slot.</summary>
        internal int ButtonSlot { get; }
    }

    /// <summary>
    /// The plan Java executes for an <c>OPEN</c> selection: the profile, the attachment it was computed for and every
    /// channel, plus the keyboard routing when the controller keyboard supplies buttons. Java rechecks the revision,
    /// attachment, permission and endpoint ownership before it opens anything, rolls back partially opened required
    /// input channels, and recovers optional output channels on their own.
    /// </summary>
    internal sealed class AndroidUsbOpenPlan
    {
        /// <summary>The version of the plan JSON.</summary>
        internal const int Version = 1;

        /// <summary>Creates a plan.</summary>
        /// <param name="profileId">The profile identifier.</param>
        /// <param name="attachment">The attachment token of the device.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="keyboardInterface">The keyboard interface whose events are routed, or -1.</param>
        /// <param name="keyRoutes">The routed keys.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        internal AndroidUsbOpenPlan(string profileId, long attachment, IEnumerable<AndroidUsbChannelPlan> channels,
                                    int keyboardInterface, IEnumerable<AndroidUsbKeyRoute> keyRoutes)
        {
            ProfileId = profileId ?? throw new ArgumentNullException(nameof(profileId));
            Attachment = attachment;
            Channels = new List<AndroidUsbChannelPlan>(channels ?? throw new ArgumentNullException(nameof(channels)));
            KeyboardInterface = keyboardInterface;
            KeyRoutes = new List<AndroidUsbKeyRoute>(keyRoutes ?? throw new ArgumentNullException(nameof(keyRoutes)));
        }

        /// <summary>Gets the profile identifier.</summary>
        internal string ProfileId { get; }
        /// <summary>Gets the attachment token of the device.</summary>
        internal long Attachment { get; }
        /// <summary>Gets the channels.</summary>
        internal IReadOnlyList<AndroidUsbChannelPlan> Channels { get; }
        /// <summary>Gets the keyboard interface whose events are routed, or -1 when no key is routed.</summary>
        internal int KeyboardInterface { get; }
        /// <summary>Gets the routed keys.</summary>
        internal IReadOnlyList<AndroidUsbKeyRoute> KeyRoutes { get; }
        /// <summary>
        /// Gets or sets the slot of the output that shows the ring lighting and so decides whether the lights are
        /// connected, or -1 when the controller has no ring lighting. A profile declares it even when that output's
        /// interfaces are absent from the device, so another output, such as a ceiling light, never stands in for it.
        /// It stays in Unity and is not part of the plan JSON.
        /// </summary>
        internal int RingLightingSlot { get; set; } = -1;

        /// <summary>Returns the channel of a slot.</summary>
        /// <param name="slot">The managed channel slot.</param>
        /// <returns>The channel, or null.</returns>
        internal AndroidUsbChannelPlan? FindChannel(int slot)
        {
            foreach (var channel in Channels)
            {
                if (channel.Slot == slot)
                {
                    return channel;
                }
            }
            return null;
        }

        /// <summary>
        /// Serializes the plan's content without a plan ID; byte arrays are written as arrays of unsigned integers. Two
        /// plans with the same content serialize alike.
        /// </summary>
        /// <returns>The plan JSON.</returns>
        internal string ToJson()
        {
            return ToJson(0);
        }

        /// <summary>
        /// Serializes the plan for <c>selectUsb</c>; byte arrays are written as arrays of unsigned integers. Java names
        /// the plan ID in every batch of the binding generation the plan creates.
        /// </summary>
        /// <param name="planId">The plan ID that identifies this request, or zero to leave it out.</param>
        /// <returns>The plan JSON.</returns>
        internal string ToJson(long planId)
        {
            var builder = new StringBuilder(512);
            builder.Append('{');
            AndroidUsbJson.WriteProperty(builder, "version", Version, true);
            AndroidUsbJson.WriteProperty(builder, "profile", ProfileId);
            AndroidUsbJson.WriteProperty(builder, "attachment", Attachment);
            if (planId != 0)
            {
                AndroidUsbJson.WriteProperty(builder, "planId", planId);
            }
            AndroidUsbJson.WriteName(builder, "channels", false);
            builder.Append('[');
            for (var i = 0; i < Channels.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }
                WriteChannel(builder, Channels[i]);
            }
            builder.Append(']');
            AndroidUsbJson.WriteName(builder, "keyboard", false);
            if (KeyboardInterface < 0)
            {
                builder.Append("null");
            }
            else
            {
                builder.Append('{');
                AndroidUsbJson.WriteProperty(builder, "interface", KeyboardInterface, true);
                AndroidUsbJson.WriteName(builder, "keys", false);
                builder.Append('[');
                for (var i = 0; i < KeyRoutes.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }
                    builder.Append('{');
                    AndroidUsbJson.WriteProperty(builder, "keyCode", KeyRoutes[i].KeyCode, true);
                    AndroidUsbJson.WriteProperty(builder, "slot", KeyRoutes[i].ButtonSlot);
                    builder.Append('}');
                }
                builder.Append("]}");
            }
            builder.Append('}');
            return builder.ToString();
        }

        /// <summary>Appends one channel.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="channel">The channel.</param>
        private static void WriteChannel(StringBuilder builder, AndroidUsbChannelPlan channel)
        {
            builder.Append('{');
            AndroidUsbJson.WriteProperty(builder, "slot", channel.Slot, true);
            AndroidUsbJson.WriteProperty(builder, "kind", (int)channel.Kind);
            AndroidUsbJson.WriteProperty(builder, "interface", channel.InterfaceId);
            AndroidUsbJson.WriteProperty(builder, "alternate", channel.AlternateSetting);
            AndroidUsbJson.WriteProperty(builder, "dataInterface", channel.DataInterfaceId);
            AndroidUsbJson.WriteProperty(builder, "in", channel.InEndpoint);
            AndroidUsbJson.WriteProperty(builder, "out", channel.OutEndpoint);
            AndroidUsbJson.WriteProperty(builder, "requiredInput", channel.IsRequiredInput);
            AndroidUsbJson.WriteProperty(builder, "outputPolicy", (int)channel.OutputPolicy);
            AndroidUsbJson.WriteProperty(builder, "retryFirstMs", channel.OutputRetryFirstMs);
            AndroidUsbJson.WriteProperty(builder, "retryMaxMs", channel.OutputRetryMaxMs);
            AndroidUsbJson.WriteProperty(builder, "frameLifetimeMs", channel.FrameLifetimeMs);
            AndroidUsbJson.WriteProperty(builder, "refreshIntervalMs", channel.RefreshIntervalMs);

            AndroidUsbJson.WriteProperty(builder, "baud", channel.BaudRate);
            AndroidUsbJson.WriteProperty(builder, "dataBits", channel.DataBits);
            AndroidUsbJson.WriteProperty(builder, "stopBits", channel.StopBits);
            AndroidUsbJson.WriteProperty(builder, "parity", channel.Parity);
            AndroidUsbJson.WriteProperty(builder, "dtr", channel.Dtr);
            AndroidUsbJson.WriteProperty(builder, "rts", channel.Rts);
            AndroidUsbJson.WriteBytes(builder, "startup", channel.StartupBytes);
            AndroidUsbJson.WriteBytes(builder, "closing", channel.ClosingBytes);
            AndroidUsbJson.WriteProperty(builder, "hidNumbered", channel.HidNumbered);
            AndroidUsbJson.WriteProperty(builder, "hidInputLength", channel.HidInputReportLength);
            AndroidUsbJson.WriteProperty(builder, "hidInputId", channel.HidInputReportId);
            AndroidUsbJson.WriteProperty(builder, "hidInputMinPayload", channel.HidInputMinPayload);
            AndroidUsbJson.WriteProperty(builder, "hidOutputId", channel.HidOutputReportId);
            AndroidUsbJson.WriteProperty(builder, "hidOutputLength", channel.HidOutputReportLength);
            WriteSteps(builder, "pause", channel.PauseSteps);
            WriteSteps(builder, "close", channel.CloseSteps);
            builder.Append('}');
        }

        /// <summary>Appends terminal steps.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="name">The property name.</param>
        /// <param name="steps">The steps.</param>
        private static void WriteSteps(StringBuilder builder, string name, IReadOnlyList<AndroidUsbTerminalStep> steps)
        {
            AndroidUsbJson.WriteName(builder, name, false);
            builder.Append('[');
            for (var i = 0; i < steps.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }
                var step = steps[i];
                builder.Append('{');
                AndroidUsbJson.WriteBytes(builder, "payload", step.Payload, true);
                if (step.ExpectedReply is null)
                {
                    AndroidUsbJson.WriteName(builder, "reply", false);
                    builder.Append("null");
                }
                else
                {
                    AndroidUsbJson.WriteBytes(builder, "reply", step.ExpectedReply);
                }
                AndroidUsbJson.WriteProperty(builder, "deadlineMs", step.DeadlineMs);
                builder.Append('}');
            }
            builder.Append(']');
        }
    }
}
