using System;
using System.Threading;

namespace MajdataPlay.IO
{
    /// <summary>Separates live I/O state from a frame snapshot while retaining short pulses and the time they happened.</summary>
    internal sealed class InputStateBuffer
    {
        private SpinLock _sync = new();
        private readonly bool[] _current;
        private readonly bool[] _pendingOn;
        private readonly bool[] _pendingOff;
        private readonly bool[] _states;
        private readonly bool[] _hadOn;
        private readonly bool[] _hadOff;
        private readonly bool[] _hasPendingOnTick;
        private readonly bool[] _hasPendingOffTick;
        private readonly long[] _pendingOnTicks;
        private readonly long[] _pendingOffTicks;
        private readonly long[] _frameOnTicks;
        private readonly long[] _frameOffTicks;

        /// <summary>Creates a buffer for the given number of channels.</summary>
        /// <param name="count">The number of channels, such as buttons or sensors.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
        public InputStateBuffer(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
            _current = new bool[count];
            _pendingOn = new bool[count];
            _pendingOff = new bool[count];
            _states = new bool[count];
            _hadOn = new bool[count];
            _hadOff = new bool[count];
            _hasPendingOnTick = new bool[count];
            _hasPendingOffTick = new bool[count];
            _pendingOnTicks = new long[count];
            _pendingOffTicks = new long[count];
            _frameOnTicks = new long[count];
            _frameOffTicks = new long[count];
        }

        /// <summary>Publishes a device snapshot stamped with the current time of <see cref="InputClock"/>.</summary>
        /// <param name="states">The channel states.</param>
        /// <exception cref="ArgumentException">The number of states does not match the buffer.</exception>
        public void Publish(ReadOnlySpan<bool> states)
        {
            PublishCore(states, ReadOnlySpan<long>.Empty, InputClock.Now);
        }

        /// <summary>Publishes a device snapshot and dates every transition with the given timestamp.</summary>
        /// <param name="states">The channel states.</param>
        /// <param name="timestampTicks">The <see cref="InputClock"/> timestamp of the snapshot.</param>
        /// <exception cref="ArgumentException">The number of states does not match the buffer.</exception>
        public void Publish(ReadOnlySpan<bool> states, long timestampTicks)
        {
            PublishCore(states, ReadOnlySpan<long>.Empty, timestampTicks);
        }

        /// <summary>
        /// Publishes a device snapshot that dates each transition separately, for sources that know when every channel
        /// changed rather than only when the snapshot was taken.
        /// </summary>
        /// <param name="states">The channel states.</param>
        /// <param name="transitionTicks">
        /// The <see cref="InputClock"/> timestamp of the change of each channel, or zero to use the current time.
        /// </param>
        /// <exception cref="ArgumentException">The number of states does not match the buffer.</exception>
        public void Publish(ReadOnlySpan<bool> states, ReadOnlySpan<long> transitionTicks)
        {
            PublishCore(states, transitionTicks, InputClock.Now);
        }

        private void PublishCore(ReadOnlySpan<bool> states, ReadOnlySpan<long> transitionTicks, long fallbackTicks)
        {
            if (states.Length != _current.Length)
            {
                throw new ArgumentException("The number of states must match the device.", nameof(states));
            }
            using (AcquireLock())
            {
                for (var i = 0; i < states.Length; i++)
                {
                    var state = states[i];
                    if (state != _current[i])
                    {
                        var ticks = i < transitionTicks.Length ? transitionTicks[i] : 0;
                        if (ticks == 0)
                        {
                            ticks = fallbackTicks;
                        }
                        if (state)
                        {
                            if (!_hasPendingOnTick[i])
                            {
                                _pendingOnTicks[i] = ticks;
                                _hasPendingOnTick[i] = true;
                            }
                        }
                        else if (!_hasPendingOffTick[i])
                        {
                            _pendingOffTicks[i] = ticks;
                            _hasPendingOffTick[i] = true;
                        }
                        _current[i] = state;
                    }
                    _pendingOn[i] |= state;
                    _pendingOff[i] |= !state;
                }
            }
        }

