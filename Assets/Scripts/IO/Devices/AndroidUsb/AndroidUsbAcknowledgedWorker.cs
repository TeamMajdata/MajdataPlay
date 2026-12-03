#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using MajdataPlay.Diagnostics;

namespace MajdataPlay.IO
{
    /// <summary>
    /// The enabled-only managed output worker of one acknowledged output channel. On its own JVM-attached thread it
    /// advances the channel's <see cref="IAndroidUsbAcknowledgedSession"/>, submits commands with <c>submitUsb</c>
    /// and waits with the wakeable <c>waitUsbIo</c> for replies and write results, so a board that acknowledges every
    /// command completes a whole frame between two Unity frames without ever blocking the Unity main thread. Stopping
    /// never waits for the thread: it cancels the command channel at once, so no later call reaches Java, and the
    /// thread leaves its loop after the Java call in progress and detaches from the JVM. That call is usually the
    /// <c>waitUsbIo</c> wait of at most <see cref="MaxWaitMs"/>. A synchronous reopen of the channel in progress can take
    /// longer: it first waits for Java's channel lock, which a terminal action holds while it runs, such as a pause
    /// blackout that waits for every one of its acknowledgements, and then for up to the USB control-transfer timeout of
    /// each CDC setup transfer, one second per transfer. The Unity main thread never waits for any of this. A
    /// thread whose binding or channel ended, also because Java retired its address after several handle changes, leaves
    /// at once as well, never idling while attached; its owner then starts a worker for the newest handle. Tests run it
    /// without a thread through <see cref="Pump"/>.
    /// </summary>
    internal sealed class AndroidUsbAcknowledgedWorker : IDisposable
    {
        /// <summary>
        /// The longest <c>waitUsbIo</c> wait of one pump, in milliseconds, which bounds the reaction to a stop request
        /// while the worker waits; a synchronous reopen in progress is bounded instead by Java's channel lock, held by a
        /// running terminal action until its steps ended, and then by Java's USB transfer timeouts.
        /// </summary>
        internal const int MaxWaitMs = 50;

        /// <summary>The Java transport.</summary>
        private readonly IAndroidUsbControllerTransport _transport;
        /// <summary>The binding generation of the channel.</summary>
        private readonly long _binding;
        /// <summary>The command channel.</summary>
        private readonly CommandChannel _channel;
        /// <summary>The managed session.</summary>
        private readonly IAndroidUsbAcknowledgedSession _session;
        /// <summary>Returns the worker's monotonic time in milliseconds.</summary>
        private readonly Func<long> _clockMs;
        /// <summary>The worker thread, or null when pumped by a test.</summary>
        private readonly Thread? _thread;
        /// <summary>Whether the session was started.</summary>
        private bool _started;
        /// <summary>Whether the binding or channel is gone, so the worker thread leaves.</summary>
        private volatile bool _ended;
        /// <summary>Whether <see cref="Dispose"/> ran.</summary>
        private volatile bool _stopping;
        /// <summary>Whether the thread left its loop and detached from the JVM.</summary>
        private volatile bool _exited;

        /// <summary>Creates a worker for an acknowledged channel Java opened.</summary>
        /// <param name="transport">The Java transport.</param>
        /// <param name="binding">The binding generation.</param>
        /// <param name="slot">The managed channel slot.</param>
        /// <param name="handle">The handle Java announced when the channel opened.</param>
        /// <param name="outputs">The driver that creates the session.</param>
        /// <param name="clockMs">Returns the worker's monotonic time in milliseconds; null selects a stopwatch.</param>
        /// <param name="threaded">Whether the worker runs on its own thread; false lets a test call <see cref="Pump"/>.</param>
        /// <exception cref="ArgumentNullException"><paramref name="transport"/> or <paramref name="outputs"/> is null.</exception>
        /// <exception cref="InvalidOperationException">The driver created no session for the slot.</exception>
        internal AndroidUsbAcknowledgedWorker(IAndroidUsbControllerTransport transport, long binding, int slot, long handle,
                                              IAndroidUsbAcknowledgedOutputs outputs, Func<long>? clockMs, bool threaded)
            : this(transport, binding, slot, handle, true, outputs, clockMs, threaded)
        {
        }

