using System;
using System.Collections.Generic;
using MajdataPlay.Diagnostics;
using MajdataPlay.Utils;
using UnityEngine.InputSystem;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Samples touchscreen contacts on the Unity main thread.</summary>
    internal sealed class ScreenTouchPanelDevice : ITouchPanelDevice, IButtonRingDevice
    {
        readonly PointerInputState _state = new();
        float _maxTouchRadius = -1f;
#if UNITY_OPENHARMONY && !UNITY_EDITOR
        /// <summary>Shows the age of the corrected touch times and the presses that miss every zone.</summary>
        private readonly TouchTimingDiagnostics _timing = new();
#endif

        public bool IsConnected { get; private set; }
        public ReadOnlySpan<int> ButtonClickedCount => _state.ButtonClickedCount;
        public ReadOnlySpan<int> SensorClickedCount => _state.SensorClickedCount;

        public void OnPreUpdate()
        {
            _state.BeginFrame();
            try
            {
                IsConnected = Touchscreen.current != null;
                var camera = SceneSwitcher.MainCamera;
                if (!ScreenTouchMapper.IsInitialized || camera == null)
                {
                    return;
                }
#if UNITY_IOS
                const float platformRadiusAdjust = 78f * 4f;
#else
                const float platformRadiusAdjust = 1f;
#endif
                var touches = Touch.activeTouches;
                for (var i = 0; i < touches.Count; i++)
                {
                    var touch = touches[i];
                    if (!touch.valid) continue;
                    var radius = touch.radius.magnitude;
                    var pressTicks = GetPressTicks(touch, InputClock.Now);
                    var isInZone = _state.AddPointer(touch.touchId, touch.screenPosition,
                        radius / platformRadiusAdjust, touch.ended, camera, pressTicks);
#if UNITY_OPENHARMONY && !UNITY_EDITOR
                    if (touch.began)
                    {
                        var age = UnityEngine.Time.realtimeSinceStartupAsDouble - GetEventSeconds(touch.startTime);
                        _timing.AddPress(age, DateTime.Now, isInZone, touch.screenPosition);
                    }
#endif
                    if (radius > _maxTouchRadius)
                    {
                        MajDebug.LogInfo($"Touch radius: {radius}");
                        _maxTouchRadius = radius;
                    }
                }
#if UNITY_OPENHARMONY && !UNITY_EDITOR
                if (_timing.TryTakeReport(DateTime.Now, out var report))
                {
                    MajDebug.LogInfo(nameof(TouchTimingDiagnostics), report);
                }
#endif
            }
            finally
            {
                _state.EndFrame();
            }
        }

        /// <summary>Dates a touch zone entry using the event that supplied the sampled position.</summary>
        /// <param name="touch">The active touch record.</param>
        /// <param name="sampleTicks">The latest input-clock time allowed for the record.</param>
        /// <returns>The event's input-clock timestamp, or zero when the event cannot be dated.</returns>
        internal static long GetPressTicks(Touch touch, long sampleTicks)
        {
            var eventTime = touch.phase switch
            {
                TouchPhase.Began => touch.startTime,
                TouchPhase.Moved or TouchPhase.Ended => touch.time,
                _ => double.NaN,
            };
            if (double.IsNaN(eventTime) || double.IsInfinity(eventTime))
            {
                return 0;
            }
            return InputClock.TryFromRuntime(GetEventSeconds(eventTime), 0, sampleTicks, out var ticks) ? ticks : 0;
        }

        /// <summary>Gets the time of a touch event in input-system runtime seconds on every platform.</summary>
        /// <param name="eventTime">The time that the input system reports.</param>
        /// <returns>The time in seconds.</returns>
        private static double GetEventSeconds(double eventTime)
        {
#if UNITY_OPENHARMONY && !UNITY_EDITOR
            // The timestamps of the input clock count from the zero of the monotonic system clock on this platform.
            return ScaledTouchTime.Correct(eventTime, UnityEngine.Time.realtimeSinceStartupAsDouble, InputClock.ToSeconds(InputClock.Now));
#else
            return eventTime;
#endif
        }

        /// <summary>Gets the individual pointer clicks for an outer button in the current frame.</summary>
        /// <param name="index">The physical button index.</param>
        /// <returns>The clicks ordered by timestamp.</returns>
        public IReadOnlyList<PointerInputState.Click> GetButtonClicks(int index) => _state.GetButtonClicks(index);

        /// <summary>Gets the individual pointer clicks for a sensor in the current frame.</summary>
        /// <param name="index">The physical sensor index.</param>
        /// <returns>The clicks ordered by timestamp.</returns>
        public IReadOnlyList<PointerInputState.Click> GetSensorClicks(int index) => _state.GetSensorClicks(index);

        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) =>
            _state.ReadButtons(states, hadOn, hadOff);
        public void ReadButtonEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks) =>
            _state.ReadButtonEdgeTicks(pressTicks, releaseTicks);
        public void ReadTouchPanel(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff) =>
            _state.ReadTouchPanel(states, hadOn, hadOff);
        public void ReadTouchPanelEdgeTicks(Span<long> pressTicks, Span<long> releaseTicks) =>
            _state.ReadTouchPanelEdgeTicks(pressTicks, releaseTicks);
        public bool IsButtonCurrentlyOn(int index) => _state.IsButtonCurrentlyOn(index);
        public bool IsSensorCurrentlyOn(int index) => _state.IsSensorCurrentlyOn(index);
    }
}
