#nullable enable
using System;

namespace MajdataPlay.IO
{
    /// <summary>
    /// The acknowledged CDC connection of a General controller's LED board, as seen by
    /// <see cref="GeneralLedSession"/>. A handle receives a new non-zero incarnation on every open, so replies and
    /// failures of a retired handle can be told apart.
    /// </summary>
    internal interface IGeneralLedTransport
    {
        /// <summary>Opens a new handle of the LED board at <see cref="GeneralProtocol.LedBaudRate"/>, 8N1.</summary>
        /// <returns>The non-zero incarnation of the new handle, or zero when it could not be opened.</returns>
        long Open();

        /// <summary>Writes one encoded command.</summary>
        /// <param name="handle">The incarnation returned by <see cref="Open"/>.</param>
        /// <param name="packet">The encoded command.</param>
        /// <param name="expectedReply">
        /// The exact encoded acknowledgement of the command, which alone completes the command's reply before the
        /// transport's own terminal steps; empty when the reply is not known in full, such as for a query whose reply
        /// carries data, so only <see cref="Settled"/> completes it.
        /// </param>
        /// <returns>True when the bytes were written; false retires the handle.</returns>
        bool Write(long handle, ReadOnlySpan<byte> packet, ReadOnlySpan<byte> expectedReply);

        /// <summary>Closes a handle; its later replies and failures are ignored.</summary>
        /// <param name="handle">The incarnation returned by <see cref="Open"/>.</param>
        void Close(long handle);

        /// <summary>
        /// Declares that every reply the session waited for on a handle arrived, so no reply of a command written so
        /// far is outstanding when the transport runs its own terminal steps.
        /// </summary>
        /// <param name="handle">The incarnation returned by <see cref="Open"/>.</param>
        void Settled(long handle);
    }

    /// <summary>
    /// Drives one controller LED board without blocking: an explicit-time state machine that the I/O owner advances
    /// with <see cref="Update"/>, <see cref="Receive"/> and <see cref="ReadFailed"/>. Opening enables replies and
    /// requires the <see cref="GeneralProtocol.LedBoardIdentity"/> board information. While ready it renders the
    /// latest desired frame every <see cref="FrameIntervalMs"/>, writing only changed lamps, then the commit, and
    /// records the displayed frame only after every command was acknowledged; a frame not renewed for
    /// <see cref="FreshnessMs"/> is shown black, also when it expires while its commands are being acknowledged, such
    /// as with slow replies. A staged batch keeps the deadline of its own colors: only a renewal that asks for the same
    /// outputs the batch drives extends it, the eight ring lamps and, when driven, the cabinet light, never a newer
    /// desired frame of other colors, and never a field the board does not show, such as the level of a disabled
    /// cabinet light. Before each lamp command and before the commit that deadline is checked again, and expired colors
    /// are never committed: the batch is replaced by the latest fresh desired frame, or by black. A dark batch, which
    /// drives every output black, is the safe state and never expires: it finishes its lamps and its commit, however
    /// slow the replies, unless a fresh frame that lights an output replaces it at its deadline. The automatic blackout
    /// of an expired frame stands in for a missing frame only: a fresh frame that lights an output replaces it at the
    /// next command boundary. Every command carries its exact acknowledgement when it is known, so the transport
    /// can tell its reply from the reply of another command. A healthy board is queried every
    /// <see cref="HealthProbeIntervalMs"/>. Each command waits at most <see cref="AckTimeoutMs"/> for its reply, and a
    /// batch whose every command was acknowledged is declared settled to the transport. A
    /// refusal, a timeout or a read failure retires the handle, ignores late replies and reopens after 1, 2, 4 and then
    /// 8 seconds, without affecting input. In the background the lamps are blacked out once and reopening waits
    /// without touching USB. Stopping blacks out a healthy board before its handle closes. Not thread-safe; one owner
    /// calls every member.
    /// </summary>
    internal sealed class GeneralLedSession
    {
        /// <summary>The cadence of frame renders while the board is ready, in milliseconds.</summary>
        internal const long FrameIntervalMs = 33;
        /// <summary>How long a desired frame stays lit without renewal, in milliseconds.</summary>
        internal const long FreshnessMs = 1000;
        /// <summary>The interval between board information queries of a healthy board, in milliseconds.</summary>
        internal const long HealthProbeIntervalMs = 2000;
        /// <summary>How long a command waits for its reply, in milliseconds.</summary>
        internal const long AckTimeoutMs = 700;
        /// <summary>How long reopening waits while in the background before checking again, in milliseconds.</summary>
        internal const long BackgroundRetryMs = 1000;
        /// <summary>The largest shift of the one-second reopening backoff, so the delay stops at 8 seconds.</summary>
        internal const int MaxBackoffShift = 3;

        /// <summary>The most commands of one batch: eight lamps, the commit, the cabinet light and the health query.</summary>
        private const int MaxBatchCommands = GeneralProtocol.RingLampCount + 3;

