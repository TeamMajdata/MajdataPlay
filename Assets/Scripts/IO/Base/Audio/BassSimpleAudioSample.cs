#if !UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.IO.Storage;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
using ManagedBass;
using ManagedBass.Fx;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
#nullable enable
namespace MajdataPlay.IO
{
    public class BassSimpleAudioSample : AudioSampleWrap, IPcmSource
    {
        private int _stream = -1;
        private int _decode = -1;
        private double _length = 0;

        private float _volume = 1f;

#if UNITY_ANDROID || UNITY_EDITOR
        /// <summary>Gets the rendered position on the playing handle, or NaN when unavailable.</summary>
        internal double RenderedSeconds
        {
            get
            {
                if (_isDisposed)
                {
                    return double.NaN;
                }
                var bytes = Bass.ChannelGetPosition(_stream, PositionFlags.Bytes | PositionFlags.Decode);
                return bytes < 0 ? double.NaN : Bass.ChannelBytes2Seconds(_stream, bytes);
            }
        }
#endif

        /// <summary>The level measured when the track was decoded; the volume setter resolves its gain.</summary>
        private readonly AudioLevel _level;
        private bool _isSpeedChangeSupported = false;
        public override bool IsLoop
        {
            get
            {
                ThrowIfDisposed();
                return Bass.ChannelHasFlag(_stream, BassFlags.Loop);
            }
            set
            {
                ThrowIfDisposed();
                if (value)
                {
                    Bass.ChannelAddFlag(_stream, BassFlags.Loop);
                }
                else
                {
                    Bass.ChannelRemoveFlag(_stream, BassFlags.Loop);
                }
            }
        }
        public override bool IsEmpty => false;
        public override double CurrentSec
        {
            get
            {
                ThrowIfDisposed();
                ThrowIfCanSeekNotSupported();
                return Bass.ChannelBytes2Seconds(_stream, Bass.ChannelGetPosition(_stream));
            }
            set
            {
                ThrowIfDisposed();
                Bass.ChannelSetPosition(_stream, Bass.ChannelSeconds2Bytes(_stream, value));
            }
        }
        public override float Volume
        {
            get
            {
                ThrowIfDisposed();
                return _volume;
            }
            set
            {
                ThrowIfDisposed();
                _volume = value.Clamp(0, 2) * _level.Gain(MajEnv.UserSettings.Volume.LoudnessNormalization) * AudioManager.BassSourceGain;
                Bass.ChannelSetAttribute(_stream, ChannelAttribute.Volume, _volume);
            }
        }
        public override float Speed 
        {
            get
            {
                ThrowIfDisposed();
                if (_isSpeedChangeSupported)
                {
                    return (float)Bass.ChannelGetAttribute(_stream, ChannelAttribute.Tempo) / 100f + 1f;
                }
                else
                {
                    return 1f;
                }
            }
            set
            {
                ThrowIfDisposed();
                if (_isSpeedChangeSupported)
                {
                    Bass.ChannelSetAttribute(_stream, ChannelAttribute.Tempo, (value - 1) * 100f);
                }
                else
                {
                    return;
                }
            }
        }

        public override TimeSpan Length
        {
            get
            {
                return TimeSpan.FromSeconds(_length);
            }
        }
        public override bool IsPlaying
        {
            get
            {
                ThrowIfDisposed();
                return Bass.ChannelIsActive(_stream) == PlaybackState.Playing;
            }
        }

        /// <inheritdoc/>
        public override bool SupportsSpeedChange => _isSpeedChangeSupported;

        /// <inheritdoc/>
        public override AudioTrackFormat SourceFormat
        {
            get
            {
                ThrowIfDisposed();
                var handle = _decode != 0 && _decode != -1 ? _decode : _stream;
                if (!Bass.ChannelGetInfo(handle, out var info))
                {
                    return default;
                }

                return new AudioTrackFormat(info.Frequency, info.Channels);
            }
        }

