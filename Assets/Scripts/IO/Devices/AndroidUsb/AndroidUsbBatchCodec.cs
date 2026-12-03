#nullable enable
using System;
using System.Buffers.Binary;

namespace MajdataPlay.IO
{
    /// <summary>The kinds of batch records.</summary>
    internal enum AndroidUsbRecordKind
    {
        /// <summary>Bytes read from a CDC or raw bulk channel; chunk boundaries carry no meaning.</summary>
        StreamData = 1,
        /// <summary>One complete HID input report; byte 0 is the report ID, zero for an unnumbered report.</summary>
        HidReport = 2,
        /// <summary>One owned key event: the managed button slot, then 1 for down or 0 for up.</summary>
        KeyEvent = 3,
        /// <summary>Records of the channel were lost; the payload is the 32-bit number of lost records or bytes.</summary>
        Gap = 4,
        /// <summary>The channel was opened with the record's handle incarnation.</summary>
        Opened = 5,
        /// <summary>The channel's handle was closed.</summary>
        Closed = 6,
        /// <summary>The channel's handle failed; a required input channel triggers input recovery.</summary>
        Failed = 7,
        /// <summary>An output operation completed: the 64-bit operation, the 32-bit status (0 for success), then any returned bytes.</summary>
        OutputCompleted = 8,
        /// <summary>
        /// The authoritative held owned keys after key events were lost: the 32-bit little-endian mask by managed button
        /// slot. It replaces every key event queued before it.
        /// </summary>
        KeyState = 9,
    }


    /// <summary>The batch flags.</summary>
    [Flags]
    internal enum AndroidUsbBatchFlags
    {
        /// <summary>No flag.</summary>
        None = 0,
        /// <summary>At least one channel lost records; each affected channel also has a <see cref="AndroidUsbRecordKind.Gap"/> record.</summary>
        RecordsDropped = 1,
        /// <summary>The binding was lost, failed, resumed or replaced: every held control is released first.</summary>
        Reset = 2,
        /// <summary>The input waits until every required stream reported every control released.</summary>
        AwaitNeutral = 4,
        /// <summary>Gameplay ingress is open: the Activity is resumed and focused.</summary>
        InputOpen = 8,
        /// <summary>
        /// The final batch of a binding that already ended, such as by an unplug: its records are the ones the binding
        /// accepted before it ended, and every control they leave held is released after them.
        /// </summary>
        Unbound = 16,
    }

    /// <summary>The header of one batch drained by <c>pollUsb()</c>.</summary>
    internal readonly struct AndroidUsbBatchHeader
    {
        /// <summary>Creates a header.</summary>
        /// <param name="flags">The batch flags.</param>
        /// <param name="catalogueRevision">The latest descriptor catalogue revision.</param>
        /// <param name="attachment">The attachment token of the bound device, or zero.</param>
        /// <param name="bindingGeneration">The binding generation whose records follow, or zero.</param>
        /// <param name="dashboardToken">The diagnostic token of the live external dashboard, or zero.</param>
        /// <param name="transportStatus">The Java transport status code.</param>
        /// <param name="cutoffMs">The monotonic time up to which the records were captured.</param>
        /// <param name="recordCount">The number of records that follow.</param>
        /// <param name="bindingPlanId">
        /// The plan ID of the open plan that created <paramref name="bindingGeneration"/>, or zero.
        /// </param>
        internal AndroidUsbBatchHeader(AndroidUsbBatchFlags flags, long catalogueRevision, long attachment,
                                       long bindingGeneration, long dashboardToken, int transportStatus, long cutoffMs,
                                       int recordCount, long bindingPlanId)
        {
            Flags = flags;
            CatalogueRevision = catalogueRevision;
            Attachment = attachment;
            BindingGeneration = bindingGeneration;
            DashboardToken = dashboardToken;
            TransportStatus = transportStatus;
            CutoffMs = cutoffMs;
            RecordCount = recordCount;
            BindingPlanId = bindingPlanId;
        }

        /// <summary>Gets the batch flags.</summary>
        internal AndroidUsbBatchFlags Flags { get; }
        /// <summary>Gets the latest descriptor catalogue revision; a change means <c>usbDescriptors</c> has news.</summary>
        internal long CatalogueRevision { get; }
        /// <summary>Gets the attachment token of the bound device, or zero.</summary>
        internal long Attachment { get; }
        /// <summary>Gets the binding generation whose records follow, or zero; records are dispatched by it.</summary>
        internal long BindingGeneration { get; }
        /// <summary>Gets the diagnostic token of the live external dashboard, or zero.</summary>
        internal long DashboardToken { get; }
        /// <summary>Gets the Java transport status code.</summary>
        internal int TransportStatus { get; }
        /// <summary>Gets the monotonic time up to which the records were captured, in milliseconds.</summary>
        internal long CutoffMs { get; }
        /// <summary>Gets the number of records that follow.</summary>
        internal int RecordCount { get; }
        /// <summary>
        /// Gets the plan ID of the open plan that created <see cref="BindingGeneration"/>, or zero for no binding or
        /// one without a plan ID: the selection attributes every generation to the exact plan Java opened.
        /// </summary>
        internal long BindingPlanId { get; }
    }