        /// <summary>Creates a worker for an acknowledged channel.</summary>
        /// <param name="transport">The Java transport.</param>
        /// <param name="binding">The binding generation.</param>
        /// <param name="slot">The managed channel slot.</param>
        /// <param name="handle">The newest handle incarnation Java reported for the channel.</param>
        /// <param name="opened">Whether Java announced the handle as opened; false for a first open that failed, which the session reopens on its backoff.</param>
        /// <param name="outputs">The driver that creates the session.</param>
        /// <param name="clockMs">Returns the worker's monotonic time in milliseconds; null selects a stopwatch.</param>
        /// <param name="threaded">Whether the worker runs on its own thread; false lets a test call <see cref="Pump"/>.</param>
        /// <exception cref="ArgumentNullException"><paramref name="transport"/> or <paramref name="outputs"/> is null.</exception>
        /// <exception cref="InvalidOperationException">The driver created no session for the slot.</exception>
        internal AndroidUsbAcknowledgedWorker(IAndroidUsbControllerTransport transport, long binding, int slot, long handle,
                                              bool opened, IAndroidUsbAcknowledgedOutputs outputs, Func<long>? clockMs,
                                              bool threaded)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            if (outputs is null)
            {
                throw new ArgumentNullException(nameof(outputs));
            }
            _binding = binding;
            Slot = slot;
            _channel = new CommandChannel(transport, binding, handle, opened);
            _session = outputs.CreateAcknowledgedSession(slot, _channel)
                ?? throw new InvalidOperationException($"No acknowledged session for slot {slot}.");
            _clockMs = clockMs ?? CreateStopwatchClock();
            if (threaded)
            {
                _thread = new Thread(Run)
                {
                    IsBackground = true,
                    Name = "AndroidUsb-Ack-" + slot,
                };
                _thread.Start();
            }
        }

        /// <summary>Gets the managed channel slot.</summary>
        internal int Slot { get; }
        /// <summary>Gets whether the session delivers output now.</summary>
        internal bool IsReady => !_ended && _session.IsReady;
        /// <summary>Gets whether the latest connection failed and a reconnection is pending.</summary>
        internal bool IsFailed => !_ended && _session.IsFailed;
        /// <summary>Gets whether the binding or channel is gone.</summary>
        internal bool IsEnded => _ended;
        /// <summary>Gets whether the worker thread left its loop and detached from the JVM; true at once without a thread.</summary>
        internal bool IsExited => _thread is null || _exited;
        /// <summary>
        /// Gets the newest handle the worker knows for its channel, which addresses its Java calls; read it from another
        /// thread only after <see cref="IsEnded"/> returned true.
        /// </summary>
        internal long Address => _channel.Address;

        /// <summary>
        /// Runs one iteration: starts the session once, advances it, then waits at most <paramref name="maxWaitMs"/> for
        /// the channel's records and applies them in order.
        /// </summary>
        /// <param name="maxWaitMs">The longest wait in milliseconds; zero does not wait.</param>
        internal void Pump(int maxWaitMs)
        {
            if (_ended || _stopping)
            {
                return;
            }
            var now = _clockMs();
            if (!_started)
            {
                _started = true;
                _session.Start(now);
            }
            _session.Update(now);
            while (_channel.TryTakeDeferred(out var deferred))
            {
                Apply(deferred);
            }
            if (_stopping)
            {
                return;
            }
            var due = _session.NextDueMs;
            var before = _clockMs();
            var wait = due == long.MaxValue ? maxWaitMs : (int)Math.Max(0, Math.Min(maxWaitMs, due - before));
            var records = _transport.WaitUsbIo(_binding, _channel.Address, wait);
            if (records is null)
            {
                _ended = true;
                return;
            }
            _channel.ObserveTransportTime(records, before);
            if (!_stopping)
            {
                Apply(records);
            }
        }

