#if UNITY_OPENHARMONY && !UNITY_EDITOR
using AOT;
using MajdataPlay.Diagnostics;
using System;
using System.Diagnostics;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Rendering.OpenHarmony
{
    /// <summary>Keeps the display at the refresh rate of the game while nobody touches the screen.</summary>
    /// <remarks>
    /// The engine requests its rate through the XComponent. A few seconds after the last touch the energy policy of the system
    /// lowers such requests to 60 Hz, as it does for DisplaySync, DisplaySoloist and animations, but not for native VSync
    /// connections. Their requests expire after 200 ms, so the display is released by itself when the game pauses.
    /// </remarks>
    internal static class RefreshRateKeeper
    {
        /// <summary>The name of the connection in system logs.</summary>
        private const string ConnectionName = "MajdataPlayRefreshRate";
        /// <summary>The lowest rate to request, so that a low frame limit does not slow the display down.</summary>
        private const int MinRate = 60;
        /// <summary>The highest rate that the system accepts. A display that is slower uses its own maximum.</summary>
        private const int MaxRate = 144;
        /// <summary>The time between two requests, which leaves room for slow frames before a request expires.</summary>
        private static readonly long RequestIntervalTicks = Stopwatch.Frequency / 20;

        /// <summary>Keeps the callback alive for the system.</summary>
        private static readonly NativeVSync.FrameCallback FrameDelegate = OnFrame;

        /// <summary>The connection, or zero before the first use.</summary>
        private static IntPtr _vsync;
        /// <summary>The rate to keep in hertz, or zero before the first use.</summary>
        private static int _rate;
        /// <summary>The time of the last request.</summary>
        private static long _lastRequestTicks;
        /// <summary>Whether the system cannot keep the rate.</summary>
        private static bool _isUnavailable;

        /// <summary>Sets the rate to keep. Call it on the Unity main thread.</summary>
        /// <param name="frameRate">The frame limit of the game.</param>
        public static void SetFrameRate(int frameRate)
        {
            var rate = Mathf.Clamp(frameRate, MinRate, MaxRate);
            if (_isUnavailable || rate == _rate)
            {
                return;
            }

            try
            {
                if (_vsync == IntPtr.Zero)
                {
                    _vsync = NativeVSync.Create(ConnectionName, (uint)ConnectionName.Length);
                    if (_vsync == IntPtr.Zero)
                    {
                        Disable("The system did not create a VSync connection");
                        return;
                    }
                }
                var result = NativeVSync.SetExpectedFrameRateRange(_vsync, new NativeVSyncRateRange(rate));
                if (result != 0)
                {
                    Disable($"The system rejected {rate} Hz with the error {result}");
                    return;
                }
            }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException)
            {
                Disable($"The system is older than API version 20: {error.Message}");
                return;
            }
            _rate = rate;
            MajDebug.LogInfo(nameof(RefreshRateKeeper), $"Keeping the display at {rate} Hz");
        }

        /// <summary>Renews the request when it is due. Call it in every frame on the Unity main thread.</summary>
        public static void OnUpdate()
        {
            if (_isUnavailable || _rate == 0)
            {
                return;
            }
            var now = Stopwatch.GetTimestamp();
            if (now - _lastRequestTicks < RequestIntervalTicks)
            {
                return;
            }
            _lastRequestTicks = now;

            var result = NativeVSync.RequestFrame(_vsync, FrameDelegate, IntPtr.Zero);
            if (result != 0)
            {
                Disable($"The system rejected a VSync request with the error {result}");
            }
        }

        /// <summary>Stops all further requests, which leaves the refresh rate to the system.</summary>
        /// <param name="reason">The reason for the log.</param>
        private static void Disable(string reason)
        {
            _isUnavailable = true;
            MajDebug.LogWarning(nameof(RefreshRateKeeper), $"The display may slow down without touches. {reason}");
        }

        /// <summary>Does nothing, because only the request matters. Runs on a thread of the system.</summary>
        /// <param name="timestamp">The time of the signal in nanoseconds.</param>
        /// <param name="data">Unused.</param>
        [MonoPInvokeCallback(typeof(NativeVSync.FrameCallback))]
        private static void OnFrame(long timestamp, IntPtr data)
        {
        }
    }
}
#endif
