#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using MajdataPlay.IO;

namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Simulates the generic Java USB transport for the device checks: it publishes descriptor snapshots, binds plans,
    /// queues channel records into batches in the production format, acknowledges LED commands like the board, and
    /// records every call.
    /// </summary>
    internal sealed class FakeJavaUsbTransport : IAndroidUsbControllerTransport
    {
        /// <summary>One recorded selection.</summary>
        internal readonly struct Selection
        {
            /// <summary>Creates a selection.</summary>
            /// <param name="revision">The revision.</param>
            /// <param name="attachment">The attachment.</param>
            /// <param name="action">The action.</param>
            /// <param name="json">The plan or status JSON.</param>
            internal Selection(long revision, long attachment, int action, string json)
            {
                Revision = revision;
                Attachment = attachment;
                Action = action;
                Json = json;
            }

            /// <summary>Gets the revision.</summary>
            internal long Revision { get; }
            /// <summary>Gets the attachment.</summary>
            internal long Attachment { get; }
            /// <summary>Gets the action.</summary>
            internal int Action { get; }
            /// <summary>Gets the plan or status JSON.</summary>
            internal string Json { get; }
        }

        /// <summary>One recorded submission.</summary>
        internal readonly struct Submit
        {
            /// <summary>Creates a submission.</summary>
            /// <param name="handle">The handle.</param>
            /// <param name="operation">The operation.</param>
            /// <param name="kind">The kind.</param>
            /// <param name="payload">The payload.</param>
            internal Submit(long handle, long operation, int kind, byte[] payload)
                : this(handle, operation, kind, payload, Array.Empty<byte>(), -1)
            {
            }

            /// <summary>Creates a submission whose framing Java strips before the write.</summary>
            /// <param name="handle">The handle.</param>
            /// <param name="operation">The operation.</param>
            /// <param name="kind">The kind.</param>
            /// <param name="payload">The bytes Java writes, without the framing.</param>
            /// <param name="expectedReply">The expected reply of a command, or empty.</param>
            /// <param name="renewedAtMs">The renewal time of a frame, or -1.</param>
            internal Submit(long handle, long operation, int kind, byte[] payload, byte[] expectedReply, long renewedAtMs)
            {
                Handle = handle;
                Operation = operation;
                Kind = kind;
                Payload = payload;
                ExpectedReply = expectedReply;
                RenewedAtMs = renewedAtMs;
            }

            /// <summary>Gets the handle.</summary>
            internal long Handle { get; }
            /// <summary>Gets the operation.</summary>
            internal long Operation { get; }
            /// <summary>Gets the kind.</summary>
            internal int Kind { get; }
            /// <summary>Gets the payload.</summary>
            internal byte[] Payload { get; }
            /// <summary>Gets the expected reply of a command, or empty.</summary>
            internal byte[] ExpectedReply { get; }
            /// <summary>Gets the renewal time of a frame, or -1.</summary>
            internal long RenewedAtMs { get; }
            /// <summary>Gets whether the submission writes its payload.</summary>
            internal bool IsWrite => Kind == (int)AndroidUsbSubmitKind.Write || Kind == (int)AndroidUsbSubmitKind.Frame
                || Kind == (int)AndroidUsbSubmitKind.Command;
        }

        /// <summary>One recorded diagnostics publication.</summary>
        internal sealed class Published
        {
            /// <summary>Gets or sets the dashboard token.</summary>
            internal long Token { get; set; }
            /// <summary>Gets or sets the binding.</summary>
            internal long Binding { get; set; }
            /// <summary>Gets or sets the touch state.</summary>
            internal long Touch { get; set; }
            /// <summary>Gets or sets the buttons.</summary>
            internal int Buttons { get; set; }
            /// <summary>Gets or sets the flags.</summary>
            internal int Flags { get; set; }
            /// <summary>Gets or sets the status.</summary>
            internal int Status { get; set; }
            /// <summary>Gets or sets the touch deadline.</summary>
            internal long TouchUntil { get; set; }
            /// <summary>Gets or sets the button deadline.</summary>
            internal long ButtonsUntil { get; set; }
        }

        /// <summary>The source of attachment tokens.</summary>
        private long _nextAttachment;
        /// <summary>The source of binding generations.</summary>
        private long _nextBinding;
        /// <summary>The source of handles.</summary>
        private long _nextHandle = 20;
        /// <summary>The records of the next batch.</summary>
        private AndroidUsbBatchWriter _records = new();
        /// <summary>The I/O records of the LED channel.</summary>
        private AndroidUsbBatchWriter _io = new();
        /// <summary>The pending batch flags.</summary>
        private AndroidUsbBatchFlags _flags;
        /// <summary>Whether <see cref="_records"/> holds an input record: a report, stream bytes, a key or a gap.</summary>
        private bool _recordsHaveInput;
        /// <summary>The records of the binding the latest <see cref="Unbind"/> ended, kept for one final batch, or null.</summary>
        private AndroidUsbBatchWriter? _finalRecords;
        /// <summary>The flags of the ended binding's final batch.</summary>
        private AndroidUsbBatchFlags _finalFlags;
        /// <summary>The attachment of the ended binding.</summary>
        private long _finalAttachment;
        /// <summary>The generation of the ended binding.</summary>
        private long _finalBinding;
        /// <summary>The plan ID of the ended binding.</summary>
        private long _finalPlan;
        /// <summary>The snapshots by revision.</summary>
        private readonly Dictionary<long, string> _snapshots = new();
        /// <summary>The next record sequence.</summary>
        private long _sequence;
        /// <summary>The newest LED incarnation, also one whose open failed.</summary>
        private long _ledNewest;
        /// <summary>The LED incarnation before <see cref="_ledNewest"/>.</summary>
        private long _ledPrevious;
        /// <summary>The plan ID of the newest open plan Java accepted, by attachment.</summary>
        private readonly Dictionary<long, long> _acceptedPlans = new();

        /// <summary>Gets the session switch calls.</summary>
        internal List<(bool Enabled, string? Rules)> EnableCalls { get; } = new();
        /// <summary>Gets the selections.</summary>
        internal List<Selection> Selections { get; } = new();
        /// <summary>Gets the submissions.</summary>
        internal List<Submit> Submits { get; } = new();
        /// <summary>Gets the failed channel handles.</summary>
        internal List<long> FailedChannels { get; } = new();
        /// <summary>Gets the diagnostics publications.</summary>
        internal List<Published> Diagnostics { get; } = new();
        /// <summary>Gets the reported text focus values.</summary>
        internal List<bool> TextFocus { get; } = new();
        /// <summary>Gets the number of batch reads.</summary>
        internal int Polls { get; private set; }
        /// <summary>Gets the latest revision.</summary>
        internal long Revision { get; private set; }
        /// <summary>Gets the bound attachment.</summary>
        internal long Attachment { get; private set; }
        /// <summary>Gets the binding generation.</summary>
        internal long Binding { get; private set; }
        /// <summary>Gets the plan ID Java reports for the binding generation, or zero.</summary>
        internal long BindingPlan { get; private set; }
        /// <summary>Gets or sets the dashboard token.</summary>
        internal long Dashboard { get; set; }
        /// <summary>Gets or sets the capture cutoff.</summary>
        internal long Cutoff { get; set; } = 1000;
        /// <summary>Gets or sets whether gameplay ingress is open.</summary>
        internal bool InputOpen { get; set; } = true;
        /// <summary>Gets or sets whether latest-frame writes are accepted.</summary>
        internal bool AcceptWrites { get; set; } = true;
        /// <summary>Gets or sets whether batch reads throw, like a failing JNI call.</summary>
        internal bool FailPoll { get; set; }
        /// <summary>Gets or sets an action that queues records right before each batch read, like a streaming board.</summary>
        internal Action? BeforePoll { get; set; }
        /// <summary>Gets or sets whether the LED board stays silent.</summary>
        internal bool SilentLed { get; set; }
        /// <summary>Gets the current LED handle, or zero.</summary>
        internal long LedHandle { get; private set; }
        /// <summary>Gets the number of LED reopen requests.</summary>
        internal int Reopens { get; private set; }
        /// <summary>Gets or sets the number of LED reopen requests that fail before one succeeds.</summary>
        internal int FailReopens { get; set; }
        /// <summary>Gets the LED reopen requests Java rejected because they named a retired handle.</summary>
        internal int StaleReopens { get; private set; }
        /// <summary>Gets the worker times of the LED reopen requests, when <see cref="ReopenClock"/> is set.</summary>
        internal List<long> ReopenTimes { get; } = new();
        /// <summary>Gets or sets the clock recorded with each LED reopen request.</summary>
        internal Func<long>? ReopenClock { get; set; }
        /// <summary>Gets the number of settled submissions Java accepted.</summary>
        internal int Settles { get; private set; }
        /// <summary>Gets the latest diagnostics publication.</summary>
        internal Published? LastDiagnostics => Diagnostics.Count == 0 ? null : Diagnostics[Diagnostics.Count - 1];

        /// <summary>Publishes a catalogue revision with one device.</summary>
        /// <param name="device">The device; its attachment token is replaced by a new one.</param>
        /// <returns>The attachment token.</returns>
        internal long Attach(AndroidUsbDeviceDescriptor device)
        {
            var attachment = ++_nextAttachment;
            Publish(WithAttachment(device, attachment));
            return attachment;
        }

        /// <summary>Copies a device with another attachment token.</summary>
        /// <param name="device">The device.</param>
        /// <param name="attachment">The attachment token.</param>
        /// <returns>The copy.</returns>
        internal static AndroidUsbDeviceDescriptor WithAttachment(AndroidUsbDeviceDescriptor device, long attachment)
        {
            return new AndroidUsbDeviceDescriptor(attachment, device.DevicePath, device.VendorId, device.ProductId,
                device.Manufacturer, device.Product, device.IsPermitted, device.IsDenied, device.Interfaces);
        }

        /// <summary>Publishes a catalogue revision.</summary>
        /// <param name="devices">The devices.</param>
        internal void Publish(params AndroidUsbDeviceDescriptor[] devices)
        {
            Revision++;
            _snapshots[Revision] = SnapshotJson(Revision, devices);
        }

        /// <summary>Binds a plan Unity selected and opens its first channel.</summary>
        /// <param name="attachment">The attachment.</param>
        /// <param name="slot">The first channel slot.</param>
        /// <param name="reattached">Whether this is a physical reattachment.</param>
        /// <param name="planId">
        /// The plan ID of the plan Java binds, or -1 for the newest open plan it accepted for the attachment, zero
        /// without one.
        /// </param>
        /// <returns>The handle of the first channel.</returns>
        internal long Bind(long attachment, int slot, bool reattached = false, long planId = -1)
        {
            Binding = ++_nextBinding + 100;
            var newest = _acceptedPlans.TryGetValue(attachment, out var accepted) ? accepted : 0;
            BindingPlan = planId >= 0 ? planId : newest;
            Attachment = attachment;
            _records = new AndroidUsbBatchWriter();
            _recordsHaveInput = false;
            _flags |= AndroidUsbBatchFlags.Reset | (reattached ? AndroidUsbBatchFlags.AwaitNeutral : 0);
            return Open(slot);
        }

        /// <summary>
        /// Ends the binding. Like Java, the input records the binding accepted before it ended, with its other records, stay
        /// for one final batch of its generation flagged <see cref="AndroidUsbBatchFlags.Unbound"/>; one ended binding at a time.
        /// </summary>
        internal void Unbind()
        {
            if (Binding != 0 && InputOpen && _finalRecords is null && _recordsHaveInput)
            {
                _finalRecords = _records;
                _finalFlags = _flags;
                _finalAttachment = Attachment;
                _finalBinding = Binding;
                _finalPlan = BindingPlan;
                _flags &= ~AndroidUsbBatchFlags.RecordsDropped;
            }
            Binding = 0;
            BindingPlan = 0;
            Attachment = 0;
            LedHandle = 0;
            _records = new AndroidUsbBatchWriter();
            _recordsHaveInput = false;
            _flags |= AndroidUsbBatchFlags.Reset;
        }

        /// <summary>Opens a channel of the binding.</summary>
        /// <param name="slot">The slot.</param>
        /// <returns>The handle.</returns>
        internal long Open(int slot)
        {
            var handle = ++_nextHandle;
            Record(AndroidUsbRecordKind.Opened, slot, handle, Array.Empty<byte>());
            if (slot == GeneralAndroidUsbBinding.LedSlot)
            {
                LedHandle = handle;
                NewLedIncarnation(handle);
                _io.Add(AndroidUsbRecordKind.Opened, slot, handle, ++_sequence, Cutoff, Array.Empty<byte>());
            }
            return handle;
        }

        /// <summary>Fails the first open of an optional channel, as Java reports it: a failure record without an opened one.</summary>
        /// <param name="slot">The slot.</param>
        /// <returns>The incarnation of the failed open.</returns>
        internal long FailOpen(int slot)
        {
            var handle = ++_nextHandle;
            Record(AndroidUsbRecordKind.Failed, slot, handle, Array.Empty<byte>());
            if (slot == GeneralAndroidUsbBinding.LedSlot)
            {
                LedHandle = 0;
                NewLedIncarnation(handle);
                _io.Add(AndroidUsbRecordKind.Failed, slot, handle, ++_sequence, Cutoff, Array.Empty<byte>());
            }
            return handle;
        }

        /// <summary>
        /// Records a lifecycle event of the LED channel like Java: in the channel's <c>waitUsbIo</c> records and in the
        /// binding's batch, so the device always learns the newest handle.
        /// </summary>
        /// <param name="kind">The lifecycle kind.</param>
        /// <param name="handle">The handle.</param>
        private void LedEvent(AndroidUsbRecordKind kind, long handle)
        {
            _io.Add(kind, GeneralAndroidUsbBinding.LedSlot, handle, ++_sequence, Cutoff, Array.Empty<byte>());
            Record(kind, GeneralAndroidUsbBinding.LedSlot, handle, Array.Empty<byte>());
        }

        /// <summary>Records a new LED incarnation; only it and the one before it stay addressable, like Java's.</summary>
        /// <param name="handle">The incarnation.</param>
        private void NewLedIncarnation(long handle)
        {
            _ledPrevious = _ledNewest;
            _ledNewest = handle;
        }

        /// <summary>Queues a HID report.</summary>
        /// <param name="slot">The slot.</param>
        /// <param name="handle">The handle.</param>
        /// <param name="report">The report.</param>
        internal void Hid(int slot, long handle, byte[] report)
        {
            Record(AndroidUsbRecordKind.HidReport, slot, handle, report);
        }

        /// <summary>Queues stream bytes.</summary>
        /// <param name="slot">The slot.</param>
        /// <param name="handle">The handle.</param>
        /// <param name="bytes">The bytes.</param>
        internal void Stream(int slot, long handle, byte[] bytes)
        {
            Record(AndroidUsbRecordKind.StreamData, slot, handle, bytes);
        }

        /// <summary>Queues a gap.</summary>
        /// <param name="slot">The slot.</param>
        /// <param name="handle">The handle.</param>
        /// <param name="lost">The lost records.</param>
        internal void Gap(int slot, long handle, int lost)
        {
            Record(AndroidUsbRecordKind.Gap, slot, handle, BitConverter.GetBytes(lost));
            _flags |= AndroidUsbBatchFlags.RecordsDropped;
        }

        /// <summary>Queues an owned key event.</summary>
        /// <param name="buttonSlot">The button slot.</param>
        /// <param name="down">Whether pressed.</param>
        internal void Key(int buttonSlot, bool down)
        {
            Record(AndroidUsbRecordKind.KeyEvent, 255, 0, new[] { (byte)buttonSlot, (byte)(down ? 1 : 0) });
        }

        /// <summary>Queues an output completion.</summary>
        /// <param name="slot">The slot.</param>
        /// <param name="handle">The handle.</param>
        /// <param name="operation">The operation.</param>
        /// <param name="status">The status.</param>
        internal void Completed(int slot, long handle, long operation, int status)
        {
            var payload = new byte[12];
            BitConverter.GetBytes(operation).CopyTo(payload, 0);
            BitConverter.GetBytes(status).CopyTo(payload, 8);
            Record(AndroidUsbRecordKind.OutputCompleted, slot, handle, payload);
        }

        /// <summary>Closes the LED handle for a pause, as Java does after its pause steps.</summary>
        internal void SuspendLed()
        {
            LedEvent(AndroidUsbRecordKind.Closed, LedHandle);
            LedHandle = 0;
        }

        /// <summary>Reopens the LED channel on resume and announces the new handle.</summary>
        internal void ResumeLed()
        {
            LedHandle = ++_nextHandle;
            NewLedIncarnation(LedHandle);
            LedEvent(AndroidUsbRecordKind.Opened, LedHandle);
        }

        /// <summary>Returns the payloads written to a handle.</summary>
        /// <param name="handle">The handle.</param>
        /// <returns>The payloads.</returns>
        internal List<byte[]> Writes(long handle)
        {
            var writes = new List<byte[]>();
            foreach (var submit in Submits)
            {
                if (submit.Handle == handle && submit.IsWrite)
                {
                    writes.Add(submit.Payload);
                }
            }
            return writes;
        }

        /// <summary>Returns the LED command bytes written to every LED handle from a first one.</summary>
        /// <param name="first">The first LED handle.</param>
        /// <returns>The command bytes.</returns>
        internal List<int> Commands(long first)
        {
            var commands = new List<int>();
            foreach (var submit in Submits)
            {
                if (submit.Handle >= first && submit.IsWrite && submit.Payload.Length > 4 && submit.Payload[0] == 0xE0)
                {
                    commands.Add(OniimaiFixtures.Decode(submit.Payload)[3]);
                }
            }
            return commands;
        }

        /// <inheritdoc/>
        public void SetEnabled(bool enabled, string? candidateRulesJson)
        {
            EnableCalls.Add((enabled, candidateRulesJson));
        }

        /// <inheritdoc/>
        public sbyte[]? PollUsb()
        {
            Polls++;
            if (FailPoll)
            {
                throw new InvalidOperationException("pollUsb failed");
            }
            if (TakeFinalBatch() is { } final)
            {
                return final;
            }
            BeforePoll?.Invoke();
            var flags = _flags | (InputOpen ? AndroidUsbBatchFlags.InputOpen : 0);
            _flags = AndroidUsbBatchFlags.None;
            var batch = _records.ToArray(flags, Revision, Attachment, Binding, Dashboard,
                Binding == 0 ? 0 : AndroidUsbControllerDevice.StatusConnected, Cutoff, BindingPlan);
            _records = new AndroidUsbBatchWriter();
            _recordsHaveInput = false;
            Cutoff += 16;
            return ToSigned(batch);
        }

        /// <inheritdoc/>
        public string? UsbDescriptors(long revision)
        {
            return revision == Revision && _snapshots.TryGetValue(revision, out var json) ? json : null;
        }

        /// <inheritdoc/>
        public bool SelectUsb(long revision, long attachment, int action, string planJson)
        {
            Selections.Add(new Selection(revision, attachment, action, planJson));
            if (revision != Revision)
            {
                return false;
            }
            if (action == (int)AndroidUsbSelectionAction.Open)
            {
                _acceptedPlans[attachment] = PlanIdOf(planJson);
            }
            return true;
        }

        /// <summary>Reads the plan ID of a plan JSON as Java parses it.</summary>
        /// <param name="planJson">The plan JSON.</param>
        /// <returns>The plan ID, or zero when the plan names none.</returns>
        internal static long PlanIdOf(string planJson)
        {
            const string name = "\"planId\":";
            var start = planJson.IndexOf(name, StringComparison.Ordinal);
            if (start < 0)
            {
                return 0;
            }
            start += name.Length;
            var end = start;
            while (end < planJson.Length && char.IsDigit(planJson[end]))
            {
                end++;
            }
            var digits = planJson.Substring(start, end - start);
            return long.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        public bool SubmitUsb(long binding, long handle, long operation, int kind, sbyte[] payload)
        {
            var bytes = MemoryMarshal.Cast<sbyte, byte>(payload.AsSpan()).ToArray();
            // Like Java, a frame drops its renewal time and a command its expected reply before the write.
            var expectedReply = Array.Empty<byte>();
            var renewedAtMs = -1L;
            if (kind == (int)AndroidUsbSubmitKind.Frame && bytes.Length > sizeof(long))
            {
                renewedAtMs = BinaryPrimitives.ReadInt64LittleEndian(bytes);
                bytes = bytes.AsSpan(sizeof(long)).ToArray();
            }
            else if (kind == (int)AndroidUsbSubmitKind.Command && bytes.Length > 1 + bytes[0])
            {
                expectedReply = bytes.AsSpan(1, bytes[0]).ToArray();
                bytes = bytes.AsSpan(1 + expectedReply.Length).ToArray();
            }
            Submits.Add(new Submit(handle, operation, kind, bytes, expectedReply, renewedAtMs));
            if (binding != Binding)
            {
                return false;
            }
            if (kind == (int)AndroidUsbSubmitKind.Open)
            {
                if (handle != _ledNewest && (LedHandle != 0 || handle != _ledPrevious))
                {
                    StaleReopens++;
                    return false;
                }
                Reopens++;
                if (ReopenClock is not null)
                {
                    ReopenTimes.Add(ReopenClock());
                }
                if (LedHandle != 0)
                {
                    LedEvent(AndroidUsbRecordKind.Closed, LedHandle);
                    LedHandle = 0;
                }
                var opened = ++_nextHandle;
                NewLedIncarnation(opened);
                if (FailReopens > 0)
                {
                    FailReopens--;
                    LedEvent(AndroidUsbRecordKind.Failed, opened);
                    return false;
                }
                LedHandle = opened;
                LedEvent(AndroidUsbRecordKind.Opened, LedHandle);
                return true;
            }
            if (kind == (int)AndroidUsbSubmitKind.Renew)
            {
                return true;
            }
            if (kind == (int)AndroidUsbSubmitKind.Settled)
            {
                Settles++;
                return true;
            }
            if (handle != LedHandle || LedHandle == 0)
            {
                return AcceptWrites;
            }
            var body = OniimaiFixtures.Decode(bytes);
            var command = body[3];
            if (!SilentLed && command != 0x7D)
            {
                var reply = OniimaiFixtures.Ack(body[0], command, 1, 1,
                    command == 0xF0 ? Encoding.ASCII.GetBytes("15070-04xx") : Array.Empty<byte>());
                _io.Add(AndroidUsbRecordKind.StreamData, GeneralAndroidUsbBinding.LedSlot, handle, ++_sequence, Cutoff, reply);
            }
            return true;
        }

        /// <inheritdoc/>
        public sbyte[]? WaitUsbIo(long binding, long handle, int timeoutMs)
        {
            // Like Java, only the newest LED incarnation and the one before it address the channel.
            if (binding != Binding || (handle != _ledNewest && handle != _ledPrevious))
            {
                return null;
            }
            var batch = _io.ToArray(AndroidUsbBatchFlags.None, 0, 0, binding, 0, 0, Cutoff);
            _io = new AndroidUsbBatchWriter();
            return ToSigned(batch);
        }

        /// <inheritdoc/>
        public bool FailUsbChannel(long binding, long handle)
        {
            FailedChannels.Add(handle);
            if (handle == LedHandle)
            {
                LedEvent(AndroidUsbRecordKind.Closed, handle);
                LedHandle = 0;
            }
            return binding == Binding;
        }

        /// <inheritdoc/>
        public void PublishDiagnostics(long dashboard, long binding, long touch34, int buttons12, int flags, int status,
                                       long touchUntilMs, long buttonsUntilMs)
        {
            Diagnostics.Add(new Published
            {
                Token = dashboard,
                Binding = binding,
                Touch = touch34,
                Buttons = buttons12,
                Flags = flags,
                Status = status,
                TouchUntil = touchUntilMs,
                ButtonsUntil = buttonsUntilMs,
            });
        }

        /// <inheritdoc/>
        public void SetTextInputFocused(bool focused)
        {
            TextFocus.Add(focused);
        }

        /// <inheritdoc/>
        public void AttachWorkerThread()
        {
        }

        /// <inheritdoc/>
        public void DetachWorkerThread()
        {
        }

        /// <summary>Writes a snapshot in the format Java publishes.</summary>
        /// <param name="revision">The revision.</param>
        /// <param name="devices">The devices.</param>
        /// <returns>The JSON.</returns>
        internal static string SnapshotJson(long revision, IReadOnlyList<AndroidUsbDeviceDescriptor> devices)
        {
            var builder = new StringBuilder();
            builder.Append("{\"revision\":").Append(revision).Append(",\"pendingPermission\":0,\"devices\":[");
            for (var d = 0; d < devices.Count; d++)
            {
                var device = devices[d];
                builder.Append(d > 0 ? ",{" : "{");
                AndroidUsbJson.WriteProperty(builder, "attachment", device.Attachment, true);
                AndroidUsbJson.WriteProperty(builder, "path", device.DevicePath);
                AndroidUsbJson.WriteProperty(builder, "vendorId", device.VendorId);
                AndroidUsbJson.WriteProperty(builder, "productId", device.ProductId);
                AndroidUsbJson.WriteName(builder, "manufacturer", false);
                WriteString(builder, device.Manufacturer);
                AndroidUsbJson.WriteName(builder, "product", false);
                WriteString(builder, device.Product);
                AndroidUsbJson.WriteProperty(builder, "permitted", device.IsPermitted);
                AndroidUsbJson.WriteProperty(builder, "denied", device.IsDenied);
                builder.Append(",\"interfaces\":[");
                for (var i = 0; i < device.Interfaces.Count; i++)
                {
                    var descriptor = device.Interfaces[i];
                    builder.Append(i > 0 ? ",{" : "{");
                    AndroidUsbJson.WriteProperty(builder, "id", descriptor.Id, true);
                    AndroidUsbJson.WriteProperty(builder, "alternate", descriptor.AlternateSetting);
                    AndroidUsbJson.WriteProperty(builder, "class", descriptor.InterfaceClass);
                    AndroidUsbJson.WriteProperty(builder, "subclass", descriptor.InterfaceSubclass);
                    AndroidUsbJson.WriteProperty(builder, "protocol", descriptor.InterfaceProtocol);
                    AndroidUsbJson.WriteName(builder, "name", false);
                    WriteString(builder, descriptor.Name);
                    AndroidUsbJson.WriteProperty(builder, "cdcData", descriptor.CdcDataInterface);
                    builder.Append(",\"hid\":");
                    if (descriptor.HidReports is null)
                    {
                        builder.Append("null");
                    }
                    else
                    {
                        builder.Append("{\"numbered\":").Append(descriptor.HidReports.IsNumbered ? "true" : "false");
                        WriteReports(builder, "input", descriptor.HidReports.InputReports);
                        WriteReports(builder, "output", descriptor.HidReports.OutputReports);
                        builder.Append('}');
                    }
                    builder.Append(",\"endpoints\":[");
                    for (var e = 0; e < descriptor.Endpoints.Count; e++)
                    {
                        var endpoint = descriptor.Endpoints[e];
                        builder.Append(e > 0 ? ",{" : "{");
                        AndroidUsbJson.WriteProperty(builder, "address", endpoint.Address, true);
                        AndroidUsbJson.WriteProperty(builder, "type", endpoint.Type);
                        AndroidUsbJson.WriteProperty(builder, "maxPacket", endpoint.MaxPacketSize);
                        builder.Append('}');
                    }
                    builder.Append("]}");
                }
                builder.Append("]}");
            }
            builder.Append("]}");
            return builder.ToString();
        }

        /// <summary>Appends a string or null.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="value">The value.</param>
        private static void WriteString(StringBuilder builder, string? value)
        {
            if (value is null)
            {
                builder.Append("null");
            }
            else
            {
                AndroidUsbJson.WriteString(builder, value);
            }
        }

        /// <summary>Appends HID reports.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="name">The member name.</param>
        /// <param name="reports">The reports.</param>
        private static void WriteReports(StringBuilder builder, string name, IReadOnlyList<AndroidUsbHidReport> reports)
        {
            builder.Append(",\"").Append(name).Append("\":[");
            for (var i = 0; i < reports.Count; i++)
            {
                builder.Append(i > 0 ? ",{" : "{");
                builder.Append("\"id\":").Append(reports[i].ReportId).Append(",\"size\":").Append(reports[i].PayloadSize).Append('}');
            }
            builder.Append(']');
        }

        /// <summary>Queues a record of the binding.</summary>
        /// <param name="kind">The kind.</param>
        /// <param name="slot">The slot.</param>
        /// <param name="handle">The handle.</param>
        /// <param name="payload">The payload.</param>
        private void Record(AndroidUsbRecordKind kind, int slot, long handle, byte[] payload)
        {
            _records.Add(kind, slot, handle, ++_sequence, Cutoff, payload);
            _recordsHaveInput |= kind is AndroidUsbRecordKind.HidReport or AndroidUsbRecordKind.StreamData
                or AndroidUsbRecordKind.KeyEvent or AndroidUsbRecordKind.KeyState or AndroidUsbRecordKind.Gap;
        }

        /// <summary>
        /// Takes the final batch of the binding the latest <see cref="Unbind"/> ended, like Java: it names that binding and no
        /// catalogue revision; a closed gameplay ingress has dropped it.
        /// </summary>
        /// <returns>The final batch, or null when none waits.</returns>
        private sbyte[]? TakeFinalBatch()
        {
            var records = _finalRecords;
            _finalRecords = null;
            if (records is null || !InputOpen)
            {
                return null;
            }
            var flags = _finalFlags | AndroidUsbBatchFlags.Unbound | AndroidUsbBatchFlags.InputOpen;
            var batch = records.ToArray(flags, 0, _finalAttachment, _finalBinding, Dashboard, 0, Cutoff, _finalPlan);
            Cutoff += 16;
            return ToSigned(batch);
        }

        /// <summary>Converts bytes to the wrapper's signed bytes.</summary>
        /// <param name="bytes">The bytes.</param>
        /// <returns>The signed bytes.</returns>
        private static sbyte[] ToSigned(byte[] bytes)
        {
            return MemoryMarshal.Cast<byte, sbyte>(bytes.AsSpan()).ToArray();
        }
    }
}
