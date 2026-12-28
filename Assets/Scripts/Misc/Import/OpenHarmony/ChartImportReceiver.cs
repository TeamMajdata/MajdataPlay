#if UNITY_OPENHARMONY && !UNITY_EDITOR
using MajdataPlay.Diagnostics;
using System;
using System.Threading.Tasks;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Import.OpenHarmony
{
    /// <summary>Receives the charts that the user opens in other applications or picks through a shortcut.</summary>
    /// <remarks>
    /// The object behind the calls is <c>ChartImport.ets</c>, which the player ability registers on the UI thread; its names and
    /// states must stay equal to the ones here.
    /// </remarks>
    internal static class ChartImportReceiver
    {
        /// <summary>The name under which the player ability registers the object.</summary>
        private const string InstanceName = "MajdataPlayChartImport";
        /// <summary>The state while the user picks a source or the source is being copied.</summary>
        private const string PendingState = "pending";
        /// <summary>Sets how often the state is read, because every read waits for the UI thread.</summary>
        private const int PollIntervalMilliseconds = 100;

        /// <summary>Takes the oldest request of the ability and waits for the private copy of its source.</summary>
        /// <returns>
        /// The full path of the copied archive or folder, an empty string when the request provided none, or null when there
        /// is no request. The task never faults: a failure is logged and ends the reception like a missing request.
        /// </returns>
        /// <remarks>Call it on the Unity main thread, the only one that may call ArkTS.</remarks>
        public static async Task<string?> ReceiveAsync()
        {
            try
            {
                var isStarted = OpenHarmonyJSClass.CallOnUIThread<bool>(InstanceName, "startNext");
                if (!isStarted)
                {
                    return null;
                }

                var state = PendingState;
                while (state == PendingState)
                {
                    await Task.Delay(PollIntervalMilliseconds);
                    state = OpenHarmonyJSClass.CallOnUIThread<string>(InstanceName, "getState");
                }

                var path = OpenHarmonyJSClass.CallOnUIThread<string>(InstanceName, "getPath");
                MajDebug.LogInfo(nameof(ChartImportReceiver), $"Import request ended ({state}): {path}");
                return path;
            }
            catch (Exception error)
            {
                MajDebug.LogError(nameof(ChartImportReceiver), $"Cannot receive a chart import: {error}");
                return null;
            }
        }
    }
}
#endif