        /// <summary>
        /// Stops the worker without waiting for its thread, so the Unity main thread never blocks: the command channel is
        /// cancelled at once, so no later submission, reopening or failure reaches Java, and the thread leaves after the
        /// Java call in progress and detaches from the JVM. While the thread waits for records that is at most
        /// <see cref="MaxWaitMs"/> later. A synchronous reopen in progress first waits for Java's channel lock, which a
        /// running terminal action such as a multi-acknowledgement pause blackout holds until its steps ended, then for
        /// up to the USB control-transfer timeout of one second per CDC setup transfer. The session is abandoned; Java
        /// runs the prearmed terminal steps itself.
        /// </summary>
        public void Dispose()
        {
            if (_stopping)
            {
                return;
            }
            _stopping = true;
            _channel.Cancel();
        }

        /// <summary>The thread loop; it leaves as soon as the worker stops or its binding or channel ended.</summary>
        private void Run()
        {
            var attached = false;
            try
            {
                _transport.AttachWorkerThread();
                attached = true;
                while (!_stopping && !_ended)
                {
                    Pump(MaxWaitMs);
                }
            }
            catch (Exception e)
            {
                _ended = true;
                MajDebug.LogError(nameof(AndroidUsbAcknowledgedWorker), $"Slot {Slot} output worker failed: {e.Message}");
            }
            finally
            {
                if (attached)
                {
                    try
                    {
                        _transport.DetachWorkerThread();
                    }
                    catch (Exception e)
                    {
                        MajDebug.LogWarning(nameof(AndroidUsbAcknowledgedWorker), "Detaching the worker failed: " + e.Message);
                    }
                }
                _exited = true;
            }
        }

        /// <summary>Applies the records of one <c>waitUsbIo</c> batch to the session in order.</summary>
        /// <param name="batch">The batch.</param>
        private void Apply(sbyte[] batch)
        {
            var bytes = MemoryMarshal.Cast<sbyte, byte>(batch.AsSpan());
            if (!AndroidUsbBatchCodec.TryReadHeader(bytes, out var header))
            {
                return;
            }
            var offset = AndroidUsbBatchCodec.FirstRecordOffset(bytes);
            var now = _clockMs();
            for (var i = 0; i < header.RecordCount; i++)
            {
                if (!AndroidUsbBatchCodec.TryReadRecord(bytes, ref offset, out var record))
                {
                    return;
                }
                switch (record.Kind)
                {
                    case AndroidUsbRecordKind.StreamData:
                        _session.Received(record.Handle, record.Payload, now);
                        break;
                    case AndroidUsbRecordKind.OutputCompleted:
                        if (record.Payload.Length >= 12 && BinaryPrimitives.ReadInt32LittleEndian(record.Payload.Slice(8)) == 1)
                        {
                            _session.Failed(record.Handle, now);
                        }
                        break;
                    case AndroidUsbRecordKind.Gap:
                    case AndroidUsbRecordKind.Failed:
                        _channel.Revoke(record.Handle);
                        _session.Failed(record.Handle, now);
                        break;
                    case AndroidUsbRecordKind.Closed:
                        _channel.Revoke(record.Handle);
                        _session.Closed(record.Handle, now);
                        break;
                    case AndroidUsbRecordKind.Opened:
                        if (_channel.Announce(record.Handle))
                        {
                            _session.Opened(record.Handle, now);
                        }
                        break;
                }
            }
        }

        /// <summary>Creates a monotonic millisecond clock.</summary>
        /// <returns>The clock.</returns>
        private static Func<long> CreateStopwatchClock()
        {
            var stopwatch = Stopwatch.StartNew();
            return () => stopwatch.ElapsedMilliseconds;
        }

        /// <summary>The command channel over <c>submitUsb</c> and <c>failUsbChannel</c>.</summary>
        private sealed class CommandChannel : IAndroidUsbCommandChannel
        {
            /// <summary>The empty payload of an open request.</summary>
            private static readonly sbyte[] s_empty = Array.Empty<sbyte>();

