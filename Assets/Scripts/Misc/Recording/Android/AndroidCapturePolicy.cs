#nullable enable
using MajdataPlay.FFmpeg;
using MajdataPlay.Settings;
using System;
using System.Collections.Generic;

namespace MajdataPlay.Recording.Android
{
    /// <summary>Reports the latched AVIO write error observed by both the probe and the close operation.</summary>
    internal sealed class SurfaceOutputException : System.IO.IOException
    {
        /// <summary>Creates an output failure for this Surface session.</summary>
        /// <param name="cause">Managed storage error, if the write or seek callback supplied one.</param>
        internal SurfaceOutputException(Exception? cause = null)
            : base($"Writing the hardware video stream failed (native result {AndroidCapturePolicy.SurfaceOutputIo}).", cause)
        {
        }
    }

    /// <summary>Chooses a transport for one fixed codec, resolution and rate on Android.</summary>
    internal static class AndroidCapturePolicy
    {
        /// <summary>Android MediaCodec COLOR_FormatSurface.</summary>
        private const int SurfaceColor = 0x7f000789;
        /// <summary>Android MediaCodec COLOR_FormatYUV420Planar.</summary>
        private const int PlanarColor = 19;
        /// <summary>Android MediaCodec COLOR_FormatYUV420SemiPlanar.</summary>
        private const int SemiPlanarColor = 21;

        /// <summary>Native failure to write the intermediate file, independent of video transport.</summary>
        internal const int SurfaceOutputIo = -40;
        /// <summary>Native session no longer belongs to the supplied generation.</summary>
        internal const int SurfaceNoSession = -2;
        /// <summary>Unity did not retire the old swapchain in time for a safe restart.</summary>
        internal const int SurfaceReleaseTimeout = -3;

        /// <summary>Accepts only sustained packet delivery, including the Matroska header and first output.</summary>
        /// <param name="frameRate">Requested capture rate in frames per second.</param>
        /// <param name="seconds">Time since the provisional audio and video clocks started.</param>
        /// <param name="packets">Successfully muxed packet count or a negative native error.</param>
        /// <returns>True once a quarter second and the required output count have both been observed.</returns>
        /// <exception cref="NotSupportedException">Surface output failed or stalled during startup.</exception>
        /// <exception cref="System.IO.IOException">The destination failed to accept the encoded output.</exception>
        internal static bool ConfirmSurfaceOutput(int frameRate, double seconds, int packets)
        {
            if (packets == SurfaceOutputIo)
            {
                throw new SurfaceOutputException();
            }
            if (packets < 0)
            {
                throw new NotSupportedException($"Vulkan packet probe failed (native result {packets}).");
            }
            // The game provisions four seconds of audio buffering. Bound the
            // provisional take below that limit, even if the encoder never replies.
            var required = Math.Min(15, (frameRate + 3) / 4);
            if (seconds >= 3)
            {
                throw new NotSupportedException($"Vulkan packet probe timed out ({packets}/{required} packets).");
            }
            return seconds >= 0.25 && packets >= required;
        }

        /// <summary>Limits retries to hardware transport failures before startup has completed.</summary>
        /// <param name="mode">Configured Android capture mode.</param>
        /// <param name="error">Failure from the Surface setup or output probe only.</param>
        /// <returns>Whether the game may try the original hardware buffer path once.</returns>
        internal static bool CanRetrySurface(AndroidCaptureModeOption mode, Exception error)
        {
            return mode == AndroidCaptureModeOption.Auto && IsHardwareUnavailable(error);
        }

        /// <summary>Identifies a requested hardware path that is missing or unsupported on this device.</summary>
        /// <param name="error">The failure during recording startup.</param>
        /// <returns>True when gameplay can continue without the requested encoder.</returns>
        internal static bool IsHardwareUnavailable(Exception error)
        {
            return error is NotSupportedException || error is DllNotFoundException || error is EntryPointNotFoundException
                || error is BadImageFormatException || error is UnityEngine.AndroidJavaException;
        }

        /// <summary>Identifies output failures that remain fatal to recording regardless of the transport.</summary>
        /// <param name="error">The failure during recording startup.</param>
        /// <returns>True if the game should show the save warning and continue the chart.</returns>
        internal static bool IsOutputUnavailable(Exception error)
        {
            return error is System.IO.IOException || error is UnauthorizedAccessException;
        }

        /// <summary>Distinguishes a repeated observation of one startup fault from an independent cleanup failure.</summary>
        /// <param name="startup">Failure that the caller will report.</param>
        /// <param name="cleanup">Failure when closing the same provisional session.</param>
        /// <returns>True for the same task fault, cancellation or latched Surface write failure.</returns>
        internal static bool IsRepeatedStartupFailure(Exception startup, Exception cleanup)
        {
            return ReferenceEquals(startup, cleanup)
                || (startup is OperationCanceledException && cleanup is OperationCanceledException)
                || (startup is SurfaceOutputException && cleanup is SurfaceOutputException);
        }

        /// <summary>Overrides legacy software preferences before MajFFmpeg snapshots the camera options.</summary>
        /// <param name="options">Android recording options owned by the game camera.</param>
        internal static void RequireHardware(EncoderOptions options)
        {
            options.PreferredEncoderType = VideoEncoderType.Hardware;
            options.RequireHardwareEncoding = true;
        }

