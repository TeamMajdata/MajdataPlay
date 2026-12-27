using MajdataPlay.Diagnostics;
using NUnit.Framework;
using System;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Diagnostics
{
    /// <summary>Tests <see cref="TouchTimingDiagnostics"/>.</summary>
    public sealed class TouchTimingDiagnosticsTests
    {
        /// <summary>The time of the first press.</summary>
        private static readonly DateTime s_start = new DateTime(2026, 12, 28, 1, 2, 3);

        /// <summary>Checks that a report waits for a pause, contains the statistics and event times, and is given once.</summary>
        [Test]
        public void TryTakeReport_AfterPause_ReportsPressesOnce()
        {
            var diagnostics = new TouchTimingDiagnostics();
            Assert.That(diagnostics.TryTakeReport(s_start, out _), Is.False);
            diagnostics.AddPress(0.004, s_start, true, Vector2.zero);
            diagnostics.AddPress(-0.001, s_start, false, new Vector2(12, 34));
            diagnostics.AddPress(0.002, s_start, true, Vector2.zero);

            Assert.That(diagnostics.TryTakeReport(s_start.AddSeconds(1.9), out _), Is.False);
            Assert.That(diagnostics.TryTakeReport(s_start.AddSeconds(2), out var report), Is.True);
            Assert.That(report, Does.StartWith("3 presses, age when sampled: min -1.00, median 2.00, p95 2.00, max 4.00 ms; 1 outside all zones;"));
            Assert.That(report, Does.EndWith(" 01:02:02.9960/4.00 01:02:03.0010/-1.00!12,34 01:02:02.9980/2.00"));
            Assert.That(diagnostics.TryTakeReport(s_start.AddSeconds(9), out _), Is.False);
        }

        /// <summary>Checks that a full buffer is reported without a pause and ignores further presses.</summary>
        [Test]
        public void TryTakeReport_WhenFull_DoesNotWait()
        {
            var diagnostics = new TouchTimingDiagnostics();
            for (var i = 0; i < TouchTimingDiagnostics.Capacity + 5; i++)
            {
                diagnostics.AddPress(0.001, s_start, true, Vector2.zero);
            }

            Assert.That(diagnostics.TryTakeReport(s_start, out var report), Is.True);
            Assert.That(report, Does.StartWith($"{TouchTimingDiagnostics.Capacity} presses"));
        }
    }
}
