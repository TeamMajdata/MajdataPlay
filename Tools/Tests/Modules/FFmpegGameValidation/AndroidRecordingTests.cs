#nullable enable
using MajdataPlay.FFmpeg;
using MajdataPlay.FFmpeg.Internal;
using MajdataPlay.Recording.Android;
using MajdataPlay.Settings;
using System;
using System.Collections.Generic;

/// <summary>Validates the production Android transport policy and timestamp selection without JNI.</summary>
internal static class AndroidRecordingTests
{
    /// <summary>Exercises camera negotiation, capability filtering, backend verification and pacing.</summary>
    /// <param name="check">Counts an assertion and throws when it fails.</param>
    internal static void Run(Action<bool, string> check)
    {
        check(default(AndroidCaptureModeOption) == AndroidCaptureModeOption.Auto, "Android default must be Auto");
        CheckStartup(check);
        foreach (var format in new[] { VideoEncodingFormat.HEVC, VideoEncodingFormat.H264 })
        {
            check(AndroidCapturePolicy.TrySurface(AndroidCaptureModeOption.Auto, format, true), "Vulkan Auto probe");
            check(!AndroidCapturePolicy.TrySurface(AndroidCaptureModeOption.Auto, format, false), "Auto without Vulkan");
            check(!AndroidCapturePolicy.TrySurface(AndroidCaptureModeOption.Compatibility, format, true), "Explicit YUV input");
            check(AndroidCapturePolicy.TrySurface(AndroidCaptureModeOption.Surface, format, true), "Forced Surface");
            check(Rejected(() => AndroidCapturePolicy.TrySurface(AndroidCaptureModeOption.Surface, format, false)),
                "Forced Surface cannot fall back");
            CheckHardware(check, format);
        }
        check(!AndroidCapturePolicy.TrySurface(AndroidCaptureModeOption.Auto, VideoEncodingFormat.VP9, true), "VP9 uses buffers");
        check(Rejected(() => AndroidCapturePolicy.TrySurface((AndroidCaptureModeOption)42, VideoEncodingFormat.HEVC, true)),
            "Invalid transport must not bypass policy");
        foreach (var hz in new[] { 60.0, 59.85, 59.94, 59.5, 120.0 })
        {
            CheckClock(check, hz, false);
        }
        CheckClock(check, 59.85, true);
        var stalled = new SurfaceClock(60);
        stalled.TrySample(0, out _);
        stalled.TrySample(1, out var before);
        stalled.TrySample(1 + 2.0 / 60, out var after);
        check(after - before == 33333 && stalled.SourceGaps == 60, "Preserve a missed render");
        stalled.TrySample(1.5, out var resume);
        check(resume == 1500000 && !stalled.TrySample(1.501, out _), "Preserve a long stall without a catch-up burst");
    }

