using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>A read-only view of one UI publication. Copy commands before the next input update.</summary>
    internal readonly struct UiInputFrame
    {
        /// <summary>Storage owned by the publisher, reused on the main thread.</summary>
        private readonly Buffer? _buffer;

        /// <summary>Publication revision, independent of resets and timeline identifiers.</summary>
        private readonly ulong _revision;

        /// <summary>Initializes a view over a completed input update.</summary>
        /// <param name="buffer">The publisher's reusable storage.</param>
        /// <param name="frame">The timeline frame number.</param>
        /// <param name="generation">The input reset generation.</param>
        private UiInputFrame(Buffer buffer, ulong frame, uint generation)
        {
            _buffer = buffer;
            _revision = buffer.Revision;
            Frame = frame;
            Generation = generation;
        }

        /// <summary>Gets the timeline frame number at publication.</summary>
        internal ulong Frame { get; }

        /// <summary>Gets the reset generation at publication.</summary>
        internal uint Generation { get; }

        /// <summary>Gets whether this view still refers to the current publication.</summary>
        internal bool IsValid => _buffer != null && _buffer.Revision == _revision;

        /// <summary>Gets whether any physical input changed, including suppressed contacts.</summary>
        internal bool HasActivity => IsValid && _buffer!.Current != _buffer.Previous;

        /// <summary>Gets raw contacts currently held in cabinet order, or zero for an expired publication.</summary>
        internal ulong HeldSources => IsValid ? _buffer!.Current : 0;

        /// <summary>Gets fresh physical contacts in cabinet order, used to retire old ownership.</summary>
        internal ulong PressedSources => IsValid ? _buffer!.Current & ~_buffer.Previous : 0;

        /// <summary>Checks whether another view refers to the same publication.</summary>
        /// <param name="other">The view to compare.</param>
        /// <returns>True for matching, live publications.</returns>
        internal bool Matches(in UiInputFrame other)
        {
            return IsValid && _buffer == other._buffer && _revision == other._revision;
        }

        /// <summary>Reads one button or sensor without reaching back into the live device state.</summary>
        /// <param name="source">The physical source.</param>
        /// <returns>The published control state, or an idle state after invalidation.</returns>
        internal InputControlState GetState(UiInputSource source)
        {
            return IsValid ? _buffer!.GetState(source) : default;
        }

        /// <summary>Reads raw status edges before scene-level suppression.</summary>
        /// <param name="source">The physical source.</param>
        /// <param name="held">Receives the current status.</param>
        /// <param name="pressed">Receives the rising edge.</param>
        /// <param name="released">Receives the falling edge.</param>
        internal void GetRawState(UiInputSource source, out bool held, out bool pressed, out bool released)
        {
            var bit = source.Bit;
            var previous = IsValid && (_buffer!.Previous & bit) != 0;
            held = IsValid && (_buffer!.Current & bit) != 0;
            pressed = held && !previous;
            released = !held && previous;
        }

        /// <summary>Reusable storage for all physical controls. A new publication expires all earlier views.</summary>
        internal sealed class Buffer
        {
            /// <summary>Button states followed by sensor states in enum order.</summary>
            private readonly InputControlState[] _states = new InputControlState[UiInputSource.SourceCount];

            /// <summary>Gets the reuse counter for detecting stale views.</summary>
            internal ulong Revision { get; private set; }

            /// <summary>Gets the previous physical status bits.</summary>
            internal ulong Previous { get; private set; }

            /// <summary>Gets the current physical status bits.</summary>
            internal ulong Current { get; private set; }

            /// <summary>Expires all views before sampling or a scene reset, even if publication later fails.</summary>
            internal void Invalidate()
            {
                Revision++;
            }

            /// <summary>Publishes the complete control states and raw source masks without allocating.</summary>
            /// <param name="frame">The timeline frame number.</param>
            /// <param name="generation">The current reset generation.</param>
            /// <param name="buttons">All button states in enum order.</param>
            /// <param name="sensors">All sensor states in enum order.</param>
            /// <param name="previous">The previous raw source mask.</param>
            /// <param name="current">The current raw source mask.</param>
            /// <returns>A read-only view valid until the next update or reset.</returns>
            /// <exception cref="ArgumentException">The source counts do not match the cabinet layout.</exception>
            internal UiInputFrame Publish(ulong frame, uint generation,
                ReadOnlySpan<InputControlState> buttons, ReadOnlySpan<InputControlState> sensors,
                ulong previous, ulong current)
            {
                if (buttons.Length != UiInputSource.ButtonCount || sensors.Length != UiInputSource.SensorCount)
                {
                    throw new ArgumentException("A UI frame requires every button and sensor.");
                }
                Invalidate();
                buttons.CopyTo(_states);
                sensors.CopyTo(_states.AsSpan(UiInputSource.ButtonCount));
                Previous = previous;
                Current = current;
                return new UiInputFrame(this, frame, generation);
            }

            /// <summary>Reads a control from the current publication.</summary>
            /// <param name="source">The physical source.</param>
            /// <returns>The stored state.</returns>
            internal InputControlState GetState(UiInputSource source)
            {
                return _states[source.Index];
            }
        }
    }
}