        /// <summary>Determines whether to attempt surface initialization before recording starts.</summary>
        /// <param name="mode">Requested input path.</param>
        /// <param name="format">Codec selected in the game.</param>
        /// <param name="vulkanCamera">Whether MRP can supply a Vulkan main camera texture.</param>
        /// <returns>True to try the fast path, false to start the existing MediaCodec capturer.</returns>
        /// <exception cref="NotSupportedException">The requested mode cannot run on this camera or codec.</exception>
        internal static bool TrySurface(AndroidCaptureModeOption mode, VideoEncodingFormat format, bool vulkanCamera)
        {
            var supported = vulkanCamera && (format == VideoEncodingFormat.HEVC || format == VideoEncodingFormat.H264);
            return mode switch
            {
                AndroidCaptureModeOption.Auto => supported,
                AndroidCaptureModeOption.Surface when supported => true,
                AndroidCaptureModeOption.Compatibility => false,
                _ => throw new NotSupportedException($"Cannot use {mode} capture with {format} on this camera.")
            };
        }

        /// <summary>Requires Android to report a matching hardware component for the exact input mode.</summary>
        /// <param name="query">Android capability service used by the FFmpeg plugin.</param>
        /// <param name="options">Requested display size, frame rate, bitrate and rate control.</param>
        /// <param name="surface">True for a native surface, false for the original YUV input.</param>
        /// <returns>The exact name of a compatible non-alias hardware encoder.</returns>
        /// <exception cref="NotSupportedException">Hardware cannot be verified or no matching component exists.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Invalid dimensions, frame rate or bitrates.</exception>
        internal static string RequireComponent(IFFmpegMediaCodecEncoderQuery? query, EncoderOptions options, bool surface)
        {
            if (query == null)
            {
                throw new NotSupportedException("Android hardware codec detection is unavailable.");
            }
            var width = options.Width;
            var height = options.Height;
            if (width < 2 || height < 2 || width > 16384 || height > 16384 || ((width | height) & 1) != 0
                || options.FrameRate < 1 || options.FrameRate > 240 || options.BitRate < 1000
                || options.MaximumBitRate < options.BitRate || options.MaximumBitRate > int.MaxValue
                || (options.RateControlMode != VideoRateControlMode.VBR && options.RateControlMode != VideoRateControlMode.CBR))
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Invalid Android encoder configuration.");
            }
            var mime = options.Format switch
            {
                VideoEncodingFormat.H264 => "video/avc",
                VideoEncodingFormat.HEVC => "video/hevc",
                VideoEncodingFormat.VP9 when !surface => "video/x-vnd.on2.vp9",
                VideoEncodingFormat.AV1 when !surface => "video/av01",
                _ => throw new NotSupportedException($"No hardware input path for {options.Format}.")
            };

            // FFmpeg pads CPU input to macroblocks and applies bitstream cropping.
            // Its Surface path configures the visible dimensions directly.
            if (!surface && (options.Format == VideoEncodingFormat.H264 || options.Format == VideoEncodingFormat.HEVC))
            {
                width = (width + 15) & ~15;
                height = (height + 15) & ~15;
            }
            IReadOnlyList<MediaCodecEncoderCandidate> candidates;
            try
            {
                candidates = query.GetCandidates(mime, width, height, options.FrameRate, (int)options.BitRate,
                    options.RateControlMode == VideoRateControlMode.CBR)
                    ?? throw new NotSupportedException("MediaCodec returned no component list.");
            }
            catch (Exception error) when (error is not OperationCanceledException && error is not NotSupportedException
                && error is not OutOfMemoryException)
            {
                throw new NotSupportedException($"Cannot verify a hardware encoder for {mime}: {error.Message}", error);
            }
            foreach (var candidate in candidates)
            {
                if (candidate.IsAlias || candidate.IsSoftwareOnly || !candidate.IsHardwareAccelerated
                    || !candidate.SupportsSizeAndRate || !candidate.SupportsBitRate || !candidate.SupportsBitRateMode)
                {
                    continue;
                }
                foreach (var color in candidate.ColorFormats)
                {
                    if (surface ? color == SurfaceColor : color == SemiPlanarColor || color == PlanarColor)
                    {
                        return candidate.Name;
                    }
                }
            }
            var input = surface ? "Surface" : "YUV";
            throw new NotSupportedException($"No hardware MediaCodec {mime} {input} encoder for {width}x{height}@{options.FrameRate}.");
        }

        /// <summary>Verifies the opened encoder before audio starts or any rendered frame can be submitted.</summary>
        /// <param name="type">Actual backend reported by the capturer.</param>
        /// <param name="encoder">The FFmpeg encoder that successfully opened.</param>
        /// <param name="format">Original requested format.</param>
        /// <exception cref="NotSupportedException">The backend or codec differs from the hardware request.</exception>
        internal static void RequireOpenedHardware(VideoEncoderType? type, string? encoder, VideoEncodingFormat format)
        {
            var expected = format switch
            {
                VideoEncodingFormat.H264 => "h264_mediacodec",
                VideoEncodingFormat.HEVC => "hevc_mediacodec",
                VideoEncodingFormat.VP9 => "vp9_mediacodec",
                VideoEncodingFormat.AV1 => "av1_mediacodec",
                _ => null
            };
            if (type != VideoEncoderType.Hardware || expected == null || encoder != expected)
            {
                throw new NotSupportedException($"Recording refused: {format} requires a matching hardware MediaCodec encoder.");
            }
        }
    }
}