            /// <summary>The Java transport.</summary>
            private readonly IAndroidUsbControllerTransport _transport;
            /// <summary>The binding generation.</summary>
            private readonly long _binding;
            /// <summary>The records taken while opening, applied at the next pump.</summary>
            private readonly Queue<sbyte[]> _deferred = new();
            /// <summary>The handle announced last and not claimed yet, or zero.</summary>
            private long _announced;
            /// <summary>The newest handle ever announced; handles only grow.</summary>
            private long _newest;
            /// <summary>The next operation number.</summary>
            private long _operation;
            /// <summary>The handle the latest command was written to, or zero.</summary>
            private long _writtenHandle;
            /// <summary>The operation of the latest command written to <see cref="_writtenHandle"/>.</summary>
            private long _writtenOperation;
            /// <summary>Java's monotonic time minus the worker's at the latest batch, valid while <see cref="_hasOffset"/>.</summary>
            private long _transportOffset;
            /// <summary>Whether a batch related both clocks.</summary>
            private bool _hasOffset;
            /// <summary>Whether the worker stopped, so no call reaches Java any more; set from the Unity main thread.</summary>
            private volatile bool _cancelled;

            /// <summary>Creates a channel.</summary>
            /// <param name="transport">The Java transport.</param>
            /// <param name="binding">The binding generation.</param>
            /// <param name="handle">The newest handle incarnation Java reported for the channel.</param>
            /// <param name="opened">Whether Java announced the handle as opened, so the session may claim it at once.</param>
            internal CommandChannel(IAndroidUsbControllerTransport transport, long binding, long handle, bool opened)
            {
                _transport = transport;
                _binding = binding;
                _announced = opened ? handle : 0;
                _newest = handle;
            }

            /// <summary>Gets a handle that addresses the channel: the newest incarnation Java reported.</summary>
            internal long Address => _newest;

            /// <summary>Stops every later call to Java; any thread.</summary>
            internal void Cancel()
            {
                _cancelled = true;
            }

            /// <summary>Relates Java's clock to the worker's through the cutoff of a <c>waitUsbIo</c> batch.</summary>
            /// <param name="records">The batch, whose cutoff Java took when the wait began.</param>
            /// <param name="workerMs">The worker's time right before the wait began.</param>
            internal void ObserveTransportTime(sbyte[] records, long workerMs)
            {
                var bytes = MemoryMarshal.Cast<sbyte, byte>(records.AsSpan());
                if (AndroidUsbBatchCodec.TryReadHeader(bytes, out var header))
                {
                    _transportOffset = header.CutoffMs - workerMs;
                    _hasOffset = true;
                }
            }

            /// <inheritdoc />
            public bool TryToWorkerTime(long transportMs, out long workerMs)
            {
                workerMs = transportMs - _transportOffset;
                return _hasOffset;
            }

            /// <summary>Records a handle Java announced.</summary>
            /// <param name="handle">The handle.</param>
            /// <returns>True for a new handle; false for one announced before.</returns>
            internal bool Announce(long handle)
            {
                if (handle <= _newest)
                {
                    return false;
                }
                _newest = handle;
                _announced = handle;
                return true;
            }

            /// <summary>
            /// Forgets an announced handle that closed or failed before the session claimed it. A newer incarnation that
            /// failed before it ever opened becomes the address of later reopen requests, which Java accepts only from
            /// the newest incarnation.
            /// </summary>
            /// <param name="handle">The handle.</param>
            internal void Revoke(long handle)
            {
                if (_announced == handle)
                {
                    _announced = 0;
                }
                if (handle > _newest)
                {
                    _newest = handle;
                }
            }

            /// <summary>Takes records left over from an open.</summary>
            /// <param name="records">Receives the records.</param>
            /// <returns>True when records were left.</returns>
            internal bool TryTakeDeferred(out sbyte[] records)
            {
                if (_deferred.Count == 0)
                {
                    records = Array.Empty<sbyte>();
                    return false;
                }
                records = _deferred.Dequeue();
                return true;
            }