    /// <summary>One batch record; its payload refers to the batch buffer.</summary>
    internal readonly ref struct AndroidUsbBatchRecord
    {
        /// <summary>Creates a record.</summary>
        /// <param name="kind">The record kind.</param>
        /// <param name="slot">The managed channel slot.</param>
        /// <param name="handle">The handle incarnation the record belongs to.</param>
        /// <param name="sequence">The per-channel sequence number.</param>
        /// <param name="captureMs">The monotonic capture time in milliseconds.</param>
        /// <param name="payload">The payload.</param>
        internal AndroidUsbBatchRecord(AndroidUsbRecordKind kind, int slot, long handle, long sequence, long captureMs,
                                       ReadOnlySpan<byte> payload)
        {
            Kind = kind;
            Slot = slot;
            Handle = handle;
            Sequence = sequence;
            CaptureMs = captureMs;
            Payload = payload;
        }

        /// <summary>Gets the record kind.</summary>
        internal AndroidUsbRecordKind Kind { get; }
        /// <summary>Gets the managed channel slot.</summary>
        internal int Slot { get; }
        /// <summary>Gets the handle incarnation the record belongs to; every open receives a new one.</summary>
        internal long Handle { get; }
        /// <summary>Gets the per-channel sequence number.</summary>
        internal long Sequence { get; }
        /// <summary>Gets the monotonic capture time in milliseconds.</summary>
        internal long CaptureMs { get; }
        /// <summary>Gets the payload.</summary>
        internal ReadOnlySpan<byte> Payload { get; }
    }

    /// <summary>
    /// The binary batch format of <c>pollUsb()</c>, version <see cref="Version"/>, every field little-endian. Java
    /// writes the same layout; the golden vectors of the validation tests pin it for both languages.
    /// <list type="table">
    /// <item><term>Header, <see cref="HeaderLength"/> bytes</term><description>
    /// 0 version (u8), 1 flags (u8), 2 header length (u16), 4 catalogue revision (i64), 12 attachment (i64),
    /// 20 binding generation (i64), 28 dashboard token (i64), 36 transport status (i32), 40 cutoff ms (i64),
    /// 48 record count (u32), 52 binding plan ID (i64).</description></item>
    /// <item><term>Record, <see cref="RecordHeaderLength"/> bytes then the payload</term><description>
    /// 0 kind (u8), 1 channel slot (u8), 2 reserved zero (u16), 4 handle incarnation (i64), 12 sequence (i64),
    /// 20 capture ms (i64), 28 payload length (u32), 32 payload.</description></item>
    /// </list>
    /// </summary>
    internal static class AndroidUsbBatchCodec
    {
        /// <summary>The batch format version.</summary>
        internal const byte Version = 1;
        /// <summary>The length of the batch header.</summary>
        internal const int HeaderLength = 60;
        /// <summary>The length of a record header.</summary>
        internal const int RecordHeaderLength = 32;