        /// <inheritdoc/>
        public override bool TryGetHeardPosition(out double seconds)
        {
            seconds = 0;
            ThrowIfDisposed();
            if (_stream == 0 || _stream == -1 || Bass.ChannelIsActive(_stream) != PlaybackState.Playing)
            {
                return false;
            }

            try
            {
                var position = Bass.ChannelGetPosition(_stream, PositionFlags.Bytes);
                if (position < 0)
                {
                    return false;
                }

                seconds = Bass.ChannelBytes2Seconds(_stream, position);
                return true;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return false;
            }
        }
        readonly GCHandle _dataHandle;
        /// <summary>Creates a sample that plays a channel and may own the pinned bytes it reads.</summary>
        /// <param name="stream">The playback channel; the sample frees it when it is disposed.</param>
        /// <param name="level">The measured level whose gain is applied when setting the volume.</param>
        /// <param name="dataHandle">The pin of the encoded bytes the channel reads; the sample frees it when it is disposed.</param>
        /// <param name="speedChange">Whether the channel was created by the tempo add-on.</param>
        /// <exception cref="ArgumentException"><paramref name="stream"/> is zero.</exception>
        BassSimpleAudioSample(int stream, AudioLevel level, GCHandle dataHandle, bool speedChange = false)
        {
            if (stream is 0)
            {
                throw new ArgumentException(nameof(stream));
            }

            _stream = stream;
            _level = level;
            _isSpeedChangeSupported = speedChange;
            _length = Bass.ChannelBytes2Seconds(_stream, Bass.ChannelGetLength(_stream));
            Bass.ChannelStop(_stream);
            Bass.ChannelSetPosition(_stream, 0);

            MajDebug.LogInfo(Bass.LastError);
            _dataHandle = dataHandle;
        }
        /// <summary>Creates a sample that plays a channel created elsewhere.</summary>
        /// <param name="stream">The playback channel; the sample frees it when it is disposed.</param>
        /// <param name="level">The measured level whose gain is applied when setting the volume.</param>
        /// <param name="speedChange">Whether the channel was created by the tempo add-on.</param>
        /// <exception cref="ArgumentException"><paramref name="stream"/> is zero.</exception>
        public BassSimpleAudioSample(int stream, AudioLevel level, bool speedChange = false): this(stream, level, default, speedChange)
        {

        }
        ~BassSimpleAudioSample()
        {
            Dispose();
        }

        public override void PlayOneShot()
        {
            ThrowIfDisposed();
            Bass.ChannelSetPosition(_stream, 0);
            Bass.ChannelPlay(_stream);
        }
        public override void SetVolume(float volume)
        {
            Volume = volume;
        }
        public override void Play()
        {
            ThrowIfDisposed();
            Bass.ChannelPlay(_stream);
        }
        public override void Pause()
        {
            ThrowIfDisposed();
            Bass.ChannelPause(_stream);
        }
        public override void Stop()
        {
            ThrowIfDisposed();
            Bass.ChannelStop(_stream);
            Bass.ChannelSetPosition(_stream, 0);
        }
        public override void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            EncodedData = null;
            Bass.ChannelStop(_stream);
            Bass.ChannelSetPosition(_stream, 0);
            if (_stream != -1)
            {
                Bass.StreamFree(_stream);
            }
            if (_decode != -1)
            {
                Bass.StreamFree(_decode);
            }
            if (_dataHandle.IsAllocated)
            {
                _dataHandle.Free();
            }
        }
        /// <summary>Gets the encoded track bytes when the sample was loaded into memory.</summary>
        internal byte[]? EncodedData { get; private set; }

        /// <summary>Gets the level measured for this sample, or <see cref="AudioLevel.Unmeasured"/> when it is not normalized.</summary>
        internal AudioLevel Level => _level;

        /// <inheritdoc />
        public ValueTask<float[]> DecodeMonoAsync(int sampleRate, CancellationToken token = default)
        {
            ThrowIfDisposed();
            var decode = _decode;
            if (decode != 0 && decode != -1)
            {
                return new ValueTask<float[]>(Task.Run(() => BassTrackPcm.FromDecodeChannel(decode, sampleRate, token), token));
            }
            if (_dataHandle.IsAllocated && _dataHandle.Target is byte[] data)
            {
                return new ValueTask<float[]>(Task.Run(() => BassTrackPcm.FromMemory(data, sampleRate, token), token));
            }
            throw new NotSupportedException("The track is not held in memory.");
        }

        /// <inheritdoc />
        public ValueTask<float[]> DecodeInterleavedAsync(int sampleRate, int channels, CancellationToken token = default)
        {
            ThrowIfDisposed();
            if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
            }

