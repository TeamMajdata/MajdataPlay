#nullable enable
using Godot;
using MajdataPlay.FFmpeg.Internal;
using MajdataPlay.FFmpeg.Interop;
using MajdataPlay.Settings;
using FFmpeg.AutoGen;
using System;
using System.Runtime.InteropServices;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Uploads frames from the original MajFFmpeg worker to the converted RawImage.</summary>
    internal sealed class VideoSurface : IDisposable
    {
        /// <summary>Gets the timestamp of the last frame handed to Godot.</summary>
        internal double PresentationTime { get; private set; } = -1;

        /// <summary>The bounded decoder and its seekable media timeline.</summary>
        private VideoDecodeSession _decoder;

        /// <summary>Local file reopened if the OS codec accepts the stream but cannot deliver frames.</summary>
        private readonly string _path;

        /// <summary>Whether this stream still permits one hardware-to-software transition.</summary>
        private bool _mayRetry = MajEnv.SystemSettings.Decoding.PreferredDecoder == FFmpegCodecPreference.Hardware;

        /// <summary>Seconds to wait for a blocking input operation or a missing hardware frame.</summary>
        private readonly int _timeout = Math.Clamp(MajEnv.SystemSettings.Decoding.IOTimeoutSeconds, 1, int.MaxValue / 1000);

        /// <summary>Number of decoded frames waiting for presentation.</summary>
        private readonly int _capacity = 3;

        /// <summary>Whether the movie fills its rectangle instead of keeping the aspect ratio of the video.</summary>
        private readonly bool _stretch;

        /// <summary>First playback position for which the device has not delivered a due frame.</summary>
        private double? _waitingSince;

        /// <summary>The converted movie surface in the Unity background canvas.</summary>
        private readonly TextureRect _surface;

        /// <summary>Fallback jacket while the decoder prepares the first frame.</summary>
        private readonly TextureRect? _cover;

        /// <summary>RGBA staging image reused for each upload.</summary>
        private readonly Image _image = new();

        /// <summary>Texture updated in place while the video dimensions are unchanged.</summary>
        private ImageTexture? _texture;

        /// <summary>End of the last presented frame in seconds.</summary>
        private double _lastFrameEnd;

        /// <summary>Last presentation request for detecting transport discontinuities.</summary>
        private double _lastPosition = -1;

        /// <summary>Gets the decoder error which stopped the presentation, or null while the stream is usable.</summary>
        internal string? Failure { get; private set; }

        /// <summary>Gets whether the open file supports a different start position.</summary>
        internal bool CanSeek => _decoder.Info?.CanSeek ?? false;

        /// <summary>Gets the media length in seconds, or zero when unknown.</summary>
        internal double Duration => _decoder.Info?.Duration ?? 0;

        /// <summary>Resolves the platform-specific library names compiled by FFmpeg.AutoGen.</summary>
        /// <param name="native">The native plugin root in the Unity checkout.</param>
        internal static void Initialize(string native)
        {
            var arch = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X86 => "x86",
                Architecture.X64 => "x86_64",
                _ => string.Empty
            };
            var platform = OS.GetName();
            var bundle = platform == "macOS" && !OS.HasFeature("editor");
            DllImportResolver resolve = (name, _, _) =>
            {
                if (platform == "Android")
                {
                    return NativeLibrary.Load($"lib{name}.so");
                }
                if (platform == "iOS" && name == "__Internal")
                {
                    return NativeLibrary.GetMainProgramHandle();
                }
                if (platform is not ("macOS" or "Windows" or "Linux") || arch.Length == 0)
                {
                    return IntPtr.Zero;
                }
                var library = platform == "Windows" ? name + ".dll" : name;
                if (bundle)
                {
                    return NativeLibrary.Load($"{native}/{library}");
                }
                return NativeLibrary.Load($"{native}/{platform}/{arch}/{library}");
            };
            NativeLibrary.SetDllImportResolver(typeof(VideoDecodeSession).Assembly, resolve);
            NativeLibrary.SetDllImportResolver(typeof(global::FFmpeg.AutoGen.ffmpeg).Assembly, resolve);
#if GODOT_ANDROID
            Platform.Android.AndroidRuntime.Initialize();
#endif
        }

        /// <summary>Starts loading the selected local background movie.</summary>
        /// <param name="background">The converted Background object.</param>
        /// <param name="path">The local file chosen by the song scanner.</param>
        internal VideoSurface(Control background, string path)
        {
            _surface = background.GetNode<TextureRect>("VideoRenderer");
            _cover = background.GetNode<TextureRect>("Cover");
            _surface.SelfModulate = _cover.SelfModulate;
            _surface.Hide();
            _path = path;
            _decoder = Open(path, _mayRetry);
        }

        /// <summary>Opens a movie on a renderer whose owner manages the fallback jacket.</summary>
        /// <param name="surface">Converted RawImage or effect renderer.</param>
        /// <param name="path">Resolved local movie.</param>
        internal VideoSurface(TextureRect surface, string path)
        {
            _surface = surface;
            _surface.Hide();
            _path = path;
            _decoder = Open(path, _mayRetry);
        }

        /// <summary>Opens a movie on a RawImage with the settings serialized on its FFmpegVideoPlayer.</summary>
        /// <param name="surface">The rectangle filled by the movie.</param>
        /// <param name="path">Local movie file.</param>
        /// <param name="hardware">Whether to prefer hardware decoding.</param>
        /// <param name="timeout">Positive I/O timeout in seconds.</param>
        /// <param name="capacity">The number of buffered frames, from one to eight.</param>
        internal VideoSurface(TextureRect surface, string path, bool hardware, int timeout, int capacity)
        {
            _surface = surface;
            _surface.Hide();
            _path = path;
            _mayRetry = hardware;
            _timeout = Math.Clamp(timeout, 1, int.MaxValue / 1000);
            _capacity = capacity;
            _stretch = true;
            _decoder = Open(path, _mayRetry);
        }

        /// <summary>Gets the movie length in seconds, or zero until the decoder reports it.</summary>
        internal double Length => _decoder.Info?.Duration ?? 0;

        /// <summary>Gets whether every frame of the movie has been presented.</summary>
        internal bool EndOfStream => _decoder.EndOfStream;

        /// <summary>Gets the decoder failure, or null.</summary>
        internal Exception? Error => _decoder.Error;

        /// <summary>Resolves the source effect using the original video extension order.</summary>
        /// <param name="surface">The target effect rectangle.</param>
        /// <returns>The active video or null if the original movie is unavailable.</returns>
        internal static VideoSurface? PlayEffect(TextureRect surface)
        {
            var relative = surface.GetMeta("movie").AsString();
            foreach (var extension in MajEnv.SupportedVideoFormats)
            {
                var file = MajEnv.AssetsDirectory.FindFileAt(relative + extension);
                if (file != null)
                {
                    var video = new VideoSurface(surface, file.Location);
                    surface.ZIndex = FieldDepth.Movie;
                    video.PositionEffect();
                    return video;
                }
            }
            GD.PushWarning($"[Video] Missing effect {relative}.");
            return null;
        }

        /// <summary>Projects the serialized SpriteRenderer bounds through the active playfield.</summary>
        internal void PositionEffect()
        {
            var session = PlayerSession.Instance;
            var bounds = _surface.GetMeta("movie_rect").AsRect2();
            _surface.Size = bounds.Size * session.PixelsPerUnit;
            _surface.Position = session.Display.GetCenter() + bounds.Position * session.PixelsPerUnit;
        }

        /// <summary>Opens the original decoder using the configured I/O timeout.</summary>
        /// <param name="path">Local chart or effect file.</param>
        /// <param name="hardware">Whether to request the platform decoder with FFmpeg's fallback support.</param>
        /// <returns>A bounded original MajFFmpeg decoder.</returns>
        private VideoDecodeSession Open(string path, bool hardware)
        {
            var options = new DecoderOptions { IOTimeoutMilliseconds = _timeout * 1000 };
            if (hardware)
            {
                PreferHardware(options);
            }
            return new VideoDecodeSession(path, options, _capacity);
        }

        /// <summary>Supplies the platform backend to MajFFmpeg while retaining its RGBA-upload fallback path.</summary>
        /// <param name="options">The original playback worker's configuration.</param>
        private static void PreferHardware(DecoderOptions options)
        {
            if (OS.GetName() == "Android")
            {
                try
                {
                    VulkanVideoInterop.InitializeAndroid();
                    options.HardwareDeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_MEDIACODEC;
                }
                catch (Exception error) when (error is NotSupportedException or EntryPointNotFoundException)
                {
                    Diagnostics.MajDebug.LogWarning("FFmpeg", $"[Interop] MediaCodec is unavailable. {error.Message}");
                }
            }
            else if (OS.GetName() is "macOS" or "iOS")
            {
                options.HardwareDeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_VIDEOTOOLBOX;
            }
            else
            {
                options.HardwareDeviceType = HardwareGpuCatalog.DeviceType;
            }
        }

        /// <summary>Stops the worker clock while the preview transport is paused.</summary>
        internal void Pause()
        {
            _decoder.SetPlayback(playing: false);
        }

        /// <summary>Reopens a stalled hardware stream at the current audio position, once.</summary>
        /// <param name="position">Time on the original video timeline.</param>
        /// <param name="reason">The worker failure or timeout condition.</param>
        private void RetrySoftware(double position, string reason)
        {
            _mayRetry = false;
            _waitingSince = null;
            Diagnostics.MajDebug.LogWarning("FFmpeg", $"[Decoder] {reason} Retrying software decode at {position:F3}s.");
            _decoder.Dispose();
            _decoder = Open(_path, false);
            _decoder.Seek(position);
            _lastPosition = position;
        }

        /// <summary>Uploads the first decoded frame without starting the worker clock.</summary>
        /// <returns>Whether the frame has been presented.</returns>
        /// <exception cref="Exception">The decoder could not read the file.</exception>
        /// <exception cref="InvalidOperationException">The file contains no pictures.</exception>
        internal bool PresentFirst()
        {
            var canRetry = _mayRetry && _decoder.Info?.HardwareDecoding == true;
            if (_decoder.Error is Exception error)
            {
                if (!canRetry)
                {
                    throw error;
                }
                RetrySoftware(0, error.GetType().Name);
                return false;
            }
            using var frame = _decoder.TakeFrame();
            if (frame != null)
            {
                _waitingSince = null;
                Present(frame);
                return true;
            }
            if (_decoder.EndOfStream)
            {
                throw new InvalidOperationException("The input contains no decodable video frames.");
            }
            if (canRetry)
            {
                var now = MajTimeline.UnscaledTime.TotalSeconds;
                _waitingSince ??= now;
                if (now - _waitingSince.Value >= _timeout)
                {
                    RetrySoftware(0, "No frame arrived before the configured decoder timeout.");
                }
            }
            return false;
        }

        /// <summary>Checks whether the last frame has been displayed for its complete duration.</summary>
        /// <param name="position">Current media time in seconds.</param>
        /// <returns>Whether playback has reached the end of the file.</returns>
        internal bool IsEnded(double position)
        {
            return _decoder.EndOfStream && position >= _lastFrameEnd;
        }

        /// <summary>Selects the newest due frame using the music clock and releases it immediately after uploading.</summary>
        /// <param name="position">Current media position in seconds.</param>
        internal void Display(double position)
        {
            if (Failure != null)
            {
                return;
            }
            if (_decoder.Error is Exception error)
            {
                if (_mayRetry && _decoder.Info?.HardwareDecoding == true)
                {
                    RetrySoftware(position, error.GetType().Name);
                    return;
                }
                Failure = error.Message;
                _surface.Hide();
                _cover?.Show();
                GD.PushWarning($"[Video] Cannot present the background movie. {error.Message}");
                return;
            }
            if (position < _lastPosition || position - Math.Max(_lastPosition, 0) > 0.5)
            {
                _waitingSince = null;
                _decoder.Seek(position);
            }
            _lastPosition = position;
            _decoder.SetPlayback(position, playing: true);
            using var frame = _decoder.TakeLatestFrame(position);
            if (frame == null)
            {
                var stalled = _mayRetry && _decoder.Info?.HardwareDecoding == true
                    && _decoder.BufferedFrames == 0 && !_decoder.EndOfStream;
                if (stalled)
                {
                    _waitingSince ??= position;
                    if (position - _waitingSince.Value >= _timeout)
                    {
                        RetrySoftware(position, "No frame arrived before the configured decoder timeout.");
                    }
                }
                else
                {
                    _waitingSince = null;
                }
                return;
            }
            _waitingSince = null;
            Present(frame);
        }

        /// <summary>Copies the decoded pixels into the texture and fits the surface to the picture.</summary>
        /// <param name="frame">Frame still owned by the caller.</param>
        private unsafe void Present(DecodedVideoFrame frame)
        {
            var pixels = new ReadOnlySpan<byte>(frame.Data.ToPointer(), frame.DataSize);
            _image.SetData(frame.Width, frame.Height, false, Image.Format.Rgba8, pixels);
            if (_texture == null || _texture.GetWidth() != frame.Width || _texture.GetHeight() != frame.Height)
            {
                _texture?.Dispose();
                _texture = ImageTexture.CreateFromImage(_image);
                _surface.Texture = _texture;
                if (!_stretch)
                {
                    _surface.Scale = new Vector2(1, (float)frame.Height / frame.Width);
                }
                _surface.Show();
                _cover?.Hide();
                GD.Print($"[Video] {frame.Width}x{frame.Height} {_decoder.Info?.Codec} at {frame.PresentationTime:F3}s");
            }
            else
            {
                _texture.Update(_image);
            }
            PresentationTime = frame.PresentationTime;
            _lastFrameEnd = frame.PresentationTime + Math.Max(0.001, frame.Duration);
        }

        /// <summary>Stops the decoder before releasing the rendering resources.</summary>
        public void Dispose()
        {
            _decoder.Dispose();
            _surface.Texture = null;
            _texture?.Dispose();
            _image.Dispose();
        }
    }
}
