#if UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Logs how the engine's output runs: once after the start, and when its path or its error counts change.</summary>
    internal sealed class OHAudioEngineMonitor
    {
        /// <summary>The seconds between two reads of the engine state.</summary>
        private const double CheckIntervalSeconds = 1;

        /// <summary>The seconds between two reports of changes, so that a struggling device does not flood the log.</summary>
        private const double ReportIntervalSeconds = 10;

        /// <summary>The seconds the device gets to report its latency before the start is logged without it.</summary>
        private const double MaximumStartSeconds = 3;

        /// <summary>The observed engine.</summary>
        private readonly OHAudioEngine _engine;

        /// <summary>The state that was logged last.</summary>
        private OHAudioEngineStatus _reported;

        /// <summary>Whether the start has been logged.</summary>
        private bool _isStartReported;

        /// <summary>The time of the next read.</summary>
        private double _nextCheckSeconds;

        /// <summary>The time from which changes may be logged again.</summary>
        private double _nextReportSeconds;

        /// <summary>The time at which the start is logged even without a latency.</summary>
        private readonly double _startDeadlineSeconds;

        /// <summary>Creates a monitor for an engine that has just been started.</summary>
        /// <param name="engine">The engine, which the caller keeps ownership of.</param>
        /// <param name="nowSeconds">The current time in seconds.</param>
        internal OHAudioEngineMonitor(OHAudioEngine engine, double nowSeconds)
        {
            _engine = engine;
            _startDeadlineSeconds = nowSeconds + MaximumStartSeconds;
        }

        /// <summary>Logs the library's messages, and about once a second what changed. Call it every frame.</summary>
        /// <param name="nowSeconds">The current time in seconds, on the clock passed to the constructor.</param>
        internal void Update(double nowSeconds)
        {
            OHAudioLog.Drain();
            if (nowSeconds < _nextCheckSeconds)
            {
                return;
            }
            _nextCheckSeconds = nowSeconds + CheckIntervalSeconds;
            var status = _engine.GetStatus();
            if (_isStartReported)
            {
                ReportChanges(status, nowSeconds);
            }
            else if (status.LatencySeconds >= 0 || nowSeconds >= _startDeadlineSeconds)
            {
                _isStartReported = true;
                _reported = status;
                MajDebug.LogInfo(OHAudioLog.Tag, $"{OHAudioLog.Prefix}Output {Describe(status)}");
            }
        }

        /// <summary>Logs the state when the path or an error count differs from the last report.</summary>
        /// <param name="status">The current state.</param>
        /// <param name="nowSeconds">The current time in seconds.</param>
        private void ReportChanges(in OHAudioEngineStatus status, double nowSeconds)
        {
            var isPathChanged = status.LowLatency != _reported.LowLatency || status.ReopenCount != _reported.ReopenCount;
            var isAudioLost = status.Underruns != _reported.Underruns || status.Starvations != _reported.Starvations;
            var isChanged = isPathChanged || isAudioLost;
            if (!isChanged || nowSeconds < _nextReportSeconds)
            {
                return;
            }
            _nextReportSeconds = nowSeconds + ReportIntervalSeconds;
            _reported = status;
            MajDebug.LogWarning(OHAudioLog.Tag, $"{OHAudioLog.Prefix}Output changed: {Describe(status)}, {status.Underruns} underruns, "
                + $"{status.Starvations} starvations, {status.ReopenCount} reopened streams, average load {status.AverageLoad:P1}, "
                + $"peak load {status.PeakLoad:P1}");
        }

        /// <summary>Describes the path of the output.</summary>
        /// <param name="status">The state to describe.</param>
        /// <returns>The path, the format and the latency.</returns>
        private static string Describe(in OHAudioEngineStatus status)
        {
            var path = status.LowLatency != 0 ? "low latency" : "normal latency";
            var latency = status.LatencySeconds >= 0 ? $"{status.LatencySeconds * 1000:F1} ms" : "unknown";
            return $"{path}, {status.SampleRate} Hz, {status.CallbackFrames} frames per callback, latency {latency}";
        }
    }
}
#endif
