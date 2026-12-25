using System;
using System.Collections.Generic;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Owns the reusable per-zone click timestamps for one input frame on the main thread.</summary>
    internal sealed class InputClickFrame
    {
        /// <summary>The number of gameplay buttons, excluding the function keys.</summary>
        internal const int ButtonCount = 8;

        /// <summary>The number of logical touch zones, including one center zone.</summary>
        internal const int SensorCount = 33;

        /// <summary>The button timestamps indexed by logical zone.</summary>
        private readonly List<long>[] _buttons = CreateBuffers(ButtonCount);

        /// <summary>The sensor timestamps indexed by logical zone.</summary>
        private readonly List<long>[] _sensors = CreateBuffers(SensorCount);

        /// <summary>Changes each time the contents are discarded.</summary>
        private uint _version;

        /// <summary>Gets the writable click buffer for a gameplay button.</summary>
        /// <param name="index">The zero-based logical button index.</param>
        /// <returns>The timestamps in consumption order. Zero represents an undated click.</returns>
        /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the button range.</exception>
        internal List<long> GetButtonBuffer(int index)
        {
            return _buttons[index];
        }

        /// <summary>Gets the writable click buffer for a logical sensor.</summary>
        /// <param name="index">The zero-based logical sensor index.</param>
        /// <returns>The timestamps in consumption order. Zero represents an undated click.</returns>
        /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the sensor range.</exception>
        internal List<long> GetSensorBuffer(int index)
        {
            return _sensors[index];
        }

        /// <summary>Discards the timestamps and invalidates outstanding views while retaining the buffer capacity.</summary>
        internal void Clear()
        {
            _version++;
            foreach (var clicks in _buttons)
            {
                clicks.Clear();
            }
            foreach (var clicks in _sensors)
            {
                clicks.Clear();
            }
        }

        /// <summary>Gets a read-only view valid until the next clear.</summary>
        /// <returns>The view of the completed input frame.</returns>
        internal View AsReadOnly()
        {
            return new View(this);
        }

        /// <summary>Allocates the reusable timestamp list for each zone.</summary>
        /// <param name="count">The number of zones.</param>
        /// <returns>The lists indexed by zone.</returns>
        private static List<long>[] CreateBuffers(int count)
        {
            var buffers = new List<long>[count];
            for (var i = 0; i < buffers.Length; i++)
            {
                buffers[i] = new List<long>();
            }
            return buffers;
        }

        /// <summary>Reads a single input frame without copying timestamps or exposing writable lists.</summary>
        internal readonly struct View
        {
            /// <summary>The owner of the reusable timestamp lists, or null for an empty view.</summary>
            private readonly InputClickFrame? _frame;

            /// <summary>The version observed when the view was created.</summary>
            private readonly uint _version;

            /// <summary>Captures the version of the click buffer.</summary>
            /// <param name="frame">The owner of the reusable lists.</param>
            internal View(InputClickFrame frame)
            {
                _frame = frame;
                _version = frame._version;
            }

            /// <summary>Determines whether another view refers to the same input frame.</summary>
            /// <param name="other">The view to compare.</param>
            /// <returns>Whether both views capture the same buffer version.</returns>
            internal bool IsSameFrame(in View other)
            {
                return ReferenceEquals(_frame, other._frame) && _version == other._version;
            }

            /// <summary>Gets the current click records for a button.</summary>
            /// <param name="index">The zero-based logical button index.</param>
            /// <returns>The ordered timestamps, or an empty sequence for an expired frame.</returns>
            /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the button range.</exception>
            internal IReadOnlyList<long> GetButtonClicks(int index)
            {
                return _frame is { } frame && frame._version == _version ? frame._buttons[index] : Array.Empty<long>();
            }

            /// <summary>Gets the current click records for a sensor.</summary>
            /// <param name="index">The zero-based logical sensor index.</param>
            /// <returns>The ordered timestamps, or an empty sequence for an expired frame.</returns>
            /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the sensor range.</exception>
            internal IReadOnlyList<long> GetSensorClicks(int index)
            {
                return _frame is { } frame && frame._version == _version ? frame._sensors[index] : Array.Empty<long>();
            }
        }
    }
}