        /// <summary>Releases held channels while preserving pending edges and the published snapshot.</summary>
        /// <param name="timestampTicks">The disconnect time, or null to sample <see cref="InputClock"/>.</param>
        public void Clear(long? timestampTicks = null)
        {
            using (AcquireLock())
            {
                var releaseTicks = timestampTicks ?? InputClock.Now;
                _pendingOff.AsSpan().Fill(true);
                for (var i = 0; i < _current.Length; i++)
                {
                    if (!_current[i])
                    {
                        continue;
                    }

                    _current[i] = false;
                    if (!_hasPendingOffTick[i])
                    {
                        _pendingOffTicks[i] = releaseTicks;
                        _hasPendingOffTick[i] = true;
                    }
                }
            }
        }

        /// <summary>Takes the frame snapshot: current states, latched edges and the time of the first edge.</summary>
        public void OnPreUpdate()
        {
            using (AcquireLock())
            {
                _current.AsSpan().CopyTo(_states);
                _pendingOn.AsSpan().CopyTo(_hadOn);
                _pendingOff.AsSpan().CopyTo(_hadOff);
                _pendingOnTicks.AsSpan().CopyTo(_frameOnTicks);
                _pendingOffTicks.AsSpan().CopyTo(_frameOffTicks);
                _pendingOn.AsSpan().Clear();
                _pendingOff.AsSpan().Clear();
                _hasPendingOnTick.AsSpan().Clear();
                _hasPendingOffTick.AsSpan().Clear();
                _pendingOnTicks.AsSpan().Clear();
                _pendingOffTicks.AsSpan().Clear();
            }
        }

        /// <summary>Copies the frame snapshot without consuming its latched edges.</summary>
        /// <param name="states">Receives the current channel states.</param>
        /// <param name="hadOn">Receives the channels that were on at least once since the last snapshot.</param>
        /// <param name="hadOff">Receives the channels that were off at least once since the last snapshot.</param>
        /// <exception cref="ArgumentException">A destination span is too short.</exception>
        public void CopyTo(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            if (states.Length < _states.Length || hadOn.Length < _states.Length || hadOff.Length < _states.Length)
            {
                throw new ArgumentException("The destination spans must fit all device states.");
            }
            using (AcquireLock())
            {
                _states.AsSpan().CopyTo(states);
                _hadOn.AsSpan().CopyTo(hadOn);
                _hadOff.AsSpan().CopyTo(hadOff);
            }
        }

        /// <summary>Copies the frame snapshot edge times without consuming its latched edges.</summary>
        /// <param name="pressTicks">
        /// Receives the <see cref="InputClock"/> timestamp of the first transition to on for each channel, or zero when the
        /// channel did not turn on since the last snapshot.
        /// </param>
        /// <param name="releaseTicks">
        /// Receives the <see cref="InputClock"/> timestamp of the first transition to off for each channel, or zero when the
        /// channel did not turn off since the last snapshot.
        /// </param>
        /// <exception cref="ArgumentException">A destination span is too short.</exception>
        public void CopyToEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            if (pressTicks.Length < _states.Length || releaseTicks.Length < _states.Length)
            {
                throw new ArgumentException("The destination spans must fit all device states.");
            }
            using (AcquireLock())
            {
                _frameOnTicks.AsSpan().CopyTo(pressTicks);
                _frameOffTicks.AsSpan().CopyTo(releaseTicks);
            }
        }

        /// <summary>Reads the live state of one channel independently of the last frame snapshot.</summary>
        /// <param name="index">The channel index.</param>
        /// <returns>True when the channel is currently on.</returns>
        public bool IsCurrentlyOn(int index)
        {
            using (AcquireLock())
            {
                return index >= 0 && index < _current.Length && _current[index];
            }
        }

        private DisposableLock AcquireLock()
        {
            return new DisposableLock(this);
        }
        private readonly ref struct DisposableLock
        {
            private readonly bool _isLocked;
            private readonly InputStateBuffer _buffer;

            public DisposableLock(InputStateBuffer buffer)
            {
                _buffer = buffer;
                ref var sync = ref buffer._sync;
                var isLocked = false;
                try
                {
                    sync.Enter(ref isLocked);
                }
                catch
                {
                    if (isLocked)
                    {
                        sync.Exit();
                    }
                    throw;
                }
                _isLocked = isLocked;
            }
            public void Dispose()
            {
                if (_isLocked)
                {
                    _buffer._sync.Exit();
                }
            }
        }
    }
}
