#nullable enable

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
using MajdataPlay.Recording;

/// <summary>Validates how the game connects the FFmpeg plugin to MajDebug, the storage layer and MRP, without Unity or native FFmpeg.</summary>
static class Program
{
    /// <summary>The number of assertions that passed.</summary>
    static int _checks;

    /// <summary>Counts an assertion and fails the run when it does not hold.</summary>
    /// <param name="condition">The asserted condition.</param>
    /// <param name="message">The description reported when the condition is false.</param>
    /// <exception cref="Exception">The condition is false.</exception>
    static void Check(bool condition, string message)
    {
        _checks++;
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    /// <summary>Runs the checks and reports the observed assertions.</summary>
    /// <returns>Zero when every check passes; one when a check fails.</returns>
    static int Main()
    {
        try
        {
            TestLogRouting();
            TestMajDebugForwarding();
            TestOutputRouting();
            TestCaptureBridge();
            AndroidRecordingTests.Run(Check);
            Console.WriteLine("PASS: " + _checks + " assertions; game FFmpeg log sink and MajDebug log file, storage output opener, MRP bridge, Android hardware selection and smoothed timestamps."
                + " The Android MediaCodec query is compiled only (build with UNITY_ANDROID defines); nothing here runs Unity, MRP rendering,"
                + " native FFmpeg or a device.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    /// <summary>Installs the game's MajDebug sink, as the game does at startup, and checks that every plugin level keeps its MajDebug level.</summary>
    static void TestLogRouting()
    {
        FFmpegLog.Sink = null;
        MajDebugFFmpegLogSink.Install();
        Check(ReferenceEquals(FFmpegLog.Sink, MajDebugFFmpegLogSink.Instance), "game FFmpeg log sink installed");
        Check(MajDebugFFmpegLogSink.ToLogLevel(FFmpegLogLevel.Debug) == LogLevel.Debug
            && MajDebugFFmpegLogSink.ToLogLevel(FFmpegLogLevel.Info) == LogLevel.Info
            && MajDebugFFmpegLogSink.ToLogLevel(FFmpegLogLevel.Warning) == LogLevel.Warning
            && MajDebugFFmpegLogSink.ToLogLevel(FFmpegLogLevel.Error) == LogLevel.Error, "FFmpeg log levels keep their MajDebug levels");
    }

    /// <summary>Checks that a plugin message reaches the MajDebug log file with the <c>FFmpeg</c> tag, as the Unity smokes did before they stopped using MajDebug.</summary>
    /// <remarks>
    /// MajDebug's Unity logger is normally set by its <c>RuntimeInitializeOnLoadMethod</c>, which does not run here, and in the
    /// Editor configuration MajDebug also forwards each written entry to it; a recording <see cref="UnityEngine.Logger"/> stands in.
    /// </remarks>
    static void TestMajDebugForwarding()
    {
        var unityLogger = typeof(MajDebug).GetField("s_unityLogger", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(nameof(MajDebug), "s_unityLogger");
        var handler = new RecordingLogHandler();
        unityLogger.SetValue(null, new UnityEngine.Logger(handler));
        var file = new StringWriter();
        MajDebug.SetLogWriter(file);
        try
        {
            MajDebugFFmpegLogSink.Install();
            FFmpegLog.Sink.Log(FFmpegLogLevel.Warning, "[Validation] forwarded");
            MajDebug.FlushLog();
            var text = file.ToString();
            Check(text.Contains("[FFmpeg][Validation] forwarded"), "plugin message reaches the MajDebug log file with the FFmpeg tag: " + text.Trim());
            Check(handler.Warnings == 1, "MajDebug forwards the plugin warning to Unity's logger once at warning level in the Editor configuration");
        }
        finally
        {
            MajDebug.SetLogWriter(null, false);
        }
    }

    /// <summary>Installs the game's storage-backed output opener, as the game does at startup, and checks that it creates files through <c>FileSystem</c> without overwriting.</summary>
    static void TestOutputRouting()
    {
        FFmpegOutputFiles.Opener = null;
        FileSystemFFmpegOutputFileOpener.Install();
        Check(ReferenceEquals(FFmpegOutputFiles.Opener, FileSystemFFmpegOutputFileOpener.Instance), "game FFmpeg output opener installed");
        var directory = Path.Combine(Path.GetTempPath(), "FFmpegGameValidation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "capture.mkv");
            using (var stream = FileSystemFFmpegOutputFileOpener.Instance.OpenWrite(path))
            {
                Check(stream.CanWrite && stream.CanSeek && stream.Length == 0, "game opener creates an empty seekable file");
                stream.WriteByte(42);
            }

            var refused = false;
            try
            {
                FileSystemFFmpegOutputFileOpener.Instance.OpenWrite(path).Dispose();
            }
            catch (IOException)
            {
                refused = true;
            }

            Check(refused && File.ReadAllBytes(path).Length == 1, "game opener never overwrites an existing file");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    /// <summary>Counts the messages that MajDebug forwards to Unity's logger.</summary>
    sealed class RecordingLogHandler : UnityEngine.ILogHandler
    {
        /// <summary>Gets the number of forwarded warnings.</summary>
        public int Warnings { get; private set; }

        /// <summary>Counts a forwarded message.</summary>
        /// <param name="logType">The Unity log type.</param>
        /// <param name="context">The context object, unused.</param>
        /// <param name="format">The message format.</param>
        /// <param name="args">The format arguments.</param>
        public void LogFormat(UnityEngine.LogType logType, UnityEngine.Object? context, string format, params object[] args)
        {
            if (logType == UnityEngine.LogType.Warning)
            {
                Warnings++;
            }
        }

        /// <summary>Ignores a forwarded exception.</summary>
        /// <param name="exception">The exception.</param>
        /// <param name="context">The context object, unused.</param>
        public void LogException(Exception exception, UnityEngine.Object? context)
        {
        }
    }

    /// <summary>Registers the game's MRP capture bridge twice, as startup and a domain reload do, and checks that it serves MRP.</summary>
    static void TestCaptureBridge()
    {
        MajRenderPipelineFFmpegCaptureBridge.Install();
        MajRenderPipelineFFmpegCaptureBridge.Install();
        // The registry only tests the asset's type, so a managed shell stands in for an asset that Unity would load.
        var mrp = (MajdataPlay.Rendering.MajRenderPipelineAsset)RuntimeHelpers.GetUninitializedObject(typeof(MajdataPlay.Rendering.MajRenderPipelineAsset));
        Check(ReferenceEquals(FFmpegCaptureBridges.Resolve(mrp), MajRenderPipelineFFmpegCaptureBridge.Instance), "game MRP capture bridge registered");
        Check(MajRenderPipelineFFmpegCaptureBridge.Instance.Supports(mrp), "game MRP capture bridge supports MRP");
        FFmpegCaptureBridges.Unregister(MajRenderPipelineFFmpegCaptureBridge.Instance);
        Check(!ReferenceEquals(FFmpegCaptureBridges.Resolve(mrp), MajRenderPipelineFFmpegCaptureBridge.Instance),
            "registering the bridge twice keeps a single registration");
    }
}
