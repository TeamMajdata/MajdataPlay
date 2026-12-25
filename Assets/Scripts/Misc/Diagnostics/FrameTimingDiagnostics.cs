using Cysharp.Text;
using System;
using System.Globalization;
#if GODOT
using Godot;
#else
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Diagnostics
{
    /// <summary>
    /// Captures <see cref="FrameTimingManager"/> data every frame, averages it over fixed windows and logs each window
    /// together with the graphics API and presentation settings, so render queue depth can be compared across APIs.
    /// </summary>
    internal sealed class FrameTimingDiagnostics
    {
        /// <summary>The length of one measurement window.</summary>
        internal static readonly TimeSpan WindowLength = TimeSpan.FromSeconds(5);

        /// <summary>The overlay text shown before the first window completes.</summary>
        internal const string WaitingOverlaySummary = "frame timing: measuring...";

        /// <summary>The overlay text shown when the build does not report frame timings.</summary>
        internal const string UnsupportedOverlaySummary = "frame timing: unavailable (Frame Timing Stats disabled)";

        /// <summary>The buffer that receives the latest frame timing.</summary>
#if GODOT
        private Rid _viewport;
#else
        private readonly FrameTiming[] _timings = new FrameTiming[1];
#endif

        /// <summary>The frames of the current window.</summary>
        private readonly FrameLatencyStatistics _statistics = new();

        /// <summary>The start timestamp of the last accepted frame, used to skip frames that were already counted.</summary>
#if !GODOT
        private ulong _lastFrameStartTimestamp;
#endif

        /// <summary>The unscaled time at which the current window started, or null before the first frame.</summary>
        private TimeSpan? _windowStart;

        /// <summary>The sum of the frame pacing waits reported in the current window, in milliseconds.</summary>
        private double _pacingWaitSumMs;

        /// <summary>The number of frame pacing waits reported in the current window.</summary>
        private int _pacingWaitFrames;

        /// <summary>Gets the average frame pacing wait of the last completed window, in milliseconds.</summary>
        public double LastPacingWaitMs { get; private set; }

        /// <summary>Gets the averages of the last completed window.</summary>
        public FrameLatencySnapshot LastSnapshot { get; private set; }

        /// <summary>Gets whether a window has been completed since the diagnostics were enabled.</summary>
        public bool HasSnapshot => LastSnapshot.SampleCount > 0;

        /// <summary>Gets the one-line overlay summary of the last completed window, or a placeholder before the first one.</summary>
        public string OverlaySummary { get; private set; } = WaitingOverlaySummary;

        /// <summary>Gets whether the engine reports frame timings in this build.</summary>
#if GODOT
        public static bool IsSupported => DisplayServer.GetName() != "headless";
#else
        public static bool IsSupported => FrameTimingManager.IsFeatureEnabled();
#endif

        /// <summary>Captures the frame timing of this frame and completes the window when it is long enough.</summary>
        /// <param name="now">The current unscaled time.</param>
        /// <param name="pacingWaitMs">The time the main thread waited for frame pacing at the start of this frame, in milliseconds.</param>
        /// <returns>Whether a window was completed and logged during this call. Always false when the build does not report frame timings.</returns>
#if GODOT
        public bool Tick(TimeSpan now, Rid viewport)
#else
        public bool Tick(TimeSpan now, double pacingWaitMs)
#endif
        {
            if (!IsSupported)
            {
                OverlaySummary = UnsupportedOverlaySummary;
                return false;
            }

#if GODOT
#if GODOT_PC
            AddPacingWait(Rendering.VulkanLowLatencyVSync.LastWaitMilliseconds);
#endif
            if (!_viewport.IsValid)
            {
                _viewport = viewport;
                RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
                return false;
            }
            // The Godot viewport exposes rendering durations but no corresponding Present timestamps.
            var cpu = RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport);
            var gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
            if (cpu > 0 && gpu > 0)
            {
                _statistics.AddRenderSample(cpu, gpu);
            }
#else
            AddPacingWait(pacingWaitMs);
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, _timings) > 0)
            {
                AddTiming(_timings[0], FrameTimingManager.GetCpuTimerFrequency());
            }

#endif
            return TryCompleteWindow(now);
        }

        /// <summary>Adds the frame pacing wait of one frame to the current window.</summary>
        /// <param name="pacingWaitMs">The wait in milliseconds.</param>
        internal void AddPacingWait(double pacingWaitMs)
        {
            _pacingWaitSumMs += pacingWaitMs;
            _pacingWaitFrames++;
        }

#if !GODOT
        /// <summary>Adds one frame timing unless the same frame was already added.</summary>
        /// <param name="timing">The frame timing.</param>
        /// <param name="cpuTimerFrequency">The frequency of the CPU timestamps in ticks per second.</param>
        /// <returns>Whether the frame was added.</returns>
        internal bool AddTiming(in FrameTiming timing, ulong cpuTimerFrequency)
        {
            // GetLatestTimings reports the same frame again when the engine has no newer complete frame yet.
            if (timing.frameStartTimestamp == _lastFrameStartTimestamp)
            {
                return false;
            }
            if (!_statistics.AddSample(timing, cpuTimerFrequency))
            {
                return false;
            }

            _lastFrameStartTimestamp = timing.frameStartTimestamp;
            return true;
        }

