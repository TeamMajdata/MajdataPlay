#if !UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.IO.Storage;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
using ManagedBass;
using ManagedBass.Aac;
using ManagedBass.Fx;
using ManagedBass.Mix;
using ManagedBass.Opus;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
#nullable enable
namespace MajdataPlay.IO
{
    public class BassAudioSample : AudioSampleWrap, IPcmSource
    {
        public override bool IsLoop
        {
            get
            {
                ThrowIfDisposed();
                return Bass.ChannelHasFlag(_decode, BassFlags.Loop);
            }
            set
            {
                ThrowIfDisposed();
                if (value)
                {
                    if (!Bass.ChannelHasFlag(_decode, BassFlags.Loop))
                    {
                        Bass.ChannelAddFlag(_decode, BassFlags.Loop);
                    }
                }
                else
                {
                    if (Bass.ChannelHasFlag(_decode, BassFlags.Loop))
                    {
                        Bass.ChannelRemoveFlag(_decode, BassFlags.Loop);
                    }
                }
            }
        }
        public override bool IsEmpty
        {
            get
            {
                return false;
            }
        }
        public override double CurrentSec
        {
            get
            {
                ThrowIfDisposed();
                ThrowIfCanSeekNotSupported();

                return Bass.ChannelBytes2Seconds(_decode, Bass.ChannelGetPosition(_decode));
            }
            set
            {
                ThrowIfDisposed();

                Bass.ChannelSetPosition(_decode, Bass.ChannelSeconds2Bytes(_decode, value));
            }
        }
        public override float Volume
        {
            get
            {
                ThrowIfDisposed();

                return (float)Bass.ChannelGetAttribute(_decode, ChannelAttribute.Volume);
            }
            set
            {
                ThrowIfDisposed();

                var volume = value.Clamp(0, 2) * _level.Gain(MajEnv.UserSettings.Volume.LoudnessNormalization) * AudioManager.BassSourceGain;
                Bass.ChannelSetAttribute(_decode, ChannelAttribute.Volume, volume);
            }
        }
        public override float Speed 
        {
            
            get
            {
                ThrowIfDisposed();
                if (_isSpeedChangeSupported)
                {
                    return (float)Bass.ChannelGetAttribute(_decode, ChannelAttribute.Tempo) / 100f + 1f;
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
                    Bass.ChannelSetAttribute(_decode, ChannelAttribute.Tempo, (value - 1) * 100f);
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
                var state = Bass.ChannelIsActive(_decode);
                return state == PlaybackState.Playing && !BassMix.ChannelHasFlag(_decode, BassFlags.MixerChanPause);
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
                if (!Bass.ChannelGetInfo(_decode, out var info))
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
            if (_decode == 0 || _decode == -1)
            {
                return false;
            }

            try
            {
                var position = BassMix.ChannelGetPosition(_decode, PositionFlags.Bytes);
                var latency = AudioManager.GetOutputLatencySeconds();
                if (position < 0)
                {
                    // Some BASS configurations cannot report a mixer-source position. The channel position still
                    // advances with playback, so use it and remove the measured output latency instead of falling
                    // back to the wall clock.
                    position = Bass.ChannelGetPosition(_decode, PositionFlags.Bytes);
                    if (position < 0)
                    {
                        return false;
                    }

                    if (latency > 0)
                    {
                        position -= Bass.ChannelSeconds2Bytes(_decode, latency);
                    }
                }
                else if (latency > 0)
                {
                    if (_resampler != 0 && _resampler != -1 && Bass.ChannelGetInfo(_resampler, out var info))
                    {
                        var delayBytes = (int)Math.Min(int.MaxValue, latency * info.Frequency * info.Channels * sizeof(float));
                        var delayed = BassMix.ChannelGetPosition(_decode, PositionFlags.Bytes, delayBytes);
                        if (delayed >= 0)
                        {
                            position = delayed;
                        }
                        else
                        {
                            position -= Bass.ChannelSeconds2Bytes(_decode, latency);
                        }
                    }
                    else
                    {
                        position -= Bass.ChannelSeconds2Bytes(_decode, latency);
                    }
                }

                if (position < 0)
                {
                    position = 0;
                }

                seconds = Bass.ChannelBytes2Seconds(_decode, position);
                return true;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return false;
            }
        }

        private int _decode = -1;
        private double _length = 0;
        private int _resampler = -1;
        /// <summary>The level measured when the track was decoded; the volume setter resolves its gain.</summary>
        private readonly AudioLevel _level;
        private bool _isSpeedChangeSupported = false;
        readonly GCHandle _dataHandle;

        /// <summary>Creates a sample that plays a decode channel and may own the pinned bytes it reads.</summary>
        /// <param name="decode">The decode channel; the sample frees it when it is disposed.</param>
        /// <param name="globalMixer">The mixer the sample is played through.</param>
        /// <param name="level">The measured level whose gain is applied when setting the volume.</param>
        /// <param name="dataHandle">The pin of the encoded bytes the channel reads; the sample frees it when it is disposed.</param>
        /// <param name="speedChange">Whether the channel was created by the tempo add-on.</param>
        /// <exception cref="ArgumentException"><paramref name="decode"/> or <paramref name="globalMixer"/> is zero.</exception>
        BassAudioSample(int decode, int globalMixer, AudioLevel level, GCHandle dataHandle, bool speedChange = false)
        {
            if(decode is 0 || globalMixer is 0)
            {
                throw new ArgumentException(nameof(decode));
            }
            

            _decode = decode;
            _level = level;
            _isSpeedChangeSupported = speedChange;
            _dataHandle = dataHandle;
            _length = Bass.ChannelBytes2Seconds(_decode, Bass.ChannelGetLength(_decode));

            Bass.ChannelSetPosition(_decode, 0, PositionFlags.Decode | PositionFlags.Bytes);
            var reqfreq = (int)Bass.ChannelGetAttribute(globalMixer, ChannelAttribute.Frequency);
            _resampler = BassMix.CreateMixerStream(reqfreq, 2, BassFlags.MixerChanPause | BassFlags.MixerPositionEx | BassFlags.Decode | BassFlags.Float);
            Bass.ChannelSetAttribute(_resampler, ChannelAttribute.Buffer, 0);
            BassMix.MixerAddChannel(_resampler, _decode, BassFlags.Default);
            BassMix.ChannelAddFlag(_decode, BassFlags.MixerChanPause);
            Bass.ChannelStop(_decode);
            MajDebug.LogInfo(Bass.LastError);
            MajDebug.LogInfo($"Add Channel to Mixer: {BassMix.MixerAddChannel(globalMixer, _resampler, BassFlags.MixerChanMatrix)}");
            BassMix.ChannelSetMatrix(_resampler, BassStereoBus.GetSourceMatrix(MajEnv.SystemSettings.Audio.ForceMono));
        }
        /// <summary>Creates a sample that plays a decode channel created elsewhere.</summary>
        /// <param name="decode">The decode channel; the sample frees it when it is disposed.</param>
        /// <param name="globalMixer">The mixer the sample is played through.</param>
        /// <param name="level">The measured level whose gain is applied when setting the volume.</param>
        /// <param name="speedChange">Whether the channel was created by the tempo add-on.</param>
        /// <exception cref="ArgumentException"><paramref name="decode"/> or <paramref name="globalMixer"/> is zero.</exception>
        public BassAudioSample(int decode, int globalMixer, AudioLevel level, bool speedChange = false) : this(decode, globalMixer, level, default, speedChange)
        {

        }
        ~BassAudioSample()
        {
            Dispose();
        }

        public override void PlayOneShot()
        {
            ThrowIfDisposed();
            BassMix.ChannelSetPosition(_decode, 0);
            //Bass.ChannelPlay(_decode);
            BassMix.ChannelRemoveFlag(_decode, BassFlags.MixerChanPause);
        }
        public override void SetVolume(float volume)
        {
            Volume = volume;
        }
        public override void Play()
        {
            ThrowIfDisposed();
            BassMix.ChannelRemoveFlag(_decode, BassFlags.MixerChanPause);
            //Bass.ChannelPlay(_decode);
        }
        public override void Pause()
        {
            ThrowIfDisposed();
            BassMix.ChannelAddFlag(_decode, BassFlags.MixerChanPause);
            //Bass.ChannelPause(_decode);
        }
        public override void Stop()
        {
            ThrowIfDisposed();
            BassMix.ChannelAddFlag(_decode, BassFlags.MixerChanPause);
            Bass.ChannelSetPosition(_decode, 0);
            //Bass.ChannelStop(_decode);
        }
        public override void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            EncodedData = null;

            BassMix.ChannelAddFlag(_decode, BassFlags.MixerChanPause);
            if (_resampler != -1)
            {
                BassMix.MixerRemoveChannel(_resampler);
                Bass.ChannelStop(_resampler);
                Bass.StreamFree(_resampler);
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
        /// <remarks>
        /// This backend's decode channel is a source of the playback mixer, so it is never rewound:
        /// the encoded track that the sample already holds is decoded into a throwaway stream instead.
        /// </remarks>
        public ValueTask<float[]> DecodeMonoAsync(int sampleRate, CancellationToken token = default)
        {
            ThrowIfDisposed();
            if (_dataHandle.IsAllocated && _dataHandle.Target is byte[] data)
            {
                // The pin belongs to this sample, so it stays valid while the decode stream reads it.
                var addr = _dataHandle.AddrOfPinnedObject();
                var length = data.LongLength;
                return new ValueTask<float[]>(
                    Task.Run(() => BassTrackPcm.FromPinned(addr, length, sampleRate, token), token));
            }
            throw new NotSupportedException("The track is not held in memory.");
        }

        /// <inheritdoc />
        /// <remarks>
        /// This backend's decode channel is a source of the playback mixer, so it is never rewound:
        /// the encoded track that the sample already holds is decoded into a throwaway stream instead.
        /// </remarks>
        public ValueTask<float[]> DecodeInterleavedAsync(int sampleRate, int channels, CancellationToken token = default)
        {
            ThrowIfDisposed();
            if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
            }

            if (_dataHandle.IsAllocated && _dataHandle.Target is byte[] data)
            {
                // The pin belongs to this sample, so it stays valid while the decode stream reads it.
                var addr = _dataHandle.AddrOfPinnedObject();
                var length = data.LongLength;
                return new ValueTask<float[]>(
                    Task.Run(() => BassTrackPcm.FromPinned(addr, length, sampleRate, channels, token), token));
            }
            throw new NotSupportedException("The track is not held in memory.");
        }

        public override ValueTask DisposeAsync()
        {
            Dispose();

            return new ValueTask(Task.CompletedTask);
        }
        /// <summary>Creates a sample that owns an already created decode channel.</summary>
        /// <param name="decode">The decode channel; the sample frees it when it is disposed.</param>
        /// <param name="globalMixer">The mixer the sample is played through.</param>
        /// <param name="speedChange">Whether the channel was created by the tempo add-on.</param>
        /// <param name="level">The measured level whose gain is applied when setting the volume.</param>
        /// <returns>The sample.</returns>
        /// <exception cref="ArgumentException"><paramref name="decode"/> or <paramref name="globalMixer"/> is zero.</exception>
        internal static BassAudioSample CreateFromStream(int decode, int globalMixer, bool speedChange, AudioLevel level)
        {
            var sample = new BassAudioSample(decode, globalMixer, level, default, speedChange)
            {
                CanSeek = true,
            };
            sample.Volume = 1;

            return sample;
        }
        static BassAudioSample Create(byte[] data, int globalMixer, bool normalize, bool speedChange)
        {
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            var addr = handle.AddrOfPinnedObject();
            try
            {
                var decode = BassHelper.CreateStream(addr, 0, data.LongLength, BassFlags.Decode | BassFlags.Prescan | BassFlags.AsyncFile);
                if (speedChange)
                {
                    //this will cause the music sometimes no sound, if press play after immedantly enter the songlist.
                    decode = BassFx.TempoCreate(decode, BassFlags.Decode | BassFlags.Prescan | BassFlags.AsyncFile);
                    Bass.LastError.EnsureSuccessStatusCode();
                }
                Bass.ChannelSetAttribute(decode, ChannelAttribute.Buffer, 0);

                // The scan reads a stream of its own, so the playback channels stay at the start.
                var level = normalize ? BassAudioLevelScanner.Measure(addr, data.LongLength) : AudioLevel.Unmeasured;

                // The sample owns the pin from here on: BASS keeps reading the buffer it points at, and
                // Dispose frees it. Without this the pin would leak, and DecodeMonoAsync would have no
                // bytes to decode.
                var sample = new BassAudioSample(decode, globalMixer, level, handle, speedChange)
                {
                    CanSeek = true,
                    EncodedData = data,
                };
                sample.Volume = 1;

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
        public static BassAudioSample Create(string path, int globalMixer, bool normalize = true, bool speedChange = false)
        {
            var buf = FileSystem.File.Open(path).ReadAllBytes();

            return Create(buf, globalMixer, normalize, speedChange);
        }
        public static async ValueTask<BassAudioSample> CreateAsync(string path, int globalMixer, bool normalize = true, bool speedChange = false)
        {
            var buf = await FileSystem.File.Open(path).ReadAllBytesAsync();

            return Create(buf, globalMixer, normalize, speedChange);
        }
        /// <summary>Creates a sample that streams an online audio file downloaded by <see cref="MajEnv.SharedHttpClient"/>.</summary>
        /// <param name="uri">The absolute HTTP or HTTPS address of the audio file.</param>
        /// <param name="globalMixer">The BASS mixer the sample is played through.</param>
        /// <returns>A sample that cannot seek beyond the downloaded data.</returns>
        /// <remarks>Blocks until the response headers and the beginning of the body have arrived; prefer <see cref="CreateFromUriAsync"/>.</remarks>
        /// <exception cref="OperationCanceledException">The request was cancelled by the client.</exception>
        /// <exception cref="System.Net.Http.HttpRequestException">The request failed or returned an error status code.</exception>
        /// <exception cref="System.IO.IOException">The download failed before the format could be identified.</exception>
        /// <exception cref="BassException">BASS could not create the stream.</exception>
        public static BassAudioSample CreateFromUri(Uri uri, int globalMixer)
        {
            return CreateFromUriAsync(uri, globalMixer).AsTask().GetAwaiter().GetResult();
        }
        /// <summary>Creates a sample that streams an online audio file downloaded by <see cref="MajEnv.SharedHttpClient"/>.</summary>
        /// <param name="uri">The absolute HTTP or HTTPS address of the audio file.</param>
        /// <param name="globalMixer">The BASS mixer the sample is played through.</param>
        /// <param name="token">Cancels the request and the stream creation; it does not affect the returned sample.</param>
        /// <returns>A sample that cannot seek beyond the downloaded data.</returns>
        /// <remarks>BASS reads the beginning of the body on the thread that resumes the request, so call this off the main thread.</remarks>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled or the request was cancelled by the client.</exception>
        /// <exception cref="System.Net.Http.HttpRequestException">The request failed or returned an error status code.</exception>
        /// <exception cref="System.IO.IOException">The download failed before the format could be identified.</exception>
        /// <exception cref="BassException">BASS could not create the stream.</exception>
        public static async ValueTask<BassAudioSample> CreateFromUriAsync(Uri uri, int globalMixer, CancellationToken token = default)
        {
            var decode = await BassHttpFileSource.CreateStreamAsync(MajEnv.SharedHttpClient, uri, BassFlags.Decode, token).ConfigureAwait(false);
            return CreateFromHttpStream(decode, globalMixer);
        }

        /// <summary>Takes ownership of an open HTTP stream and disables seeking for the preview.</summary>
        /// <param name="decode">The buffered BASS stream handle.</param>
        /// <param name="globalMixer">The mixer that receives the decoded preview.</param>
        /// <returns>The streaming sample that frees the stream on disposal.</returns>
        /// <exception cref="BassException">BASS could not initialize the sample.</exception>
        internal static BassAudioSample CreateFromHttpStream(int decode, int globalMixer)
        {
            try
            {
                var sample = new BassAudioSample(decode, globalMixer, AudioLevel.Unmeasured, false)
                {
                    CanSeek = false
                };
                sample.Volume = 1;

                return sample;
            }
            catch
            {
                Bass.StreamFree(decode);
                throw;
            }
        }
    }
}
#endif