        /// <summary>The LED board connection.</summary>
        private readonly IGeneralLedTransport _transport;
        /// <summary>The LED board node address.</summary>
        private readonly int _node;
        /// <summary>The first LED index of the ring.</summary>
        private readonly int _ledBase;
        /// <summary>The reply parser of the current handle.</summary>
        private readonly GeneralLedReplyParser _parser = new();
        /// <summary>The latest desired game frame.</summary>
        private readonly int[] _desired = new int[GeneralProtocol.LightingFrameLength];
        /// <summary>The frame of the batch in flight, recorded as displayed once the batch is acknowledged.</summary>
        private readonly int[] _pending = new int[GeneralProtocol.LightingFrameLength];
        /// <summary>The physical frame the board displays, valid while <see cref="_hasLast"/>.</summary>
        private readonly int[] _last = new int[GeneralProtocol.LightingFrameLength];
        /// <summary>The scratch game frame of a render.</summary>
        private readonly int[] _render = new int[GeneralProtocol.LightingFrameLength];
        /// <summary>The scratch physical frame of a renewal, compared with the staged outputs.</summary>
        private readonly int[] _renewal = new int[GeneralProtocol.LightingFrameLength];
        /// <summary>The command bytes of the batch in flight.</summary>
        private readonly byte[] _commands = new byte[MaxBatchCommands];
        /// <summary>The payloads of the batch in flight, four bytes per command.</summary>
        private readonly byte[] _payloads = new byte[MaxBatchCommands * GeneralProtocol.LedColorPayloadLength];
        /// <summary>The payload lengths of the batch in flight.</summary>
        private readonly byte[] _payloadLengths = new byte[MaxBatchCommands];
        /// <summary>The reusable encoded command.</summary>
        private readonly byte[] _packet = new byte[1 + (2 * (4 + GeneralProtocol.LedColorPayloadLength + 1))];
        /// <summary>The reusable encoded acknowledgement of the command in flight: a six-byte header and its checksum.</summary>
        private readonly byte[] _reply = new byte[1 + (2 * (6 + 1))];

        /// <summary>The current phase.</summary>
        private Phase _phase;
        /// <summary>The kind of the batch in flight.</summary>
        private Batch _batch;
        /// <summary>The number of commands in the batch in flight.</summary>
        private int _batchLength;
        /// <summary>The index of the command awaiting its reply.</summary>
        private int _inFlight;
        /// <summary>The time by which the command in flight must be acknowledged.</summary>
        private long _deadline;
        /// <summary>The time of the next render, reopening attempt or background check.</summary>
        private long _nextAt;
        /// <summary>The incarnation of the open handle, or zero.</summary>
        private long _handle;
        /// <summary>The time of the latest desired frame.</summary>
        private long _frameAt;
        /// <summary>Whether a desired frame was submitted.</summary>
        private bool _hasFrame;
        /// <summary>Whether <see cref="_last"/> holds the displayed frame.</summary>
        private bool _hasLast;
        /// <summary>Whether the displayed frame drives the cabinet light.</summary>
        private bool _lastCabinet;
        /// <summary>Whether the background blackout ran.</summary>
        private bool _blank;
        /// <summary>The time of the latest acknowledged health query, valid while <see cref="_probed"/>.</summary>
        private long _lastProbe;
        /// <summary>Whether a health query was acknowledged on this handle.</summary>
        private bool _probed;
        /// <summary>The render time of the batch in flight.</summary>
        private long _batchAt;
        /// <summary>Whether the batch in flight changed a lamp, so it ends with the commit.</summary>
        private bool _batchChanged;
        /// <summary>Whether the batch in flight renders the desired frame, which expires, rather than black.</summary>
        private bool _batchLit;
        /// <summary>
        /// The time from which the colors of a lit batch in flight are expired: their renewal time plus
        /// <see cref="FreshnessMs"/>, extended only by renewals of the same colors.
        /// </summary>
        private long _batchExpiresAt;
        /// <summary>Whether the batch in flight drives the cabinet light.</summary>
        private bool _batchCabinet;
        /// <summary>Whether the batch in flight drives every output it shows black, so it never expires.</summary>
        private bool _batchDark;
        /// <summary>Whether the batch in flight includes the health query.</summary>
        private bool _batchProbe;
        /// <summary>The number of consecutive failed connections, which selects the backoff.</summary>
        private int _failures;
        /// <summary>Whether the session was stopped while a batch was in flight.</summary>
        private bool _stopRequested;
        /// <summary>Whether the session was started again while it was stopping.</summary>
        private bool _restartRequested;
        /// <summary>Whether the session is enabled.</summary>
        private bool _running;
        /// <summary>Whether <see cref="Destroy"/> ran.</summary>
        private bool _destroyed;
        /// <summary>Whether the app is in the foreground.</summary>
        private bool _foreground = true;
        /// <summary>The brightness in percent.</summary>
        private int _brightness = 100;
        /// <summary>The physical lamp of game lamp 0.</summary>
        private int _rotation;
        /// <summary>Whether the game lamps run against the physical order.</summary>
        private bool _reverse;
        /// <summary>Whether the cabinet light is driven.</summary>
        private bool _cabinet;

