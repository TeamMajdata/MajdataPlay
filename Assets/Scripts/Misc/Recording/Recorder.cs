#if !UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
using MajdataPlay.IO;
using MajdataPlay.Runtime;
using MajdataPlay.Settings;
using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Recording
{
    internal static class Recorder
    {
        public static bool IsRecording
        {
            get
            {
                return s_recorder?.IsRecording ?? false;
            }
        }
        /// <summary>Gets whether the built-in recorder is still closing or publishing a previous take.</summary>
        internal static bool IsSaving => !FFmpegRecorder.PendingSave.IsCompleted;

        /// <summary>Gets whether the built-in recorder failed before the result screen requested a stop.</summary>
        internal static bool LastSaveFailed => s_recorder is FFmpegRecorder recorder && recorder.LastSaveFailed;

        public static bool IsConnected
        {
            get
            {
                return s_recorder?.IsConnected ?? false;
            }
        }
        public static bool IsEnabled
        {
            get
            {
                return MajEnv.SystemSettings.Common.RecordMode != RecordModeOption.Disable;
            }
        }

        private static IRecorder? s_recorder;
        private static bool s_isInited = false;

        internal static void Init()
        {
            if (s_isInited)
            {
                return;
            }
            s_isInited = true;
            // The OpenHarmony player compiles Recorder.OpenHarmony.cs instead; this keeps the Editor consistent with it.
            if (PlatformInfo.IsOpenHarmony && MajEnv.SystemSettings.Common.RecordMode != RecordModeOption.Disable)
            {
                MajDebug.LogWarning(nameof(Recorder), $"Recording is not available on OpenHarmony, record mode {MajEnv.SystemSettings.Common.RecordMode} is ignored.");
                return;
            }
            if ((PlatformInfo.IsAndroid || PlatformInfo.IsIOS) && MajEnv.SystemSettings.Common.RecordMode == RecordModeOption.OBSTrigger)
            {
                MajDebug.LogWarning(nameof(Recorder), "OBS Trigger recording is not supported on mobile platforms.");
                return;
            }
            switch (MajEnv.SystemSettings.Common.RecordMode)
            {
                case RecordModeOption.OBSTrigger:
                    s_recorder = new OBSRecorder();
                    break;
                case RecordModeOption.FFmpeg:
                    var capturer = SceneSwitcher.MainCamera.GetComponent<FFmpegCameraCapturer>();
                    var encodingSetting = MajEnv.SystemSettings.Encoding;
                    s_recorder = new FFmpegRecorder(capturer, MajInstances.AudioManager.CreateAudioRecorder(),
                        encodingSetting.ContainerFormat, encodingSetting.AudioGain);
                    var options = capturer.Options;
                    options.Height = GetCaptureDimension(Screen.height, encodingSetting.ResolutionScale);
                    options.Width = GetCaptureDimension(Screen.width, encodingSetting.ResolutionScale);
                    options.Format = encodingSetting.EncodingFormat;
                    options.FrameRate = encodingSetting.FrameRate;
                    options.RateControlMode = encodingSetting.RateControlMode;
                    options.BitRate = encodingSetting.BitRate;
                    options.MaximumBitRate = Math.Max(encodingSetting.BitRate, encodingSetting.MaximumBitRate);
#if UNITY_ANDROID && !UNITY_EDITOR
                    Android.AndroidCapturePolicy.RequireHardware(options);
#else
                    options.PreferredEncoderType = (VideoEncoderType)encodingSetting.PreferredEncoder;
#endif
                    break;
                case RecordModeOption.Disable:
                    return;
                default:
                    MajDebug.LogError(nameof(Recorder), "Unsupported record mode: " + MajEnv.SystemSettings.Common.RecordMode);
                    break;
            }
            GameManager.OnAppQuit += OnApplicationQuit;
        }
        /// <summary>Scales a screen dimension to the even size that 4:2:0 video requires.</summary>
        /// <param name="pixels">The screen width or height in pixels, odd on some phones such as 1179x2556 iPhones.</param>
        /// <param name="scale">The configured recording scale.</param>
        /// <returns>The scaled dimension rounded down to an even number, at least two.</returns>
        internal static int GetCaptureDimension(int pixels, float scale)
        {
            return Math.Max(2, (int)(pixels * scale) & ~1);
        }

        public static void StartRecord(string filename)
        {
            if (s_recorder is null || !IsEnabled || !s_recorder.IsConnected)
            {
                return;
            }
            s_recorder.SetOutputName(filename);
            s_recorder.StartRecord();
        }
        public static Task StartRecordAsync(string filename)
        {
            if (s_recorder is null || !IsEnabled || !s_recorder.IsConnected)
            {
                return Task.CompletedTask;
            }
            s_recorder.SetOutputName(filename);
            return s_recorder.StartRecordAsync();
        }
        public static void StopRecord()
        {
            if (s_recorder is null || !IsEnabled || !s_recorder.IsConnected)
            {
                return;
            }
            s_recorder.StopRecord();
        }
        /// <summary>Stops recording and keeps navigation pending until the final file operation completes.</summary>
        /// <returns>The recorder stop task, including any FFmpeg save still running after a disconnect.</returns>
        public static Task StopRecordAsync()
        {
            if (s_recorder is null || !IsEnabled || !s_recorder.IsConnected)
            {
                return FFmpegRecorder.PendingSave;
            }
            return s_recorder.StopRecordAsync();
        }

        /// <summary>Finishes built-in capture on direct retries and returns that bypass the ordinary result screen.</summary>
        /// <returns>An observed task that completes after saving and any failure recovery.</returns>
        internal static Task FinishBeforeNavigationAsync()
        {
            if (s_recorder is FFmpegRecorder recorder && recorder.IsRecording)
            {
                return recorder.StopAndObserveAsync();
            }
            return FFmpegRecorder.PendingSave;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Checks whether the current encoder worker already logged this startup failure.</summary>
        /// <param name="failure">Exception from the current start task.</param>
        /// <returns>True when the caller only needs to display the recording warning.</returns>
        internal static bool HasReportedCameraFailure(Exception failure)
        {
            return s_recorder is FFmpegRecorder recorder && recorder.HasReportedCameraFailure(failure);
        }
#endif

        internal static void OnLateUpdate()
        {
            if (s_recorder is null)
            {
                return;
            }
            s_recorder.OnLateUpdate();
        }
        internal static void OnSettingsChanged()
        {
            if (s_recorder is not null)
            {
                s_recorder.Dispose();
                s_recorder = null;
                GameManager.OnAppQuit -= OnApplicationQuit;
            }
            s_isInited = false;
            Init();
        }
        private static void OnApplicationQuit(object? sender, EventArgs? e)
        {
            if (s_recorder is null || !IsEnabled || !s_recorder.IsConnected)
            {
                return;
            }
            s_recorder.StopRecord();
            GameManager.OnAppQuit -= OnApplicationQuit;
        }
    }
}
#endif