    /// <summary>Requires actual output and permits hardware fallback only for an incompatible startup.</summary>
    /// <param name="check">Reports the result of each check.</param>
    private static void CheckStartup(Action<bool, string> check)
    {
        check(!AndroidCapturePolicy.ConfirmSurfaceOutput(60, 0.124, 15), "Do not commit a brief initial burst");
        check(!AndroidCapturePolicy.ConfirmSurfaceOutput(60, 0.3, 0), "A queued texture is not an encoded frame");
        check(!AndroidCapturePolicy.ConfirmSurfaceOutput(60, 0.3, 1), "One packet does not verify continuous delivery");
        check(!AndroidCapturePolicy.ConfirmSurfaceOutput(60, 0.3, 14), "Wait for all required packets");
        check(AndroidCapturePolicy.ConfirmSurfaceOutput(60, 0.25, 15), "Commit a confirmed take");
        check(AndroidCapturePolicy.ConfirmSurfaceOutput(1, 1, 1), "Low frame rate can verify one packet");
        check(AndroidCapturePolicy.ConfirmSurfaceOutput(120, 0.26, 15), "Bound the output threshold at higher rates");
        check(Rejected(() => AndroidCapturePolicy.ConfirmSurfaceOutput(60, 3, 1)), "Timeout a stalled codec");
        check(Rejected(() => AndroidCapturePolicy.ConfirmSurfaceOutput(60, 0.124, -31)), "Reject a missing first header");
        check(Rejected(() => AndroidCapturePolicy.ConfirmSurfaceOutput(60, 0.124, -27)), "Reject a failed present");
        try
        {
            AndroidCapturePolicy.ConfirmSurfaceOutput(60, 0.2, -40);
            check(false, "Output failure must not be treated as a codec failure");
        }
        catch (System.IO.IOException error)
        {
            check(!AndroidCapturePolicy.CanRetrySurface(AndroidCaptureModeOption.Auto, error), "Do not retry I/O");
            check(AndroidCapturePolicy.IsOutputUnavailable(error), "An unwritable probe must not abort the chart");
            check(!AndroidCapturePolicy.IsHardwareUnavailable(error), "Storage is independent of codec availability");
            check(AndroidCapturePolicy.IsRepeatedStartupFailure(error, new SurfaceOutputException()),
                "Observe a latched native write error once");
            check(!AndroidCapturePolicy.IsRepeatedStartupFailure(error, new System.IO.IOException()),
                "Keep independent file cleanup errors visible");
            check(!AndroidCapturePolicy.IsRepeatedStartupFailure(error, new NotSupportedException()),
                "Keep independent graphics teardown errors visible");
        }
        var denied = new UnauthorizedAccessException();
        check(AndroidCapturePolicy.IsOutputUnavailable(denied) && !AndroidCapturePolicy.CanRetrySurface(AndroidCaptureModeOption.Auto, denied),
            "Do not retry denied storage access");
        check(!AndroidCapturePolicy.IsOutputUnavailable(new OperationCanceledException()), "Keep cancellation separate");
        check(!AndroidCapturePolicy.IsOutputUnavailable(new InvalidOperationException()), "Do not suppress unexpected faults");
        check(AndroidCapturePolicy.IsHardwareUnavailable(new EntryPointNotFoundException()), "Missing Surface entry point");
        check(AndroidCapturePolicy.IsRepeatedStartupFailure(denied, denied), "Same task observed during rollback");
        foreach (var mode in new[] { AndroidCaptureModeOption.Auto, AndroidCaptureModeOption.Surface, AndroidCaptureModeOption.Compatibility })
        {
            check(AndroidCapturePolicy.CanRetrySurface(mode, new NotSupportedException()) == (mode == AndroidCaptureModeOption.Auto),
                "Only Auto may retry a rejected transport");
            check(!AndroidCapturePolicy.CanRetrySurface(mode, new OperationCanceledException()), "Never retry cancellation");
            check(!AndroidCapturePolicy.CanRetrySurface(mode, new OutOfMemoryException()), "Never retry out of memory");
        }
    }

    /// <summary>Verifies the exact input geometry and behavior of the hardware-only selection.</summary>
    /// <param name="check">Reports the result of each check.</param>
    /// <param name="format">Requested hardware format.</param>
    private static void CheckHardware(Action<bool, string> check, VideoEncodingFormat format)
    {
        var options = new EncoderOptions { Width = 2032, Height = 3048, Format = format, FrameRate = 60 };
        AndroidCapturePolicy.RequireHardware(options);
        var snapshot = options.ValidateAndClone();
        check(snapshot.PreferredEncoderType == VideoEncoderType.Hardware && snapshot.RequireHardwareEncoding,
            "Enforce hardware-only encoding through the camera snapshot");
        var query = new Capabilities();
        check(Rejected(() => AndroidCapturePolicy.RequireComponent(null, options, true)), "Missing hardware query");
        foreach (var surface in new[] { true, false })
        {
            query.Color = surface ? 0x7f000789 : 21;
            check(Rejected(() => AndroidCapturePolicy.RequireComponent(query, options, surface)), "Reject unverified candidates");
            query.Available = true;
            check(AndroidCapturePolicy.RequireComponent(query, options, surface) == "physical", "Exact hardware component");
            var expected = surface ? (2032, 3048) : MediaCodecEncoderSelector.GetConfiguredSize(format, 2032, 3048);
            check(query.Size == expected && query.Mime == MediaCodecEncoderSelector.GetMimeType(format), "Preserve coded size and format");
            check(Rejected(() => AndroidCapturePolicy.RequireComponent(query, options, !surface)), "Require matching input format");
            if (!surface)
            {
                query.Color = 19;
                check(AndroidCapturePolicy.RequireComponent(query, options, false) == "physical", "Planar YUV input");
            }
            query.Available = false;
        }
        AndroidCapturePolicy.RequireOpenedHardware(VideoEncoderType.Hardware, MediaCodecEncoderSelector.GetEncoderName(format), format);
        check(Rejected(() => AndroidCapturePolicy.RequireOpenedHardware(VideoEncoderType.Software, "libx264", format)),
            "Do not accept software");
        check(Rejected(() => AndroidCapturePolicy.RequireOpenedHardware(VideoEncoderType.Hardware, "av1_mediacodec", format)),
            "Do not silently substitute codecs");
        check(Rejected(() => AndroidCapturePolicy.RequireOpenedHardware(null, null, format)), "Missing hardware confirmation");
    }