        /// <summary>Creates a stopped session.</summary>
        /// <param name="transport">The LED board connection.</param>
        /// <param name="node">The LED board node address, 1 to 255.</param>
        /// <param name="ledBase">The first LED index of the ring, 0 to 24.</param>
        /// <exception cref="ArgumentNullException"><paramref name="transport"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="node"/> or <paramref name="ledBase"/> is out of range.</exception>
        internal GeneralLedSession(IGeneralLedTransport transport, int node = GeneralProtocol.LedNode,
                                   int ledBase = GeneralProtocol.LedBase)
        {
            if (node < 1 || node > 255)
            {
                throw new ArgumentOutOfRangeException(nameof(node), node, "The LED node must be 1 to 255.");
            }
            if (ledBase < 0 || ledBase + GeneralProtocol.RingLampCount - 1 > GeneralProtocol.LedMaxIndex)
            {
                throw new ArgumentOutOfRangeException(nameof(ledBase), ledBase, "The ring LED base must be 0 to 24.");
            }
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _node = node;
            _ledBase = ledBase;
        }

        /// <summary>The phases of the session.</summary>
        private enum Phase
        {
            /// <summary>No handle is open and nothing is scheduled.</summary>
            Idle,
            /// <summary>No handle is open; reopening is scheduled at <see cref="_nextAt"/>.</summary>
            Retrying,
            /// <summary>The handle is open and the next render is due at <see cref="_nextAt"/>.</summary>
            Ready,
            /// <summary>A batch is in flight.</summary>
            Busy,
        }

        /// <summary>The kinds of command batches.</summary>
        private enum Batch
        {
            /// <summary>The board information query of the open handshake.</summary>
            Identity,
            /// <summary>One frame render with its optional health query.</summary>
            Render,
            /// <summary>The background blackout; the handle stays open.</summary>
            Pause,
            /// <summary>The stop blackout; the handle closes afterwards.</summary>
            Terminal,
        }

        /// <summary>Gets whether the session is enabled, including while it reconnects.</summary>
        internal bool IsRunning => _running;
        /// <summary>Gets whether the board answered the handshake and frames are rendered.</summary>
        internal bool IsReady => _running && !_stopRequested
            && (_phase == Phase.Ready || (_phase == Phase.Busy && (_batch == Batch.Render || _batch == Batch.Pause)));
        /// <summary>Gets whether the latest connection failed and reopening is pending.</summary>
        internal bool IsFailed { get; private set; }
        /// <summary>Gets the number of frames the board acknowledged since the session started.</summary>
        internal long SentFrames { get; private set; }
        /// <summary>Gets the incarnation of the open handle, or zero.</summary>
        internal long Handle => _handle;
        /// <summary>Gets the latest failure, for diagnostics, or null.</summary>
        internal string? LastError { get; private set; }

        /// <summary>Gets the time at which <see cref="Update"/> has work to do, or <see cref="long.MaxValue"/> when idle.</summary>
        internal long NextDueMs
        {
            get
            {
                switch (_phase)
                {
                    case Phase.Retrying:
                    case Phase.Ready:
                        return _nextAt;
                    case Phase.Busy:
                        return _deadline;
                    default:
                        return long.MaxValue;
                }
            }
        }

        /// <summary>Sets the rendering of the ring and the cabinet light; it applies from the next render.</summary>
        /// <param name="brightness">The brightness in percent, clamped to 0 to 100.</param>
        /// <param name="rotation">The physical lamp of game lamp 0.</param>
        /// <param name="reverse">Whether the game lamps run against the physical order.</param>
        /// <param name="cabinet">Whether the cabinet light is driven; switching it off writes a zero level once.</param>
        internal void Configure(int brightness, int rotation, bool reverse, bool cabinet)
        {
            _brightness = Math.Max(0, Math.Min(100, brightness));
            _rotation = rotation;
            _reverse = reverse;
            _cabinet = cabinet;
        }

        /// <summary>Sets whether the app is in the foreground.</summary>
        /// <param name="foreground">False blacks out the lamps once and pauses reopening.</param>
        internal void SetForeground(bool foreground)
        {
            _foreground = foreground;
        }

        /// <summary>
        /// Renews the desired game frame; it stays lit for <see cref="FreshnessMs"/>. A renewal that asks for the outputs
        /// a lit batch in flight drives also keeps that batch fresh, whatever fields the board does not show; a frame
        /// of other colors never does.
        /// </summary>
        /// <param name="colors">Eight packed ring colors, then the cabinet color; another length is ignored.</param>
        /// <param name="nowMs">The game's renewal time of the frame in the session's monotonic milliseconds.</param>
        internal void SubmitFrame(ReadOnlySpan<int> colors, long nowMs)
        {
            if (colors.Length != GeneralProtocol.LightingFrameLength)
            {
                return;
            }
            colors.CopyTo(_desired);
            _frameAt = nowMs;
            _hasFrame = true;
            if (_phase == Phase.Busy && _batch == Batch.Render && _batchLit && StagesSameOutputs(colors))
            {
                _batchExpiresAt = Math.Max(_batchExpiresAt, nowMs + FreshnessMs);
            }
        }

        /// <summary>Enables the session and opens the board, unless it already runs or was destroyed.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        internal void Start(long nowMs)
        {
            if (_destroyed || _running)
            {
                return;
            }
            _running = true;
            SentFrames = 0;
            IsFailed = false;
            _failures = 0;
            if (_phase == Phase.Busy)
            {
                // A stop is still blacking out the previous handle; open a new one once it closed.
                _restartRequested = true;
                return;
            }
            Retire();
            Open(nowMs);
        }

        /// <summary>
        /// Disables the session: a pending reopening is cancelled, and a healthy board is blacked out before its handle
        /// closes, after a batch in flight completed.
        /// </summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        internal void Stop(long nowMs)
        {
            if (_destroyed)
            {
                return;
            }
            StopCore(nowMs);
        }

