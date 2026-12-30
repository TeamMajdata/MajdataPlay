using System;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Diagnostics
{
    /// <summary>
    /// Records how old each press already is when the game samples it and whether it touches a zone, to show how a platform
    /// dates touches and why a press seems to be lost.
    /// </summary>
    /// <remarks>
    /// Recording does not allocate. The report is due only after a pause in the input or when the buffer is full, so that
    /// writing it does not disturb the presses that it measures.
    /// </remarks>
    internal sealed class TouchTimingDiagnostics
    {
        /// <summary>The number of presses in a full report.</summary>
        internal const int Capacity = 128;

        /// <summary>The time without a press after which a report is due.</summary>
        internal static readonly TimeSpan IdleTime = TimeSpan.FromSeconds(2);

        /// <summary>The ages in milliseconds; negative when an event is dated in the future.</summary>
        private readonly double[] _agesMs = new double[Capacity];

        /// <summary>The local times at which the presses were sampled.</summary>
        private readonly DateTime[] _sampleTimes = new DateTime[Capacity];

        /// <summary>Whether the presses touched a zone.</summary>
        private readonly bool[] _isInZone = new bool[Capacity];

        /// <summary>The screen positions of the presses.</summary>
        private readonly Vector2[] _positions = new Vector2[Capacity];

        /// <summary>The number of recorded presses.</summary>
        private int _count;

        /// <summary>Records a press. Presses beyond <see cref="Capacity"/> are ignored until the next report.</summary>
        /// <param name="ageSeconds">The time from the event to its sampling in seconds.</param>
        /// <param name="sampleTime">The local time of the sampling.</param>
        /// <param name="isInZone">Whether the press touches a button or sensor.</param>
        /// <param name="position">The screen position.</param>
        public void AddPress(double ageSeconds, DateTime sampleTime, bool isInZone, Vector2 position)
        {
            if (_count == Capacity)
            {
                return;
            }
            _agesMs[_count] = ageSeconds * 1000;
            _sampleTimes[_count] = sampleTime;
            _isInZone[_count] = isInZone;
            _positions[_count] = position;
            _count++;
        }

        /// <summary>Creates a report and starts over when one is due.</summary>
        /// <param name="now">The current local time.</param>
        /// <param name="report">Receives the statistics, the event time and age of every press, and the position of presses outside all zones.</param>
        /// <returns>Whether a report was due.</returns>
        public bool TryTakeReport(DateTime now, out string report)
        {
            report = string.Empty;
            if (_count == 0)
            {
                return false;
            }
            var isIdle = now - _sampleTimes[_count - 1] >= IdleTime;
            if (!isIdle && _count < Capacity)
            {
                return false;
            }

            report = CreateReport();
            _count = 0;
            return true;
        }

        /// <summary>Formats the recorded presses.</summary>
        /// <returns>The report.</returns>
        private string CreateReport()
        {
            var sorted = _agesMs.AsSpan(0, _count).ToArray();
            Array.Sort(sorted);
            var outsideCount = _isInZone.AsSpan(0, _count).ToArray().Count(x => !x);
            var culture = CultureInfo.InvariantCulture;
            var builder = new StringBuilder();
            builder.AppendFormat(culture, "{0} presses, age when sampled: min {1:F2}, median {2:F2}, p95 {3:F2}, max {4:F2} ms; {5} outside all zones; event time/age:",
                _count, sorted[0], sorted[(_count - 1) / 2], sorted[(_count - 1) * 95 / 100], sorted[_count - 1], outsideCount);
            for (var i = 0; i < _count; i++)
            {
                var eventTime = _sampleTimes[i].AddTicks(-(long)(_agesMs[i] * TimeSpan.TicksPerMillisecond));
                builder.AppendFormat(culture, " {0:HH:mm:ss.ffff}/{1:F2}", eventTime, _agesMs[i]);
                if (!_isInZone[i])
                {
                    builder.AppendFormat(culture, "!{0:F0},{1:F0}", _positions[i].x, _positions[i].y);
                }
            }
            return builder.ToString();
        }
    }
}
