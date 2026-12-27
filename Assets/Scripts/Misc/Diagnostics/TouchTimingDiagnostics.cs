using System;
using System.Globalization;
using System.Text;

#nullable enable
namespace MajdataPlay.Diagnostics
{
    /// <summary>
    /// Records how old each press already is when the game samples it, to show whether a platform dates touches at the contact
    /// or only when the game receives them.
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

        /// <summary>The number of recorded presses.</summary>
        private int _count;

        /// <summary>Records a press. Presses beyond <see cref="Capacity"/> are ignored until the next report.</summary>
        /// <param name="ageSeconds">The time from the event to its sampling in seconds.</param>
        /// <param name="sampleTime">The local time of the sampling.</param>
        public void AddPress(double ageSeconds, DateTime sampleTime)
        {
            if (_count == Capacity)
            {
                return;
            }
            _agesMs[_count] = ageSeconds * 1000;
            _sampleTimes[_count] = sampleTime;
            _count++;
        }

        /// <summary>Creates a report and starts over when one is due.</summary>
        /// <param name="now">The current local time.</param>
        /// <param name="report">Receives the statistics, and the event time and age of every press.</param>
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
            var culture = CultureInfo.InvariantCulture;
            var builder = new StringBuilder();
            builder.AppendFormat(culture, "{0} presses, age when sampled: min {1:F2}, median {2:F2}, p95 {3:F2}, max {4:F2} ms; event time/age:",
                _count, sorted[0], sorted[(_count - 1) / 2], sorted[(_count - 1) * 95 / 100], sorted[_count - 1]);
            for (var i = 0; i < _count; i++)
            {
                var eventTime = _sampleTimes[i].AddTicks(-(long)(_agesMs[i] * TimeSpan.TicksPerMillisecond));
                builder.AppendFormat(culture, " {0:HH:mm:ss.ffff}/{1:F2}", eventTime, _agesMs[i]);
            }
            return builder.ToString();
        }
    }
}