        /// <summary>Stops the session for good; later calls of <see cref="Start"/> are ignored.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        internal void Destroy(long nowMs)
        {
            if (_destroyed)
            {
                return;
            }
            _destroyed = true;
            StopCore(nowMs);
        }

        /// <summary>Feeds bytes read from a handle; replies of a retired handle are ignored.</summary>
        /// <param name="handle">The incarnation of the handle the bytes were read from.</param>
        /// <param name="chunk">The bytes, of any length.</param>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        internal void Receive(long handle, ReadOnlySpan<byte> chunk, long nowMs)
        {
            if (handle == 0 || handle != _handle)
            {
                return;
            }
            while (_handle == handle && _parser.TryRead(ref chunk, out var reply))
            {
                if (_phase != Phase.Busy || reply.Source != _node || reply.Command != _commands[_inFlight])
                {
                    continue;
                }
                if (!reply.IsSuccess)
                {
                    Fail(nowMs, $"LED reply status {reply.Status} / report {reply.Report}");
                    return;
                }
                if (_batch == Batch.Identity && !GeneralProtocol.IsLedBoardIdentity(_parser.Payload))
                {
                    Fail(nowMs, "Unsupported LED board reply");
                    return;
                }
                Advance(nowMs);
            }
        }

        /// <summary>Reports that reading a handle failed; the handle is retired and reopened on the backoff.</summary>
        /// <param name="handle">The incarnation of the failed handle.</param>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        internal void ReadFailed(long handle, long nowMs)
        {
            if (handle == 0 || handle != _handle)
            {
                return;
            }
            Fail(nowMs, "LED read failed");
        }

        /// <summary>
        /// Reports that the transport closed a handle without a failure, such as for a pause after it blacked the board
        /// out itself: the handle is retired without counting a failure, and reopening is scheduled after
        /// <see cref="BackgroundRetryMs"/> unless <see cref="Reconnect"/> brings it forward.
        /// </summary>
        /// <param name="handle">The incarnation of the closed handle.</param>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        internal void Suspend(long handle, long nowMs)
        {
            if (handle == 0 || handle != _handle)
            {
                return;
            }
            Retire();
            _hasLast = false;
            _lastCabinet = false;
            if (!_running || _destroyed || _stopRequested)
            {
                _stopRequested = false;
                _phase = Phase.Idle;
                return;
            }
            _phase = Phase.Retrying;
            _nextAt = nowMs + BackgroundRetryMs;
        }

        /// <summary>Reopens at once when a reopening is scheduled, because the transport announced a new handle.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        internal void Reconnect(long nowMs)
        {
            if (_running && !_destroyed && _phase == Phase.Retrying)
            {
                _nextAt = nowMs;
            }
        }

        /// <summary>Runs the work due at a time: an expired reply deadline, a reopening attempt or a render.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        internal void Update(long nowMs)
        {
            switch (_phase)
            {
                case Phase.Busy:
                    if (nowMs >= _deadline)
                    {
                        Fail(nowMs, "LED board did not reply");
                    }
                    break;
                case Phase.Retrying:
                    if (nowMs >= _nextAt)
                    {
                        Open(nowMs);
                    }
                    break;
                case Phase.Ready:
                    if (nowMs >= _nextAt)
                    {
                        Render(nowMs);
                    }
                    break;
            }
        }

        /// <summary>Disables the session, see <see cref="Stop"/>.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void StopCore(long nowMs)
        {
            _running = false;
            IsFailed = false;
            _restartRequested = false;
            switch (_phase)
            {
                case Phase.Busy:
                    // The batch in flight completes first, then the board is blacked out.
                    if (_batch != Batch.Terminal)
                    {
                        _stopRequested = true;
                    }
                    break;
                case Phase.Ready:
                    BeginBlackout(Batch.Terminal, nowMs);
                    break;
                default:
                    _phase = Phase.Idle;
                    break;
            }
        }

        /// <summary>Opens a handle and starts the handshake; in the background it waits without touching USB.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void Open(long nowMs)
        {
            if (!_running || _destroyed)
            {
                _phase = Phase.Idle;
                return;
            }
            if (!_foreground)
            {
                _phase = Phase.Retrying;
                _nextAt = nowMs + BackgroundRetryMs;
                return;
            }
            _parser.Reset();
            _hasLast = false;
            _lastCabinet = false;
            _blank = false;
            _probed = false;
            _handle = _transport.Open();
            if (_handle == 0)
            {
                Fail(nowMs, "LED port could not be opened");
                return;
            }
            var length = GeneralProtocol.EncodeLedCommand(_node, GeneralProtocol.LedEnableRepliesCommand,
                ReadOnlySpan<byte>.Empty, _packet);
            // Enabling replies is never acknowledged, so the managed worker settles it with the identity batch.
            if (!_transport.Write(_handle, _packet.AsSpan(0, length), ReadOnlySpan<byte>.Empty))
            {
                Fail(nowMs, "LED write failed");
                return;
            }
            BeginBatch(Batch.Identity, nowMs);
            Add(GeneralProtocol.LedBoardInfoCommand, ReadOnlySpan<byte>.Empty);
            Send(nowMs);
        }