            var decode = _decode;
            if (decode != 0 && decode != -1)
            {
                return new ValueTask<float[]>(Task.Run(() => BassTrackPcm.FromDecodeChannel(decode, sampleRate, channels, token), token));
            }
            if (_dataHandle.IsAllocated && _dataHandle.Target is byte[] data)
            {
                return new ValueTask<float[]>(Task.Run(() => BassTrackPcm.FromMemory(data, sampleRate, channels, token), token));
            }
            throw new NotSupportedException("The track is not held in memory.");
        }

        public override ValueTask DisposeAsync()
        {
            Dispose();

            return new ValueTask(Task.CompletedTask);
        }

        /// <summary>Creates a sample that owns an already created playback stream and its decode source.</summary>
        /// <param name="decode">The decode channel the playback stream reads; the sample frees it when disposed.</param>
        /// <param name="stream">The playback channel.</param>
        /// <param name="speedChange">Whether the playback channel was created by the tempo add-on.</param>
        /// <param name="level">The measured level whose gain is applied when setting the volume.</param>
        /// <returns>The sample.</returns>
        /// <exception cref="ArgumentException"><paramref name="stream"/> is zero.</exception>
        internal static BassSimpleAudioSample CreateFromStream(int decode, int stream, bool speedChange, AudioLevel level)
        {
            var sample = new BassSimpleAudioSample(stream, level, default, speedChange)
            {
                CanSeek = true,
            };
            sample.Volume = 1;
            sample._decode = decode == stream ? -1 : decode;

            return sample;
        }

        static BassSimpleAudioSample Create(byte[] data, bool normalize, bool speedChange)
        {
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            var addr = handle.AddrOfPinnedObject();
            try
            {
                var decode = BassHelper.CreateStream(addr, 0, data.LongLength, BassFlags.Decode | BassFlags.Prescan | BassFlags.AsyncFile);
                var stream = 0;
                if (speedChange)
                {
                    stream = BassFx.TempoCreate(decode, BassFlags.Default);
                }
                else
                {
                    stream = BassHelper.CreateStream(addr, 0, data.LongLength, BassFlags.Prescan | BassFlags.AsyncFile);
                }
                Bass.LastError.EnsureSuccessStatusCode();
                Bass.ChannelSetAttribute(stream, ChannelAttribute.Buffer, 0);
                // The scan reads a stream of its own, so the playback channels stay at the start.
                var level = normalize ? BassAudioLevelScanner.Measure(addr, data.LongLength) : AudioLevel.Unmeasured;

                var sample = new BassSimpleAudioSample(stream, level, handle, speedChange)
                {
                    CanSeek = true,
                    EncodedData = data,
                };
                sample.Volume = 1;
                sample._decode = decode;
                return sample;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                if (handle.IsAllocated)
                {
                    handle.Free();
                }
                throw;
            }
        }
        public static BassSimpleAudioSample Create(string path, bool normalize = true, bool speedChange = false)
        {
            var buf = FileSystem.File.Open(path).ReadAllBytes();

            return Create(buf, normalize, speedChange);
        }
        public static async ValueTask<BassSimpleAudioSample> CreateAsync(string path, bool normalize = true, bool speedChange = false)
        {
            var buf = await FileSystem.File.Open(path).ReadAllBytesAsync();

            return Create(buf, normalize, speedChange);
        }
        /// <summary>Creates a sample that streams an online audio file downloaded by <see cref="MajEnv.SharedHttpClient"/>.</summary>
        /// <param name="uri">The absolute HTTP or HTTPS address of the audio file.</param>
        /// <returns>A sample that cannot seek beyond the downloaded data.</returns>
        /// <remarks>Blocks until the response headers and the beginning of the body have arrived; prefer <see cref="CreateFromUriAsync"/>.</remarks>
        /// <exception cref="OperationCanceledException">The request was cancelled by the client.</exception>
        /// <exception cref="System.Net.Http.HttpRequestException">The request failed or returned an error status code.</exception>
        /// <exception cref="System.IO.IOException">The download failed before the format could be identified.</exception>
        /// <exception cref="BassException">BASS could not create the stream.</exception>
        public static BassSimpleAudioSample CreateFromUri(Uri uri)
        {
            return CreateFromUriAsync(uri).AsTask().GetAwaiter().GetResult();
        }
        /// <summary>Creates a sample that streams an online audio file downloaded by <see cref="MajEnv.SharedHttpClient"/>.</summary>
        /// <param name="uri">The absolute HTTP or HTTPS address of the audio file.</param>
        /// <param name="token">Cancels the request and the stream creation; it does not affect the returned sample.</param>
        /// <returns>A sample that cannot seek beyond the downloaded data.</returns>
        /// <remarks>BASS reads the beginning of the body on the thread that resumes the request, so call this off the main thread.</remarks>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled or the request was cancelled by the client.</exception>
        /// <exception cref="System.Net.Http.HttpRequestException">The request failed or returned an error status code.</exception>
        /// <exception cref="System.IO.IOException">The download failed before the format could be identified.</exception>
        /// <exception cref="BassException">BASS could not create the stream.</exception>
        public static async ValueTask<BassSimpleAudioSample> CreateFromUriAsync(Uri uri, CancellationToken token = default)
        {
            var stream = await BassHttpFileSource.CreateStreamAsync(MajEnv.SharedHttpClient, uri, BassFlags.Default, token).ConfigureAwait(false);
            return CreateFromHttpStream(stream);
        }

        /// <summary>Takes ownership of an open HTTP stream and disables seeking for the preview.</summary>
        /// <param name="stream">The buffered BASS stream handle.</param>
        /// <returns>The streaming sample that frees the stream on disposal.</returns>
        /// <exception cref="BassException">BASS could not initialize the sample.</exception>
        internal static BassSimpleAudioSample CreateFromHttpStream(int stream)
        {
            try
            {
                var sample = new BassSimpleAudioSample(stream, AudioLevel.Unmeasured, false)
                {
                    CanSeek = false,
                };
                sample.Volume = 1;

                return sample;
            }
            catch
            {
                Bass.StreamFree(stream);
                throw;
            }
        }
    }
}
#endif
