#if UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;
using MajdataPlay.Net;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Plays a sound effect, a music track, a download or an answer track through the MajAudio engine.</summary>
    /// <remarks>
    /// Every member may be called from any thread. The handles release their native objects once, also when a disposal races
    /// with another call, or from their finalizers when the sample is never disposed. Playback calls throw after the disposal.
    /// </remarks>
    internal sealed class OHAudioSample : AudioSampleWrap, IPcmSource
    {
        /// <summary>The length in seconds up to which a sound effect is decoded completely before it plays.</summary>
        private const double MaximumMemorySeconds = 10;

        /// <summary>The distance to the end in seconds, well below one frame of the output, at which the end counts as heard.</summary>
        private const double EndToleranceSeconds = 1e-5;

        /// <summary>The voice of this sample in the engine.</summary>
        private readonly OHAudioChannel _channel;

        /// <summary>The track that the channel plays, or null when the sample cannot be decoded.</summary>
        private readonly OHAudioTrack? _track;

        /// <summary>The download that the channel plays, or null when it plays something else.</summary>
        private readonly OHAudioDownload? _download;

        /// <summary>The level measured when the track was loaded; the volume setter resolves its gain.</summary>
        private readonly AudioLevel _level;

        /// <summary>Takes ownership of a channel and of what it plays, and sets its volume to 1.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="track">The track that the channel plays, when the sample may be decoded.</param>
        /// <param name="download">The download that the channel plays; such a sample cannot seek.</param>
        /// <param name="level">The measured level whose gain is applied when setting the volume.</param>
        private OHAudioSample(OHAudioChannel channel, OHAudioTrack? track, OHAudioDownload? download, AudioLevel level)
        {
            _channel = channel;
            _track = track;
            _download = download;
            _level = level;
            Length = TimeSpan.FromSeconds(channel.Length);
            CanSeek = download is null;
            Volume = 1;
        }

        /// <inheritdoc/>
        public override bool IsEmpty => false;

        /// <inheritdoc/>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override bool IsPlaying
        {
            get
            {
                ThrowIfDisposed();
                return _channel.IsPlaying;
            }
        }

        /// <summary>Gets the gain applied to the track, or sets the volume from 0 to 2 relative to the gain of its level.</summary>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override float Volume
        {
            get
            {
                ThrowIfDisposed();
                return _channel.Volume;
            }
            set
            {
                ThrowIfDisposed();
                _channel.Volume = Math.Clamp(value, 0f, 2f) * _level.Gain(MajEnv.UserSettings.Volume.LoudnessNormalization);
            }
        }

        /// <summary>Gets or sets the playback speed, which stays 1 when the sample was not loaded for speed changes.</summary>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override float Speed
        {
            get
            {
                ThrowIfDisposed();
                return _channel.Speed;
            }
            set
            {
                ThrowIfDisposed();
                if (HasTempo)
                {
                    _channel.Speed = value;
                }
            }
        }

        /// <summary>Gets or sets the position in seconds.</summary>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        /// <exception cref="NotSupportedException">The position of a download is read.</exception>
        public override double CurrentSec
        {
            get
            {
                ThrowIfDisposed();
                ThrowIfCanSeekNotSupported();
                return _channel.Position;
            }
            set
            {
                ThrowIfDisposed();
                _channel.Position = value;
            }
        }

        /// <summary>Gets the length, or zero for a download that does not tell it. It stays readable after the disposal.</summary>
        public override TimeSpan Length { get; }

        /// <inheritdoc/>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override bool IsLoop
        {
            get
            {
                ThrowIfDisposed();
                return _channel.IsLoop;
            }
            set
            {
                ThrowIfDisposed();
                _channel.IsLoop = value;
            }
        }

        /// <inheritdoc/>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override AudioTrackFormat SourceFormat
        {
            get
            {
                ThrowIfDisposed();
                return _track?.Format ?? default;
            }
        }

        /// <inheritdoc/>
        public override bool SupportsSpeedChange => HasTempo;

        /// <summary>Gets whether the channel was created for speed changes.</summary>
        private bool HasTempo { get; init; }

        /// <summary>Loads a file.</summary>
        /// <param name="engine">The engine that plays the sample.</param>
        /// <param name="path">The location of the audio file.</param>
        /// <param name="normalize">Whether to measure the level of the track.</param>
        /// <param name="speedChange">Whether the speed can be changed.</param>
        /// <returns>The stopped sample.</returns>
        /// <exception cref="IOException">The file cannot be read.</exception>
        /// <exception cref="OHAudioException">The file is no supported audio file.</exception>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal static OHAudioSample Create(OHAudioEngine engine, string path, bool normalize, bool speedChange)
        {
            var data = FileSystem.File.Open(path).ReadAllBytes();
            return Create(engine, data, normalize, speedChange);
        }

        /// <summary>Loads a file whose bytes are read asynchronously.</summary>
        /// <param name="engine">The engine that plays the sample.</param>
        /// <param name="path">The location of the audio file.</param>
        /// <param name="normalize">Whether to measure the level of the track.</param>
        /// <param name="speedChange">Whether the speed can be changed.</param>
        /// <returns>The stopped sample.</returns>
        /// <remarks>Opening and measuring the track continues on the thread that finishes the read, so call this off the main thread.</remarks>
        /// <exception cref="IOException">The file cannot be read.</exception>
        /// <exception cref="OHAudioException">The file is no supported audio file.</exception>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal static async ValueTask<OHAudioSample> CreateAsync(OHAudioEngine engine, string path, bool normalize, bool speedChange)
        {
            var data = await FileSystem.File.Open(path).ReadAllBytesAsync();
            return Create(engine, data, normalize, speedChange);
        }

        /// <summary>Loads an encoded file from memory.</summary>
        /// <param name="engine">The engine that plays the sample.</param>
        /// <param name="data">The encoded file, which the sample does not keep.</param>
        /// <param name="normalize">Whether to measure the level of the track.</param>
        /// <param name="speedChange">Whether the speed can be changed.</param>
        /// <returns>The stopped sample.</returns>
        /// <remarks>
        /// Only music is measured or changes its speed, so everything else is a sound effect. Short sound effects are decoded
        /// here, so that they start without any delay.
        /// </remarks>
        /// <exception cref="OHAudioException">The data is no supported audio file.</exception>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal static OHAudioSample Create(OHAudioEngine engine, ReadOnlySpan<byte> data, bool normalize, bool speedChange)
        {
            var track = OHAudioTrack.Open(data);
            try
            {
                var isMusic = normalize || speedChange;
                var isMemory = !isMusic && track.DurationSeconds < MaximumMemorySeconds;
                var mode = isMemory ? OHAudioChannelMode.Memory : OHAudioChannelMode.Stream;
                MajDebug.LogDebug(OHAudioLog.Tag, $"{OHAudioLog.Prefix}{mode} channel: {track.Container}, {track.Codec}, {track.Format}, "
                    + $"{track.DurationSeconds:F3} s");
                var level = normalize ? OHAudioLevelScanner.Measure(track) : AudioLevel.Unmeasured;
                var channel = OHAudioChannel.Create(engine, track, new OHAudioChannelConfig
                {
                    Mode = mode,
                    EnableSpeed = speedChange ? 1 : 0,
                });
                return new OHAudioSample(channel, track, null, level)
                {
                    HasTempo = speedChange,
                };
            }
            catch
            {
                track.Dispose();
                throw;
            }
        }

        /// <summary>Creates a sample that plays a response body while it is being downloaded. Blocks until its format is known.</summary>
        /// <param name="engine">The engine that plays the sample.</param>
        /// <param name="response">The successful response; owned by the sample, also when this method fails.</param>
        /// <param name="content">The body of <paramref name="response"/>.</param>
        /// <param name="displayUri">The address without its query, for log messages.</param>
        /// <param name="token">Cancels the creation; it does not affect the returned sample.</param>
        /// <returns>The stopped sample, which cannot seek.</returns>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        /// <exception cref="IOException">The download failed before the format was known.</exception>
        /// <exception cref="OHAudioException">The body is no supported audio file.</exception>
        internal static OHAudioSample CreateFromDownload(OHAudioEngine engine, DownloadResponse response, Stream content,
            string displayUri, CancellationToken token)
        {
            var download = OHAudioDownload.Start(response, content, displayUri);
            try
            {
                return new OHAudioSample(download.CreateChannel(engine, token), null, download, AudioLevel.Unmeasured);
            }
            catch
            {
                download.Dispose();
                throw;
            }
        }

        /// <summary>Creates the sample that plays the answers of a chart at their exact frames.</summary>
        /// <param name="engine">The engine that plays the sample.</param>
        /// <param name="content">The answer sounds and onsets, in the engine's output format.</param>
        /// <param name="preRollFrames">The silent frames before the track.</param>
        /// <returns>The stopped sample, whose positions include the pre-roll.</returns>
        /// <exception cref="OHAudioException">The channel cannot be created.</exception>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal static OHAudioSample CreateAnswerTrack(OHAudioEngine engine, AnswerTrackContent content, long preRollFrames)
        {
            return new OHAudioSample(OHAudioChannel.CreateAnswerTrack(engine, content, preRollFrames), null, null, AudioLevel.Unmeasured);
        }

        /// <summary>Creates a second, independent voice of this track that starts with silence.</summary>
        /// <param name="engine">The engine that plays the sample.</param>
        /// <param name="preRollSeconds">The length of the silence in seconds.</param>
        /// <returns>The stopped sample, whose positions include the silence, or null when this sample plays no track.</returns>
        /// <exception cref="OHAudioException">The channel cannot be created.</exception>
        /// <exception cref="ObjectDisposedException">The engine or this sample has been released.</exception>
        internal OHAudioSample? CreatePreRollPlayback(OHAudioEngine engine, double preRollSeconds)
        {
            if (_track is null)
            {
                return null;
            }
            var channel = OHAudioChannel.Create(engine, _track, new OHAudioChannelConfig
            {
                Mode = OHAudioChannelMode.Stream,
                EnableSpeed = HasTempo ? 1 : 0,
                PreRollSeconds = preRollSeconds,
            });
            return new OHAudioSample(channel, null, null, _level)
            {
                HasTempo = HasTempo,
            };
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The position already accounts for the output latency, also while the sample is paused. It is unknown once the end has
        /// been heard, because a position that stands still there would slow down a clock that follows it.
        /// </remarks>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override bool TryGetHeardPosition(out double seconds)
        {
            ThrowIfDisposed();
            if (!_channel.TryGetHeardPosition(out seconds))
            {
                return false;
            }
            var isLengthKnown = Length > TimeSpan.Zero;
            var isAtEnd = isLengthKnown && seconds >= Length.TotalSeconds - EndToleranceSeconds;
            return !isAtEnd || _channel.IsPlaying;
        }

        /// <summary>Continues from the current position, or from the beginning when the end was reached.</summary>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override void Play()
        {
            ThrowIfDisposed();
            _channel.Play(isRestart: false);
        }

        /// <summary>Plays from the beginning, also when the sample is already playing.</summary>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override void PlayOneShot()
        {
            ThrowIfDisposed();
            _channel.Play(isRestart: true);
        }

        /// <inheritdoc/>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override void Pause()
        {
            ThrowIfDisposed();
            _channel.Pause();
        }

        /// <summary>Pauses and returns to the beginning. A download, which cannot return, keeps its position.</summary>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override void Stop()
        {
            ThrowIfDisposed();
            _channel.Stop();
        }

        /// <inheritdoc/>
        /// <exception cref="ObjectDisposedException">The sample has been disposed.</exception>
        public override void SetVolume(float volume)
        {
            Volume = volume;
        }

        /// <inheritdoc/>
        public ValueTask<float[]> DecodeMonoAsync(int sampleRate, CancellationToken token = default)
        {
            return DecodeInterleavedAsync(sampleRate, 1, token);
        }

        /// <inheritdoc/>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="channels"/> is not positive.</exception>
        public ValueTask<float[]> DecodeInterleavedAsync(int sampleRate, int channels, CancellationToken token = default)
        {
            ThrowIfDisposed();
            if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
            }
            var track = _track ?? throw new NotSupportedException("The track is not held in memory.");
            return new ValueTask<float[]>(Task.Run(() => track.Decode(sampleRate, channels, token), token));
        }

        /// <summary>Stops playback and releases the sample. Repeated calls, from any thread, have no effect.</summary>
        public override void Dispose()
        {
            _isDisposed = true;
            _download?.Dispose();
            _channel.Dispose();
            _track?.Dispose();
        }

        /// <inheritdoc/>
        public override ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }
    }
}
#endif