    /// <summary>Runs 72,000 samples of nominal and jittered input against the original FFmpeg selector.</summary>
    /// <param name="check">Reports the result of each check.</param>
    /// <param name="hz">Source render frequency in hertz.</param>
    /// <param name="jitter">Whether to perturb the render time by up to three milliseconds.</param>
    private static void CheckClock(Action<bool, string> check, double hz, bool jitter)
    {
        var clock = new SurfaceClock(60);
        var reference = new CaptureFrameTimeline();
        var previous = -1L;
        var worst = 0d;
        var matches = true;
        var longIntervals = 0;
        for (var i = 0; i < 72000; i++)
        {
            var time = i / hz + (jitter ? 0.003 * Math.Sin(i * 2.21) : 0);
            var recorded = clock.TrySample(time, out var pts);
            matches &= recorded == reference.TryAssign(time * 60, out var tick);
            if (!recorded)
            {
                continue;
            }
            matches &= previous < 0 || pts - previous >= 15999;
            if (time < 1)
            {
                matches &= pts == Math.Round(tick * 1000000.0 / 60);
            }
            if (time > 2)
            {
                worst = Math.Max(worst, Math.Abs(pts / 1e6 - time));
                if (pts - previous > 25000)
                {
                    longIntervals++;
                }
            }
            previous = pts;
        }
        check(matches && clock.SourceGaps == reference.SourceGapFrames, $"Reference selection and increasing PTS at {hz} Hz");
        check(worst < 0.0126 && (jitter || longIntervals == 0), $"No unbounded drift or artificial gaps at {hz} Hz");
    }

    /// <summary>Observes a refusal without suppressing unexpected failures.</summary>
    /// <param name="operation">Policy invocation expected to reject this configuration.</param>
    /// <returns>True when the operation signaled that the configuration is unsupported.</returns>
    private static bool Rejected(Action operation)
    {
        try
        {
            operation();
            return false;
        }
        catch (NotSupportedException)
        {
            return true;
        }
    }

    /// <summary>Models an Android component list with misleading entries before the usable device.</summary>
    private sealed class Capabilities : IFFmpegMediaCodecEncoderQuery
    {
        /// <summary>Gets or sets whether the last component supports the requested rate mode.</summary>
        internal bool Available { get; set; }
        /// <summary>Gets or sets the advertised input format.</summary>
        internal int Color { get; set; }
        /// <summary>Gets the last requested coded size.</summary>
        internal (int, int) Size { get; private set; }
        /// <summary>Gets the last requested MIME type.</summary>
        internal string? Mime { get; private set; }

        /// <inheritdoc/>
        public IReadOnlyList<MediaCodecEncoderCandidate> GetCandidates(string mimeType, int width, int height, int frameRate,
            int bitRate, bool constantBitRate)
        {
            Size = (width, height);
            Mime = mimeType;
            var colors = new[] { Color };
            return new MediaCodecEncoderCandidate[]
            {
                new("alias", true, true, false, colors, true, true, true),
                new("software", false, true, true, colors, true, true, true),
                new("unknown", false, false, false, colors, true, true, true),
                new("size", false, true, false, colors, false, true, true),
                new("bitrate", false, true, false, colors, true, false, true),
                new("physical", false, true, false, colors, frameRate == 60, bitRate == 8000000, Available && !constantBitRate)
            };
        }
    }
}