        /// <summary>Renders the desired frame, or blacks out once in the background.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void Render(long nowMs)
        {
            if (!_foreground)
            {
                if (_blank)
                {
                    _nextAt = nowMs + FrameIntervalMs;
                    return;
                }
                BeginBlackout(Batch.Pause, nowMs);
                return;
            }
            if (_blank)
            {
                _hasLast = false;
                _blank = false;
            }
            RenderFrame(IsFresh(nowMs), nowMs);
        }

        /// <summary>Returns whether the desired frame is still lit.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        /// <returns>True when a frame was submitted less than <see cref="FreshnessMs"/> ago.</returns>
        private bool IsFresh(long nowMs)
        {
            return _hasFrame && nowMs - _frameAt < FreshnessMs;
        }

        /// <summary>
        /// Returns whether a game frame asks for the very outputs the batch in flight drives: the eight ring lamps and,
        /// when the batch drives it, the cabinet light, each as the board shows it with the current brightness and
        /// lamp order. Fields the board does not show, such as the level of a disabled cabinet light, never count.
        /// </summary>
        /// <param name="colors">Eight packed ring colors, then the cabinet color.</param>
        /// <returns>True when the frame renews the staged outputs.</returns>
        private bool StagesSameOutputs(ReadOnlySpan<int> colors)
        {
            GeneralProtocol.MapRingFrame(colors, _brightness, _rotation, _reverse, _renewal);
            var ring = GeneralProtocol.RingLampCount;
            if (!_renewal.AsSpan(0, ring).SequenceEqual(_pending.AsSpan(0, ring)))
            {
                return false;
            }
            return !_batchCabinet || _renewal[ring] == _pending[ring];
        }

        /// <summary>Returns whether the latest desired frame is fresh and lights an output the board shows.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        /// <returns>True for a fresh frame that is not dark with the current brightness and cabinet setting.</returns>
        private bool DesiresLight(long nowMs)
        {
            if (!IsFresh(nowMs))
            {
                return false;
            }
            GeneralProtocol.MapRingFrame(_desired, _brightness, _rotation, _reverse, _renewal);
            return !IsDark(_renewal, _cabinet);
        }

        /// <summary>
        /// Returns whether the render batch in flight is replaced at the current command boundary. An automatic blackout,
        /// which stands in for a frame that expired or was never submitted, is replaced as soon as a fresh frame lights
        /// an output. Staged colors are replaced once they expired, also when a newer frame of other colors was renewed
        /// meanwhile, so they are never committed. A dark batch the game asked for is the safe state and only a fresh
        /// frame that lights an output replaces it at its deadline, so slow replies can never keep it from committing
        /// black.
        /// </summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        /// <returns>True when the batch must be rendered again from the latest desired frame.</returns>
        private bool IsSuperseded(long nowMs)
        {
            if (!_batchLit)
            {
                return DesiresLight(nowMs);
            }
            return nowMs >= _batchExpiresAt && (!_batchDark || DesiresLight(nowMs));
        }

        /// <summary>Returns whether a physical frame drives every output the board shows black.</summary>
        /// <param name="physical">Eight physical ring colors, then the cabinet level.</param>
        /// <param name="cabinet">Whether the cabinet light is driven.</param>
        /// <returns>True when every ring lamp is black and the cabinet light is off or not driven.</returns>
        private static bool IsDark(ReadOnlySpan<int> physical, bool cabinet)
        {
            for (var i = 0; i < GeneralProtocol.RingLampCount; i++)
            {
                if (physical[i] != 0)
                {
                    return false;
                }
            }
            return !cabinet || physical[GeneralProtocol.RingLampCount] == 0;
        }

        /// <summary>
        /// Starts the render batch of the desired frame or of black: the changed lamps, the commit, the cabinet light
        /// and the health query when it is due.
        /// </summary>
        /// <param name="lit">Whether the desired frame is rendered; false renders black.</param>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void RenderFrame(bool lit, long nowMs)
        {
            if (lit)
            {
                _desired.AsSpan().CopyTo(_render);
            }
            else
            {
                Array.Clear(_render, 0, _render.Length);
            }
            GeneralProtocol.MapRingFrame(_render, _brightness, _rotation, _reverse, _pending);
            BeginBatch(Batch.Render, nowMs);
            _batchLit = lit;
            // The staged colors expire by their own renewal, whatever frame the game asks for later.
            _batchExpiresAt = _frameAt + FreshnessMs;
            _batchDark = IsDark(_pending, _cabinet);
            Span<byte> payload = stackalloc byte[GeneralProtocol.LedColorPayloadLength];
            for (var i = 0; i < GeneralProtocol.RingLampCount; i++)
            {
                if (!_hasLast || _last[i] != _pending[i])
                {
                    GeneralProtocol.EncodeLedColor(_ledBase + i, _pending[i], payload);
                    Add(GeneralProtocol.LedSetColorCommand, payload);
                    _batchChanged = true;
                }
            }
            if (_batchChanged)
            {
                Add(GeneralProtocol.LedCommitCommand, ReadOnlySpan<byte>.Empty);
            }
            var level = _pending[GeneralProtocol.RingLampCount];
            _batchCabinet = _cabinet;
            if (_cabinet && (!_hasLast || !_lastCabinet || _last[GeneralProtocol.RingLampCount] != level))
            {
                payload[0] = (byte)level;
                payload[1] = (byte)level;
                payload[2] = (byte)level;
                Add(GeneralProtocol.LedCabinetCommand, payload.Slice(0, GeneralProtocol.LedCabinetPayloadLength));
            }
            else if (!_cabinet && _lastCabinet)
            {
                payload.Clear();
                Add(GeneralProtocol.LedCabinetCommand, payload.Slice(0, GeneralProtocol.LedCabinetPayloadLength));
            }
            if (!_probed || nowMs - _lastProbe >= HealthProbeIntervalMs)
            {
                Add(GeneralProtocol.LedBoardInfoCommand, ReadOnlySpan<byte>.Empty);
                _batchProbe = true;
            }
            Send(nowMs);
        }

