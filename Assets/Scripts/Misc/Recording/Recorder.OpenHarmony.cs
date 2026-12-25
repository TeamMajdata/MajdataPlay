#if UNITY_OPENHARMONY && !UNITY_EDITOR
#nullable enable
using MajdataPlay.Diagnostics;
using MajdataPlay.Settings;
using System.Threading.Tasks;

namespace MajdataPlay.Recording
{
    /// <summary>Replaces the recorder on OpenHarmony, which has neither an FFmpeg library nor OBS.</summary>
    internal static class Recorder
    {
        /// <summary>Gets false, because nothing records.</summary>
        public static bool IsRecording => false;

        /// <summary>Gets false, because there is never a take to save.</summary>
        internal static bool IsSaving => false;

        /// <summary>Gets false, because there is never a take to save.</summary>
        internal static bool LastSaveFailed => false;

        /// <summary>Gets false, because there is no recorder to connect to.</summary>
        public static bool IsConnected => false;

        /// <summary>Gets false whatever the settings request, so no scene shows a recording status.</summary>
        public static bool IsEnabled => false;

        /// <summary>Logs that recording is unavailable when the settings request it.</summary>
        internal static void Init()
        {
            var recordMode = MajEnv.SystemSettings.Common.RecordMode;
            if (recordMode != RecordModeOption.Disable)
            {
                MajDebug.LogWarning(nameof(Recorder), $"Recording is not available on OpenHarmony, record mode {recordMode} is ignored.");
            }
        }

        /// <summary>Does nothing.</summary>
        /// <param name="filename">The requested output name, which is ignored.</param>
        /// <returns>A completed task.</returns>
        public static Task StartRecordAsync(string filename)
        {
            return Task.CompletedTask;
        }

        /// <summary>Does nothing.</summary>
        public static void StopRecord()
        {
        }

        /// <summary>Does nothing.</summary>
        /// <returns>A completed task.</returns>
        public static Task StopRecordAsync()
        {
            return Task.CompletedTask;
        }

        /// <summary>Does nothing.</summary>
        /// <returns>A completed task.</returns>
        internal static Task FinishBeforeNavigationAsync()
        {
            return Task.CompletedTask;
        }

        /// <summary>Does nothing.</summary>
        internal static void OnLateUpdate()
        {
        }

        /// <summary>Repeats the check of <see cref="Init"/> for the changed settings.</summary>
        internal static void OnSettingsChanged()
        {
            Init();
        }
    }
}
#endif