        /// <summary>Reads the header of a batch.</summary>
        /// <param name="batch">The batch.</param>
        /// <param name="header">Receives the header.</param>
        /// <returns>True when the batch starts with a supported header.</returns>
        internal static bool TryReadHeader(ReadOnlySpan<byte> batch, out AndroidUsbBatchHeader header)
        {
            header = default;
            if (batch.Length < HeaderLength || batch[0] != Version)
            {
                return false;
            }
            var headerLength = BinaryPrimitives.ReadUInt16LittleEndian(batch.Slice(2));
            if (headerLength < HeaderLength || headerLength > batch.Length)
            {
                return false;
            }
            var count = BinaryPrimitives.ReadUInt32LittleEndian(batch.Slice(48));
            if (count > int.MaxValue)
            {
                return false;
            }
            header = new AndroidUsbBatchHeader((AndroidUsbBatchFlags)batch[1],
                BinaryPrimitives.ReadInt64LittleEndian(batch.Slice(4)),
                BinaryPrimitives.ReadInt64LittleEndian(batch.Slice(12)),
                BinaryPrimitives.ReadInt64LittleEndian(batch.Slice(20)),
                BinaryPrimitives.ReadInt64LittleEndian(batch.Slice(28)),
                BinaryPrimitives.ReadInt32LittleEndian(batch.Slice(36)),
                BinaryPrimitives.ReadInt64LittleEndian(batch.Slice(40)),
                (int)count,
                BinaryPrimitives.ReadInt64LittleEndian(batch.Slice(52)));
            return true;
        }

        /// <summary>Returns the offset of the first record of a batch with a valid header.</summary>
        /// <param name="batch">The batch.</param>
        /// <returns>The declared header length.</returns>
        internal static int FirstRecordOffset(ReadOnlySpan<byte> batch)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(batch.Slice(2));
        }

