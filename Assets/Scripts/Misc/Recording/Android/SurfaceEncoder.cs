#nullable enable
#if UNITY_ANDROID && !UNITY_EDITOR
using AOT;
using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
using MajdataPlay.IO.Storage;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MajdataPlay.Recording.Android
{
    /// <summary>Owns the recording file and the opaque handle used by FFmpeg on its packet worker.</summary>
    /// <remarks>Close the native session before releasing managed output, including on startup failure.</remarks>
    internal sealed class SurfaceEncoder : IDisposable
    {
        /// <summary>Android plug-in preloaded so Unity supplies the active Vulkan device.</summary>
        private const string Library = "MajSurfaceCapture";
        /// <summary>Requests file size through FFmpeg's seek callback.</summary>
        private const int SeekSize = 0x10000;
        /// <summary>Optional seek modifier unrelated to the seek origin.</summary>
        private const int SeekForce = 0x20000;
        /// <summary>References the stream from the native packet worker for the session lifetime.</summary>
        private GCHandle _owner;
        /// <summary>Stores the seekable video-only output.</summary>
        private readonly Stream _output;
        /// <summary>Records the first write failure without throwing across the ABI.</summary>
        private Exception? _ioError;

        /// <summary>Supplies compressed bytes to the managed output.</summary>
        /// <param name="owner">Rooted output object.</param>
        /// <param name="data">Borrowed FFmpeg buffer.</param>
        /// <param name="size">Byte count.</param>
        /// <returns>Bytes consumed or a negative error code.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int WriteCallback(IntPtr owner, IntPtr data, int size);

        /// <summary>Implements the AVIO seek and length query contract.</summary>
        /// <param name="owner">Rooted output object.</param>
        /// <param name="offset">Signed byte displacement.</param>
        /// <param name="origin">FFmpeg seek mode.</param>
        /// <returns>Resulting position or a negative error code.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate long SeekCallback(IntPtr owner, long offset, int origin);

        /// <summary>Keeps the native write thunk alive while FFmpeg borrows it.</summary>
        private static readonly WriteCallback s_write = Write;
        /// <summary>Keeps the native seek thunk alive while FFmpeg borrows it.</summary>
        private static readonly SeekCallback s_seek = Seek;

        /// <summary>Forwards bounded native diagnostics to the game on the Unity thread, outside render callbacks.</summary>
        internal static unsafe void FlushDiagnostics()
        {
            const int capacity = 512;
            byte* bytes = stackalloc byte[capacity];
            for (var i = 0; i < 32; i++)
            {
                var length = MajSurfaceReadLog(bytes, capacity, out var warning);
                if (length <= 0 || length > capacity)
                {
                    break;
                }
                var message = Encoding.UTF8.GetString(bytes, length);
                if (warning == 0)
                {
                    MajDebug.LogInfo("MajSurface", message);
                }
                else
                {
                    MajDebug.LogWarning("MajSurface", message);
                }
            }
        }

        /// <summary>Creates a private video stream through the game storage backend.</summary>
        /// <param name="path">New Matroska file in the recording's temporary directory.</param>
        /// <exception cref="IOException">The file cannot be created.</exception>
        public SurfaceEncoder(string path)
        {
            _output = FileSystem.File.OpenWrite(path);
            _owner = GCHandle.Alloc(this);
        }

        /// <summary>Gets the native session generation, or zero before creation or after close.</summary>
        public int Session { get; private set; }

        /// <summary>Opens a verified hardware component and acquires the first input image on a worker.</summary>
        /// <param name="component">Exact name verified by Android.</param>
        /// <param name="options">Encoder settings captured before the start request.</param>
        /// <exception cref="NotSupportedException">Hardware or swapchain initialization failed.</exception>
        public void Open(string component, EncoderOptions options)
        {
            var owner = GCHandle.ToIntPtr(_owner);
            var useHevc = options.Format == VideoEncodingFormat.HEVC ? 1 : 0;
            var width = options.Width;
            var height = options.Height;
            var frameRate = options.FrameRate;
            var bitRate = checked((int)options.BitRate);
            var useCbr = options.RateControlMode == VideoRateControlMode.CBR ? 1 : 0;
            var id = MajSurfaceOpen(owner, s_write, s_seek, component, useHevc, width, height, frameRate, bitRate, useCbr);
            if (id <= 0)
            {
                throw new NotSupportedException($"Vulkan surface setup failed for {component} (native error {id}).");
            }
            Session = id;
        }

        /// <summary>Drains hardware packets before unrooting the output.</summary>
        /// <param name="unused">True only if the startup probe never submitted any frames.</param>
        /// <param name="discard">Whether a failed probe is being retired before a hardware retry.</param>
        /// <returns>The written packet count or zero for a discarded attempt.</returns>
        /// <exception cref="NotSupportedException">The previous graphics session could not be retired.</exception>
        /// <exception cref="IOException">Writing the video failed.</exception>
        /// <exception cref="InvalidOperationException">The GPU queue or encoder failed.</exception>
        public int Close(bool unused, bool discard)
        {
            var count = 0;
            if (Session > 0)
            {
                count = MajSurfaceClose(Session, unused ? 1 : 0);
                Session = 0;
            }
            Dispose();
            if (count == AndroidCapturePolicy.SurfaceOutputIo || _ioError != null)
            {
                throw new SurfaceOutputException(_ioError);
            }
            if (count == AndroidCapturePolicy.SurfaceReleaseTimeout || count == AndroidCapturePolicy.SurfaceNoSession)
            {
                throw new NotSupportedException($"Cannot safely retire the Vulkan session (native result {count}).");
            }
            // Never skip the queue flush for a probe that actually submitted images.
            // Its original failure was already reported before the retry.
            if (discard)
            {
                return 0;
            }
            if (!unused && count <= 0)
            {
                throw new InvalidOperationException($"Vulkan recording failed to drain (native result {count}).");
            }
            return count;
        }

        /// <summary>Releases the stream and the callback handle after the native worker has stopped.</summary>
        /// <exception cref="InvalidOperationException">Native FFmpeg still owns the stream.</exception>
        public void Dispose()
        {
            if (Session > 0)
            {
                throw new InvalidOperationException("Close the native session before disposing its output.");
            }
            if (_owner.IsAllocated)
            {
                _owner.Free();
                _output.Dispose();
            }
        }

        /// <summary>Writes a borrowed packet buffer without copying a video frame.</summary>
        /// <param name="owner">Rooted output object.</param>
        /// <param name="data">Compressed bytes, valid for this call.</param>
        /// <param name="size">Number of bytes to write.</param>
        /// <returns>Number of bytes written, or AVERROR(EIO).</returns>
        [MonoPInvokeCallback(typeof(WriteCallback))]
        private static unsafe int Write(IntPtr owner, IntPtr data, int size)
        {
            SurfaceEncoder? target = null;
            try
            {
                target = (SurfaceEncoder)GCHandle.FromIntPtr(owner).Target!;
                target._output.Write(new ReadOnlySpan<byte>(data.ToPointer(), size));
                return size;
            }
            catch (Exception error)
            {
                if (target != null)
                {
                    target._ioError ??= error;
                }
                return -5;
            }
        }

        /// <summary>Supplies seekable Matroska output through the game storage layer.</summary>
        /// <param name="owner">Rooted output object.</param>
        /// <param name="offset">The requested byte displacement.</param>
        /// <param name="origin">Seek origin or AVSEEK_SIZE.</param>
        /// <returns>Resulting byte offset or a negative FFmpeg error code.</returns>
        [MonoPInvokeCallback(typeof(SeekCallback))]
        private static long Seek(IntPtr owner, long offset, int origin)
        {
            SurfaceEncoder? target = null;
            try
            {
                target = (SurfaceEncoder)GCHandle.FromIntPtr(owner).Target!;
                if ((origin & SeekSize) != 0)
                {
                    return target._output.Length;
                }
                origin &= ~SeekForce;
                if (origin < 0 || origin > 2)
                {
                    return -22;
                }
                return target._output.Seek(offset, (SeekOrigin)origin);
            }
            catch (Exception error)
            {
                if (target != null)
                {
                    target._ioError ??= error;
                }
                return -5;
            }
        }

        /// <summary>Allocates native MediaCodec, Vulkan and muxer resources.</summary>
        /// <param name="owner">Managed stream handle.</param>
        /// <param name="write">AVIO write callback.</param>
        /// <param name="seek">AVIO seek callback.</param>
        /// <param name="component">Verified hardware component name.</param>
        /// <param name="hevc">One selects HEVC, zero selects AVC.</param>
        /// <param name="width">Output width.</param>
        /// <param name="height">Output height.</param>
        /// <param name="rate">Nominal frame rate.</param>
        /// <param name="bitrate">Target bits per second.</param>
        /// <param name="cbr">One selects constant rate control.</param>
        /// <returns>Positive session generation, or a negative setup error.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int MajSurfaceOpen(IntPtr owner, WriteCallback write, SeekCallback seek,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string component, int hevc, int width, int height, int rate, int bitrate, int cbr);

        /// <summary>Gets the native rendering event and first ID reserved with Unity.</summary>
        /// <param name="eventId">Receives the capture ID. The following ID releases graphics resources.</param>
        /// <returns>Function pointer for IssuePluginEventAndData.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr MajSurfaceCallback(out int eventId);

        /// <summary>Reserves a bounded native slot without blocking the main thread.</summary>
        /// <param name="session">Active session generation.</param>
        /// <param name="texture">Borrowed resolved scene texture handle.</param>
        /// <param name="timestamp">Elapsed microseconds or minus one for a metadata-only probe.</param>
        /// <returns>An opaque render token or zero when unavailable.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr MajSurfacePrepare(int session, IntPtr texture, long timestamp);

        /// <summary>Copies one native message without retaining the managed buffer.</summary>
        /// <param name="bytes">Writable UTF-8 storage valid only during this call.</param>
        /// <param name="capacity">Maximum number of bytes to copy.</param>
        /// <param name="warning">Receives a nonzero value for a failed operation.</param>
        /// <returns>Number of UTF-8 bytes written, or zero if the queue is empty.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern unsafe int MajSurfaceReadLog(byte* bytes, int capacity, out int warning);

        /// <summary>Checks the first native error and progress of the packet worker.</summary>
        /// <param name="session">Active session generation.</param>
        /// <returns>A negative failure code or the number of successfully muxed packets.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int MajSurfaceWritten(int session);

        /// <summary>Checks the asynchronous render and encoder state.</summary>
        /// <param name="session">Active session generation.</param>
        /// <returns>Zero while opening, one when ready, two after GPU release, negative on failure.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int MajSurfaceState(int session);

        /// <summary>Drains and releases the given generation.</summary>
        /// <param name="session">Active session generation.</param>
        /// <param name="unused">One if no commands targeted the swapchain.</param>
        /// <returns>Written packet count or a negative error code.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int MajSurfaceClose(int session, int unused);
    }
}
#endif