        /// <summary>Starts the blackout of every ring lamp, the commit and, when lit, the cabinet light.</summary>
        /// <param name="batch"><see cref="Batch.Pause"/> or <see cref="Batch.Terminal"/>.</param>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void BeginBlackout(Batch batch, long nowMs)
        {
            BeginBatch(batch, nowMs);
            Span<byte> payload = stackalloc byte[GeneralProtocol.LedColorPayloadLength];
            for (var i = 0; i < GeneralProtocol.RingLampCount; i++)
            {
                GeneralProtocol.EncodeLedColor(_ledBase + i, 0, payload);
                Add(GeneralProtocol.LedSetColorCommand, payload);
            }
            Add(GeneralProtocol.LedCommitCommand, ReadOnlySpan<byte>.Empty);
            if (_lastCabinet)
            {
                payload.Clear();
                Add(GeneralProtocol.LedCabinetCommand, payload.Slice(0, GeneralProtocol.LedCabinetPayloadLength));
            }
            Send(nowMs);
        }

        /// <summary>Starts an empty batch.</summary>
        /// <param name="batch">The batch kind.</param>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void BeginBatch(Batch batch, long nowMs)
        {
            _phase = Phase.Busy;
            _batch = batch;
            _batchLength = 0;
            _inFlight = 0;
            _batchAt = nowMs;
            _batchChanged = false;
            _batchLit = false;
            _batchCabinet = false;
            _batchDark = false;
            _batchProbe = false;
        }

        /// <summary>Appends one command to the batch.</summary>
        /// <param name="command">The command byte.</param>
        /// <param name="payload">The payload, at most four bytes.</param>
        private void Add(int command, ReadOnlySpan<byte> payload)
        {
            _commands[_batchLength] = (byte)command;
            _payloadLengths[_batchLength] = (byte)payload.Length;
            payload.CopyTo(_payloads.AsSpan(_batchLength * GeneralProtocol.LedColorPayloadLength));
            _batchLength++;
        }

        /// <summary>Writes the command in flight, or completes an empty or finished batch.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void Send(long nowMs)
        {
            if (_inFlight >= _batchLength)
            {
                Complete(nowMs);
                return;
            }
            if (_batch == Batch.Render && _commands[_inFlight] != GeneralProtocol.LedBoardInfoCommand
                && IsSuperseded(nowMs))
            {
                // Lamps written so far may hold the replaced colors uncommitted, so every lamp is rendered again from
                // the latest fresh frame, or black, and committed.
                _hasLast = false;
                RenderFrame(IsFresh(nowMs), nowMs);
                return;
            }
            var command = _commands[_inFlight];
            var payload = _payloads.AsSpan(_inFlight * GeneralProtocol.LedColorPayloadLength, _payloadLengths[_inFlight]);
            var length = GeneralProtocol.EncodeLedCommand(_node, command, payload, _packet);
            // The board information reply carries data, so only its settlement completes it.
            var replyLength = command == GeneralProtocol.LedBoardInfoCommand
                ? 0
                : GeneralProtocol.EncodeLedReply(_node, command, GeneralProtocol.LedStatusOk, GeneralProtocol.LedReportOk,
                    ReadOnlySpan<byte>.Empty, _reply);
            // The reply is expected before the write, so an immediate reply is matched.
            _deadline = nowMs + AckTimeoutMs;
            if (!_transport.Write(_handle, _packet.AsSpan(0, length), _reply.AsSpan(0, replyLength)))
            {
                Fail(nowMs, "LED write failed");
            }
        }

        /// <summary>Moves to the next command after an acknowledgement.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void Advance(long nowMs)
        {
            _inFlight++;
            Send(nowMs);
        }

        /// <summary>Applies a batch whose every command was acknowledged.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void Complete(long nowMs)
        {
            if (_batch != Batch.Terminal && _batchLength > 0 && _handle != 0)
            {
                // Every reply of the batch arrived, so the transport's own blackout need not fence one.
                _transport.Settled(_handle);
            }
            switch (_batch)
            {
                case Batch.Identity:
                    break;
                case Batch.Render:
                    _pending.AsSpan().CopyTo(_last);
                    _hasLast = true;
                    _lastCabinet = _batchCabinet;
                    if (_batchChanged)
                    {
                        SentFrames++;
                    }
                    if (_batchProbe)
                    {
                        _lastProbe = _batchAt;
                        _probed = true;
                    }
                    _failures = 0;
                    IsFailed = false;
                    break;
                case Batch.Pause:
                    _hasLast = false;
                    _lastCabinet = false;
                    _blank = true;
                    break;
                case Batch.Terminal:
                    _hasLast = false;
                    _lastCabinet = false;
                    Close(nowMs);
                    return;
            }
            if (_stopRequested)
            {
                _stopRequested = false;
                BeginBlackout(Batch.Terminal, nowMs);
                return;
            }
            // The next render follows the completed batch, like a fixed-delay schedule.
            _phase = Phase.Ready;
            _nextAt = _batch == Batch.Identity ? nowMs : nowMs + FrameIntervalMs;
        }