            /// <inheritdoc />
            public long Open()
            {
                if (_cancelled)
                {
                    return 0;
                }
                if (_announced != 0)
                {
                    var claimed = _announced;
                    _announced = 0;
                    return claimed;
                }
                if (!_transport.SubmitUsb(_binding, _newest, ++_operation, (int)AndroidUsbSubmitKind.Open, s_empty))
                {
                    return 0;
                }
                // Java opens synchronously and announces the new handle before it returns.
                var records = _cancelled ? null : _transport.WaitUsbIo(_binding, _newest, 0);
                if (records is null)
                {
                    return 0;
                }
                var opened = FindOpened(records);
                if (opened > _newest)
                {
                    _newest = opened;
                }
                _deferred.Enqueue(records);
                return opened;
            }

            /// <inheritdoc />
            /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedReply"/> is longer than 255 bytes.</exception>
            public bool Write(long handle, ReadOnlySpan<byte> payload, ReadOnlySpan<byte> expectedReply)
            {
                if (_cancelled)
                {
                    return false;
                }
                if (expectedReply.Length > byte.MaxValue)
                {
                    throw new ArgumentOutOfRangeException(nameof(expectedReply), expectedReply.Length,
                        "An expected reply holds at most 255 bytes.");
                }
                var operation = ++_operation;
                bool accepted;
                if (expectedReply.IsEmpty)
                {
                    var copy = new sbyte[payload.Length];
                    MemoryMarshal.Cast<byte, sbyte>(payload).CopyTo(copy);
                    accepted = _transport.SubmitUsb(_binding, handle, operation, (int)AndroidUsbSubmitKind.Write, copy);
                }
                else
                {
                    // The reply length, the exact reply, then the command.
                    var framed = new sbyte[1 + expectedReply.Length + payload.Length];
                    var bytes = MemoryMarshal.Cast<sbyte, byte>(framed.AsSpan());
                    bytes[0] = (byte)expectedReply.Length;
                    expectedReply.CopyTo(bytes.Slice(1));
                    payload.CopyTo(bytes.Slice(1 + expectedReply.Length));
                    accepted = _transport.SubmitUsb(_binding, handle, operation, (int)AndroidUsbSubmitKind.Command, framed);
                }
                if (accepted)
                {
                    _writtenHandle = handle;
                    _writtenOperation = operation;
                }
                return accepted;
            }

            /// <inheritdoc />
            public void Close(long handle)
            {
                if (!_cancelled)
                {
                    _transport.FailUsbChannel(_binding, handle);
                }
            }

            /// <inheritdoc />
            public void Settle(long handle)
            {
                // Names the latest command written to the handle, so Java never settles a command written after it.
                if (!_cancelled && handle != 0 && handle == _writtenHandle)
                {
                    _transport.SubmitUsb(_binding, handle, _writtenOperation, (int)AndroidUsbSubmitKind.Settled, s_empty);
                }
            }


            /// <summary>Returns the newest handle a batch announces.</summary>
            /// <param name="records">The batch.</param>
            /// <returns>The handle, or zero.</returns>
            private static long FindOpened(sbyte[] records)
            {
                var bytes = MemoryMarshal.Cast<sbyte, byte>(records.AsSpan());
                if (!AndroidUsbBatchCodec.TryReadHeader(bytes, out var header))
                {
                    return 0;
                }
                var offset = AndroidUsbBatchCodec.FirstRecordOffset(bytes);
                var opened = 0L;
                for (var i = 0; i < header.RecordCount && AndroidUsbBatchCodec.TryReadRecord(bytes, ref offset, out var record); i++)
                {
                    if (record.Kind == AndroidUsbRecordKind.Opened)
                    {
                        opened = Math.Max(opened, record.Handle);
                    }
                }
                return opened;
            }
        }
    }
}