        /// <summary>Reads the record at an offset.</summary>
        /// <param name="batch">The batch.</param>
        /// <param name="offset">The record offset; advanced past the record when it is complete.</param>
        /// <param name="record">Receives the record.</param>
        /// <returns>True when a complete record was read; false at the end or for a truncated record.</returns>
        internal static bool TryReadRecord(ReadOnlySpan<byte> batch, ref int offset, out AndroidUsbBatchRecord record)
        {
            record = default;
            if (offset < 0 || batch.Length - offset < RecordHeaderLength)
            {
                return false;
            }
            var data = batch.Slice(offset);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(28));
            if (length > (uint)(data.Length - RecordHeaderLength))
            {
                return false;
            }
            record = new AndroidUsbBatchRecord((AndroidUsbRecordKind)data[0], data[1],
                BinaryPrimitives.ReadInt64LittleEndian(data.Slice(4)),
                BinaryPrimitives.ReadInt64LittleEndian(data.Slice(12)),
                BinaryPrimitives.ReadInt64LittleEndian(data.Slice(20)),
                data.Slice(RecordHeaderLength, (int)length));
            offset += RecordHeaderLength + (int)length;
            return true;
        }

        /// <summary>Writes a batch header.</summary>
        /// <param name="destination">Receives <see cref="HeaderLength"/> bytes.</param>
        /// <param name="header">The header.</param>
        /// <exception cref="ArgumentException"><paramref name="destination"/> is too short.</exception>
        internal static void WriteHeader(Span<byte> destination, in AndroidUsbBatchHeader header)
        {
            if (destination.Length < HeaderLength)
            {
                throw new ArgumentException($"The batch header needs {HeaderLength} bytes.", nameof(destination));
            }
            destination.Slice(0, HeaderLength).Clear();
            destination[0] = Version;
            destination[1] = (byte)header.Flags;
            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(2), HeaderLength);
            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(4), header.CatalogueRevision);
            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(12), header.Attachment);
            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(20), header.BindingGeneration);
            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(28), header.DashboardToken);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(36), header.TransportStatus);
            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(40), header.CutoffMs);
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(48), (uint)header.RecordCount);
            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(52), header.BindingPlanId);
        }

        /// <summary>Writes one record.</summary>
        /// <param name="destination">Receives <see cref="RecordHeaderLength"/> bytes plus the payload.</param>
        /// <param name="kind">The record kind.</param>
        /// <param name="slot">The managed channel slot, 0 to 255.</param>
        /// <param name="handle">The handle incarnation.</param>
        /// <param name="sequence">The per-channel sequence number.</param>
        /// <param name="captureMs">The monotonic capture time in milliseconds.</param>
        /// <param name="payload">The payload.</param>
        /// <returns>The number of bytes written.</returns>
        /// <exception cref="ArgumentException"><paramref name="destination"/> is too short.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is out of range.</exception>
        internal static int WriteRecord(Span<byte> destination, AndroidUsbRecordKind kind, int slot, long handle,
                                        long sequence, long captureMs, ReadOnlySpan<byte> payload)
        {
            if (slot < 0 || slot > byte.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(slot), slot, "The channel slot must be 0 to 255.");
            }
            var length = RecordHeaderLength + payload.Length;
            if (destination.Length < length)
            {
                throw new ArgumentException("The record does not fit.", nameof(destination));
            }
            destination.Slice(0, RecordHeaderLength).Clear();
            destination[0] = (byte)kind;
            destination[1] = (byte)slot;
            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(4), handle);
            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(12), sequence);
            BinaryPrimitives.WriteInt64LittleEndian(destination.Slice(20), captureMs);
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(28), (uint)payload.Length);
            payload.CopyTo(destination.Slice(RecordHeaderLength));
            return length;
        }
    }

    /// <summary>Builds batches in the <see cref="AndroidUsbBatchCodec"/> format, for tests and fixtures.</summary>
    internal sealed class AndroidUsbBatchWriter
    {
        /// <summary>The records written so far.</summary>
        private byte[] _records = new byte[256];
        /// <summary>The number of record bytes written.</summary>
        private int _length;
        /// <summary>The number of records written.</summary>
        private int _count;

        /// <summary>Appends one record.</summary>
        /// <param name="kind">The record kind.</param>
        /// <param name="slot">The managed channel slot, 0 to 255.</param>
        /// <param name="handle">The handle incarnation.</param>
        /// <param name="sequence">The per-channel sequence number.</param>
        /// <param name="captureMs">The monotonic capture time in milliseconds.</param>
        /// <param name="payload">The payload.</param>
        /// <returns>This writer.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is out of range.</exception>
        internal AndroidUsbBatchWriter Add(AndroidUsbRecordKind kind, int slot, long handle, long sequence, long captureMs,
                                           ReadOnlySpan<byte> payload)
        {
            var needed = _length + AndroidUsbBatchCodec.RecordHeaderLength + payload.Length;
            if (needed > _records.Length)
            {
                Array.Resize(ref _records, Math.Max(needed, _records.Length * 2));
            }
            _length += AndroidUsbBatchCodec.WriteRecord(_records.AsSpan(_length), kind, slot, handle, sequence, captureMs, payload);
            _count++;
            return this;
        }

        /// <summary>Returns the batch: the header, whose record count is set to the records written, then the records.</summary>
        /// <param name="flags">The batch flags.</param>
        /// <param name="catalogueRevision">The descriptor catalogue revision.</param>
        /// <param name="attachment">The attachment token.</param>
        /// <param name="bindingGeneration">The binding generation.</param>
        /// <param name="dashboardToken">The dashboard token.</param>
        /// <param name="transportStatus">The transport status code.</param>
        /// <param name="cutoffMs">The cutoff time in milliseconds.</param>
        /// <param name="bindingPlanId">The plan ID of the plan that created the binding generation, or zero.</param>
        /// <returns>The encoded batch.</returns>
        internal byte[] ToArray(AndroidUsbBatchFlags flags, long catalogueRevision, long attachment, long bindingGeneration,
                                long dashboardToken, int transportStatus, long cutoffMs, long bindingPlanId = 0)
        {
            var batch = new byte[AndroidUsbBatchCodec.HeaderLength + _length];
            var header = new AndroidUsbBatchHeader(flags, catalogueRevision, attachment, bindingGeneration, dashboardToken,
                transportStatus, cutoffMs, _count, bindingPlanId);
            AndroidUsbBatchCodec.WriteHeader(batch, header);
            _records.AsSpan(0, _length).CopyTo(batch.AsSpan(AndroidUsbBatchCodec.HeaderLength));
            return batch;
        }
    }
}