        /// <summary>Closes the handle after a stop and opens a new one when the session was started again meanwhile.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        private void Close(long nowMs)
        {
            Retire();
            _phase = Phase.Idle;
            if (_restartRequested)
            {
                _restartRequested = false;
                Open(nowMs);
            }
        }

        /// <summary>Retires the handle without a blackout and schedules reopening on the backoff while enabled.</summary>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        /// <param name="reason">The failure, for diagnostics.</param>
        private void Fail(long nowMs, string reason)
        {
            Retire();
            LastError = reason;
            if (_stopRequested || !_running || _destroyed)
            {
                _stopRequested = false;
                _phase = Phase.Idle;
                if (_restartRequested)
                {
                    _restartRequested = false;
                    Open(nowMs);
                }
                return;
            }
            var seconds = 1L << Math.Min(_failures, MaxBackoffShift);
            _failures++;
            IsFailed = true;
            _phase = Phase.Retrying;
            _nextAt = nowMs + (seconds * 1000);
        }

        /// <summary>Closes the open handle, if any, and forgets it so its late replies are ignored.</summary>
        private void Retire()
        {
            var handle = _handle;
            _handle = 0;
            _parser.Reset();
            if (handle != 0)
            {
                _transport.Close(handle);
            }
        }
    }

    /// <summary>The IO4 HID handle that carries the ceiling light report, as seen by <see cref="GeneralCeilingOutput"/>.</summary>
    internal interface IGeneralCeilingTransport
    {
        /// <summary>Writes one ceiling light report.</summary>
        /// <param name="handle">The incarnation of the IO4 handle.</param>
        /// <param name="report">The <see cref="GeneralProtocol.CeilingReportLength"/>-byte report.</param>
        /// <param name="renewedAtMs">
        /// The game's renewal time of the shown color in the caller's monotonic milliseconds, so the transport darkens
        /// a lit report one frame lifetime after the game renewed it, however late it was written; -1 for black, which
        /// never expires.
        /// </param>
        /// <returns>True when written; false is an output failure that never closes the input handle.</returns>
        bool Write(long handle, ReadOnlySpan<byte> report, long renewedAtMs);
    }

    /// <summary>
    /// The IO4 ceiling light output: every <see cref="FrameIntervalMs"/> it writes the mixed ring color of the latest
    /// desired frame, scaled by the brightness, but only when it changed. A frame not renewed for
    /// <see cref="FreshnessMs"/>, the background and disabled output write black. Each renewal of a followed frame that
    /// asks for the color last written is offered once through <see cref="TryTakeRenewal"/>, so the transport can darken
    /// the ceiling by the game's renewal time on its own while the owner stalls; a frame of another color is written
    /// instead and never renews the old one. A failed write keeps input running, is reported as
    /// <see cref="StateFailed"/> and is retried after <see cref="RetryDelayMs"/>; a new IO4 handle receives the current
    /// color again. Not thread-safe; one owner calls every member.
    /// </summary>
    internal sealed class GeneralCeilingOutput
    {
        /// <summary>The cadence of ceiling writes, in milliseconds.</summary>
        internal const long FrameIntervalMs = 33;
        /// <summary>How long a desired frame stays lit without renewal, in milliseconds.</summary>
        internal const long FreshnessMs = 1000;
        /// <summary>The delay before a failed write is retried, in milliseconds.</summary>
        internal const long RetryDelayMs = 2000;
        /// <summary>The state while no IO4 handle is open.</summary>
        internal const int StateWaiting = 0;
        /// <summary>The state while the ceiling is dark because no fresh frame is desired.</summary>
        internal const int StateIdle = 1;
        /// <summary>The state while the ceiling follows the game lighting.</summary>
        internal const int StateFollowing = 2;
        /// <summary>The state after a failed write.</summary>
        internal const int StateFailed = 3;

        /// <summary>The reusable report.</summary>
        private readonly byte[] _report = new byte[GeneralProtocol.CeilingReportLength];
        /// <summary>The handle the last written color belongs to.</summary>
        private long _current;
        /// <summary>The last written color, or -1 to write again.</summary>
        private int _last = -1;
        /// <summary>The time before which no write is retried.</summary>
        private long _retryAt;
        /// <summary>The time of the next write check.</summary>
        private long _nextAt;
        /// <summary>The mixed color of the latest desired frame.</summary>
        private int _latest;
        /// <summary>The time of the latest desired frame.</summary>
        private long _frameAt;
        /// <summary>Whether a desired frame was submitted.</summary>
        private bool _hasFrame;
        /// <summary>The renewal time last offered through <see cref="TryTakeRenewal"/>.</summary>
        private long _offeredAt = long.MinValue;
        /// <summary>Whether the ceiling light is enabled.</summary>
        private bool _enabled = true;
        /// <summary>Whether the app is in the foreground.</summary>
        private bool _foreground = true;
        /// <summary>The brightness in percent.</summary>
        private int _brightness = 100;
        /// <summary>Whether <see cref="Destroy"/> ran.</summary>
        private bool _destroyed;