#endif
        /// <summary>Publishes and logs the current window once it covers <see cref="WindowLength"/>.</summary>
        /// <param name="now">The current unscaled time.</param>
        /// <returns>Whether a window was completed.</returns>
        internal bool TryCompleteWindow(TimeSpan now)
        {
            if (_windowStart is not TimeSpan windowStart)
            {
                _windowStart = now;
                return false;
            }
            if (now - windowStart < WindowLength)
            {
                return false;
            }

            _windowStart = now;
            if (_statistics.SampleCount == 0)
            {
                return false;
            }

            LastSnapshot = _statistics.GetSnapshot();
            LastPacingWaitMs = _pacingWaitFrames > 0 ? _pacingWaitSumMs / _pacingWaitFrames : 0;
            OverlaySummary = FormatOverlaySummary(LastSnapshot, LastPacingWaitMs);
            _statistics.Reset();
            _pacingWaitSumMs = 0;
            _pacingWaitFrames = 0;
            MajDebug.LogInfo(nameof(FrameTimingDiagnostics), FormatLogMessage(LastSnapshot, LastPacingWaitMs));
            return true;
        }

        /// <summary>Discards the current window and the last snapshot.</summary>
        public void Reset()
        {
            _statistics.Reset();
            _windowStart = null;
#if GODOT
            if (_viewport.IsValid)
            {
                RenderingServer.ViewportSetMeasureRenderTime(_viewport, false);
                _viewport = default;
            }
#else
            _lastFrameStartTimestamp = 0;
#endif
            LastSnapshot = default;
            LastPacingWaitMs = 0;
            _pacingWaitSumMs = 0;
            _pacingWaitFrames = 0;
            OverlaySummary = WaitingOverlaySummary;
        }

        /// <summary>Formats the compact one-line summary of a window for the runtime info overlay.</summary>
        /// <param name="snapshot">The averages of the window.</param>
        /// <param name="pacingWaitMs">The average frame pacing wait of the window, in milliseconds.</param>
        /// <returns>The summary, starting with the graphics API.</returns>
        internal static string FormatOverlaySummary(in FrameLatencySnapshot snapshot, double pacingWaitMs)
        {
#if GODOT
            return ZString.Format("{0}   CPU {1:F1}ms   GPU {2:F1}ms   start->present n/a   wait n/a   pacing {3:F1}ms",
                RenderingServer.GetCurrentRenderingDriverName(), snapshot.RenderThreadMs, snapshot.GpuMs, pacingWaitMs);
#else
            return ZString.Format(
                "{0}   start->present {1:F1}ms   start->GPU {2}   wait {3:F1}ms   GPU {4:F1}ms   pacing {5:F1}ms",
                SystemInfo.graphicsDeviceType, snapshot.StartToPresentMs, FormatOptionalMs(snapshot.StartToGpuCompleteMs),
                snapshot.PresentWaitMs, snapshot.GpuMs, pacingWaitMs);
#endif
        }

        /// <summary>Formats the log message of one window.</summary>
        /// <param name="snapshot">The averages of the window.</param>
        /// <param name="pacingWaitMs">The average frame pacing wait of the window, in milliseconds.</param>
        /// <returns>The message, including the graphics API and the presentation settings.</returns>
        internal static string FormatLogMessage(in FrameLatencySnapshot snapshot, double pacingWaitMs)
        {
#if GODOT
            return ZString.Format("API={0} VSync={1} TargetFPS={2} Mode={3} Refresh={4:F2}Hz Frames={5} | render={6:F2}ms GPU={7:F2}ms pacingWait={8:F2}ms",
                RenderingServer.GetCurrentRenderingDriverName(), DisplayServer.WindowGetVsyncMode(), Engine.MaxFps,
                DisplayServer.WindowGetMode(), DisplayServer.ScreenGetRefreshRate(), snapshot.SampleCount,
                snapshot.RenderThreadMs, snapshot.GpuMs, pacingWaitMs);
#else
            return ZString.Format(
                "API={0} VSync={1} MaxQueuedFrames={2} TargetFPS={3} Mode={4} Refresh={5:F2}Hz Frames={6} | " +
                "main={7:F2}ms presentWait={8:F2}ms render={9:F2}ms GPU={10:F2}ms | " +
                "start->present={11:F2}ms start->GPUComplete={12} (max {13}) pacingWait={14:F2}ms",
                SystemInfo.graphicsDeviceType, QualitySettings.vSyncCount, QualitySettings.maxQueuedFrames,
                Application.targetFrameRate, Screen.fullScreenMode, Screen.currentResolution.refreshRateRatio.value,
                snapshot.SampleCount, snapshot.MainThreadMs, snapshot.PresentWaitMs, snapshot.RenderThreadMs,
                snapshot.GpuMs, snapshot.StartToPresentMs, FormatOptionalMs(snapshot.StartToGpuCompleteMs),
                FormatOptionalMs(snapshot.MaxStartToGpuCompleteMs), pacingWaitMs);
#endif
        }

        /// <summary>Formats a millisecond value that may be unavailable.</summary>
        /// <param name="milliseconds">The value, or a negative number when unavailable.</param>
        /// <returns>The value with two decimals and the "ms" unit, or "n/a".</returns>
        private static string FormatOptionalMs(double milliseconds)
        {
            return milliseconds < 0 ? "n/a" : milliseconds.ToString("F2", CultureInfo.InvariantCulture) + "ms";
        }
    }
}
