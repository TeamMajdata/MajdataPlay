using System;
using System.Collections.Generic;
using UnityEngine;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Aggregates pointer contacts without losing separate clicks from multiple fingers.</summary>
    internal sealed class PointerInputState
    {
        readonly InputStateBuffer _buttons = new(12);
        readonly InputStateBuffer _sensors = new(35);
        readonly bool[] _buttonStates = new bool[12];
        readonly bool[] _sensorStates = new bool[35];
        readonly int[] _buttonClickedCount = new int[8];
        readonly int[] _sensorClickedCount = new int[34];
        readonly long[] _buttonPressTicks = new long[12];
        readonly long[] _sensorPressTicks = new long[35];
        readonly List<Click>?[] _buttonClicks = new List<Click>?[8];
        readonly List<Click>?[] _sensorClicks = new List<Click>?[34];
        readonly Dictionary<int, ulong> _positions = new(32);
        readonly HashSet<int> _seenPointers = new();
        readonly List<int> _removedPointers = new(32);

        public ReadOnlySpan<int> ButtonClickedCount => _buttonClickedCount;
        public ReadOnlySpan<int> SensorClickedCount => _sensorClickedCount;

        /// <summary>Gets the current frame's individual clicks for an outer button, ordered by timestamp.</summary>
        /// <param name="index">The physical button index from zero through seven.</param>
        /// <returns>The clicks, with undated clicks following the dated clicks.</returns>
        public IReadOnlyList<Click> GetButtonClicks(int index)
        {
            return _buttonClicks[index] is { } clicks ? clicks : Array.Empty<Click>();
        }

        /// <summary>Gets the current frame's individual clicks for a physical sensor, ordered by timestamp.</summary>
        /// <param name="index">The physical sensor index, with separate entries for C1 and C2.</param>
        /// <returns>The clicks, with undated clicks following the dated clicks.</returns>
        public IReadOnlyList<Click> GetSensorClicks(int index)
        {
            return _sensorClicks[index] is { } clicks ? clicks : Array.Empty<Click>();
        }

        /// <summary>Identifies the pointer and timestamp of a new contact in an input zone.</summary>
        internal readonly struct Click
        {
            /// <summary>Gets the contact identifier within its input device.</summary>
            public int PointerId { get; }

            /// <summary>Gets the time of the zone entry, or zero when its time is unknown.</summary>
            public long Ticks { get; }

            /// <summary>Creates a zone click.</summary>
            /// <param name="pointerId">The contact identifier within its input device.</param>
            /// <param name="ticks">The zone entry time, or zero when unknown.</param>
            public Click(int pointerId, long ticks)
            {
                PointerId = pointerId;
                Ticks = ticks;
            }
        }

        public void BeginFrame()
        {
            _buttonStates.AsSpan().Clear();
            _sensorStates.AsSpan().Clear();
            _buttonClickedCount.AsSpan().Clear();
            _sensorClickedCount.AsSpan().Clear();
            _buttonPressTicks.AsSpan().Clear();
            _sensorPressTicks.AsSpan().Clear();
            foreach (var clicks in _buttonClicks)
            {
                clicks?.Clear();
            }
            foreach (var clicks in _sensorClicks)
            {
                clicks?.Clear();
            }
            _seenPointers.Clear();
        }

        public void AddPointer(int id, Vector3 position, float radius, bool ended, Camera camera)
        {
            AddPointer(id, position, radius, ended, camera, 0);
        }

        /// <summary>Adds the zones that a pointer touches in this frame and counts the zones that it entered.</summary>
        /// <param name="id">The identifier of the pointer while it is down.</param>
        /// <param name="position">The screen position.</param>
        /// <param name="radius">The contact radius.</param>
        /// <param name="ended">Whether the pointer was lifted in this frame.</param>
        /// <param name="camera">The camera that shows the zones.</param>
        /// <param name="pressTicks">The input-clock time of the event, or zero when it is unknown.</param>
        /// <returns>Whether the pointer touches any zone.</returns>
        public bool AddPointer(int id, Vector3 position, float radius, bool ended, Camera camera, long pressTicks)
        {
            // Twelve buttons and 34 sensors; the higher bits hold flags and a version.
            const ulong ZoneMask = (1UL << (12 + 34)) - 1;
            _seenPointers.Add(id);
            _positions.TryGetValue(id, out var previous);
            var current = 0UL;
            var sensorOnly = (previous & (1UL << 63)) != 0;
            ScreenTouchMapper.PositionToSensorState(_sensorStates, _buttonStates, camera,
                position, radius, ref current, ref sensorOnly);
            CountClicks(previous, current, ScreenTouchMapper.UseOuterTouchAsSensor || sensorOnly, new Click(id, pressTicks));

            // Ended touches still contribute their final position for this frame.
            if (ended)
                _positions.Remove(id);
            else
                _positions[id] = current;
            return (current & ZoneMask) != 0;
        }

        void CountClicks(ulong previous, ulong current, bool sensorOnly, Click click)
        {
            for (var i = 0; i < _sensorClickedCount.Length; i++)
            {
                var sensorBit = 1UL << (i + 12);
                var previousOn = (previous & sensorBit) != 0;
                var currentOn = (current & sensorBit) != 0;
                if (sensorOnly && i < 8)
                {
                    var buttonBit = 1UL << i;
                    previousOn |= (previous & buttonBit) != 0;
                    currentOn |= (current & buttonBit) != 0;
                }
                var clicked = !previousOn && currentOn;
                if (!sensorOnly && i < 8)
                    clicked &= (previous & (1UL << i)) == 0;
                if (clicked)
                {
                    AddClick(ref _sensorClicks[i], click);
                    _sensorClickedCount[i]++;
                    _sensorPressTicks[i] = Earliest(_sensorPressTicks[i], click.Ticks);
                }
            }
            if (sensorOnly) return;

            for (var i = 0; i < _buttonClickedCount.Length; i++)
            {
                var buttonBit = 1UL << i;
                if ((previous & buttonBit) == 0 && (current & buttonBit) != 0 &&
                    (previous & (1UL << (i + 12))) == 0)
                {
                    AddClick(ref _buttonClicks[i], click);
                    _buttonClickedCount[i]++;
                    _buttonPressTicks[i] = Earliest(_buttonPressTicks[i], click.Ticks);
                }
            }
        }

        /// <summary>Adds the contact to its zone, keeping known times in ascending order.</summary>
        /// <param name="clicks">The reusable zone list, initialized on first use.</param>
        /// <param name="click">The contact entering the zone.</param>
        static void AddClick(ref List<Click>? clicks, Click click)
        {
            clicks ??= new List<Click>(2);
            var index = clicks.Count;
            while (index > 0 && CompareClickTicks(click.Ticks, clicks[index - 1].Ticks) < 0)
            {
                index--;
            }
            clicks.Insert(index, click);
        }

        /// <summary>Compares two event times, placing undated events last.</summary>
        /// <param name="left">The first event time.</param>
        /// <param name="right">The second event time.</param>
        /// <returns>A negative value when the first event sorts before the second, zero for a tie, or a positive value otherwise.</returns>
        internal static int CompareClickTicks(long left, long right)
        {
            if (left == 0)
            {
                return right == 0 ? 0 : 1;
            }
            return right == 0 ? -1 : left.CompareTo(right);
        }

        static long Earliest(long left, long right)
        {
            if (left == 0)
                return right;
            if (right == 0)
                return left;
            return Math.Min(left, right);
        }

        public void EndFrame()
        {
            _removedPointers.Clear();
            foreach (var id in _positions.Keys)
                if (!_seenPointers.Contains(id)) _removedPointers.Add(id);
            foreach (var id in _removedPointers)
                _positions.Remove(id);

            _buttons.Publish(_buttonStates, _buttonPressTicks);
            _sensors.Publish(_sensorStates, _sensorPressTicks);
            _buttons.OnPreUpdate();
            _sensors.OnPreUpdate();
        }

        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) =>
            _buttons.CopyTo(states, hadOn, hadOff);
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            _buttons.CopyToEdgeTicks(pressTicks, releaseTicks);
            KeepUnknownPressTimes(pressTicks, _buttonClickedCount, _buttonPressTicks);
        }

        public void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) =>
            _sensors.CopyTo(states, hadOn, hadOff);
        public void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks)
        {
            _sensors.CopyToEdgeTicks(pressTicks, releaseTicks);
            KeepUnknownPressTimes(pressTicks, _sensorClickedCount, _sensorPressTicks);
        }

        /// <summary>Preserves explicit unknown event times when the state buffer supplies a sample time.</summary>
        /// <param name="pressTicks">The state buffer's snapshot of zone presses.</param>
        /// <param name="clickCounts">The number of pointer clicks in each zone.</param>
        /// <param name="firstKnownTicks">The earliest known pointer time in each zone.</param>
        static void KeepUnknownPressTimes(Span<long> pressTicks, ReadOnlySpan<int> clickCounts, ReadOnlySpan<long> firstKnownTicks)
        {
            for (var i = 0; i < clickCounts.Length; i++)
            {
                if (clickCounts[i] > 0 && firstKnownTicks[i] == 0)
                {
                    pressTicks[i] = 0;
                }
            }
        }
        public bool IsButtonCurrentlyOn(int index) => _buttons.IsCurrentlyOn(index);
        public bool IsSensorCurrentlyOn(int index) => _sensors.IsCurrentlyOn(index);
    }
}