        /// <summary>Gets the output state: <see cref="StateWaiting"/>, <see cref="StateIdle"/>, <see cref="StateFollowing"/> or <see cref="StateFailed"/>.</summary>
        internal int State { get; private set; }
        /// <summary>Gets whether the IO4 handle is open and its last write succeeded, so a submitted frame reaches it.</summary>
        internal bool IsReady => State == StateIdle || State == StateFollowing;
        /// <summary>Gets the number of reports written.</summary>
        internal long SentReports { get; private set; }

        /// <summary>Sets whether the ceiling light is enabled and its brightness.</summary>
        /// <param name="enabled">False writes black.</param>
        /// <param name="brightness">The brightness in percent, clamped to 0 to 100.</param>
        internal void Configure(bool enabled, int brightness)
        {
            _enabled = enabled;
            _brightness = Math.Max(0, Math.Min(100, brightness));
        }

        /// <summary>Sets whether the app is in the foreground.</summary>
        /// <param name="foreground">False writes black.</param>
        internal void SetForeground(bool foreground)
        {
            _foreground = foreground;
        }

        /// <summary>Renews the desired game frame; it stays lit for <see cref="FreshnessMs"/>.</summary>
        /// <param name="colors">Eight packed ring colors, then the cabinet color; another length is ignored.</param>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        internal void SubmitFrame(ReadOnlySpan<int> colors, long nowMs)
        {
            if (colors.Length != GeneralProtocol.LightingFrameLength)
            {
                return;
            }
            _latest = GeneralProtocol.CeilingColor(colors);
            _frameAt = nowMs;
            _hasFrame = true;
        }

        /// <summary>Writes the current color when a write check is due.</summary>
        /// <param name="handle">The incarnation of the open IO4 handle, or zero when none is open.</param>
        /// <param name="nowMs">The current monotonic time in milliseconds.</param>
        /// <param name="transport">Writes the report.</param>
        /// <exception cref="ArgumentNullException"><paramref name="transport"/> is null.</exception>
        internal void Update(long handle, long nowMs, IGeneralCeilingTransport transport)
        {
            if (transport is null)
            {
                throw new ArgumentNullException(nameof(transport));
            }
            if (_destroyed || nowMs < _nextAt)
            {
                return;
            }
            _nextAt = nowMs + FrameIntervalMs;
            if (handle != _current)
            {
                _current = handle;
                _last = -1;
                _retryAt = 0;
            }
            if (handle == 0)
            {
                State = StateWaiting;
                return;
            }
            if (nowMs < _retryAt)
            {
                return;
            }
            var rgb = 0;
            var following = false;
            if (_enabled && _foreground)
            {
                if (_hasFrame && nowMs - _frameAt < FreshnessMs)
                {
                    rgb = _latest;
                    following = true;
                }
                rgb = GeneralProtocol.ScaleColor(rgb, _brightness);
            }
            if (_last != rgb)
            {
                GeneralProtocol.EncodeCeilingReport(rgb, _report);
                // A lit report carries its frame's game renewal time, so it expires by the game's deadline.
                if (!transport.Write(handle, _report, following ? _frameAt : -1))
                {
                    // Output failures must not disconnect buttons or touch, nor queue old colors.
                    State = StateFailed;
                    _retryAt = nowMs + RetryDelayMs;
                    _last = -1;
                    return;
                }
                _last = rgb;
                SentReports++;
            }
            State = following ? StateFollowing : StateIdle;
        }

        /// <summary>
        /// Takes the renewal time of the followed frame once per renewal, only while the frame asks for the very color
        /// last written: a renewal extends the written color, so a frame of another color, such as black after red, is
        /// written by the next <see cref="Update"/> with its own renewal time instead of renewing the old color.
        /// </summary>
        /// <param name="renewedAtMs">Receives the time the frame was last renewed.</param>
        /// <returns>True when the ceiling follows a frame of the written color renewed since the previous call.</returns>
        internal bool TryTakeRenewal(out long renewedAtMs)
        {
            renewedAtMs = _frameAt;
            if (State != StateFollowing || _frameAt == _offeredAt || !_enabled || !_foreground
                || _last != GeneralProtocol.ScaleColor(_latest, _brightness))
            {
                return false;
            }
            _offeredAt = _frameAt;
            return true;
        }

        /// <summary>Writes black once and stops; the IO4 handle stays owned by its input channel.</summary>

        /// <param name="handle">The incarnation of the open IO4 handle, or zero when none is open.</param>
        /// <param name="transport">Writes the report.</param>
        /// <exception cref="ArgumentNullException"><paramref name="transport"/> is null.</exception>
        internal void Destroy(long handle, IGeneralCeilingTransport transport)
        {
            if (transport is null)
            {
                throw new ArgumentNullException(nameof(transport));
            }
            if (_destroyed)
            {
                return;
            }
            _destroyed = true;
            if (handle == 0)
            {
                return;
            }
            GeneralProtocol.EncodeCeilingReport(0, _report);
            transport.Write(handle, _report, -1);

        }
    }
}
