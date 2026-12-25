using System;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>
    /// Presents a pre-roll track under the same time domain as the original music sample: positions are chart seconds and
    /// the length is the length of the music, so every existing caller keeps its meaning.
    /// </summary>
    /// <remarks>
    /// The wrapped sample starts playing at chart time <c>-preRoll</c>; its own position includes the silence, so this class
    /// subtracts it from every position and adds it to every seek. <see cref="IPcmSource"/> forwards to the borrowed
    /// original sample without touching the played channel.
    /// </remarks>
    internal sealed class PreRollAudioSample : AudioSampleWrap, IPcmSource
    {
        private readonly AudioSampleWrap _source;
        private readonly AudioSampleWrap _playback;
        private readonly IDisposable? _pcmLifetime;
        private readonly double _preRollSeconds;
        private readonly TimeSpan _length;
        private bool _disposed;

        /// <summary>Wraps a played pre-roll track in the time domain of the original music.</summary>
        /// <param name="source">The borrowed original sample, used for its format, length and PCM source.</param>
        /// <param name="playback">The owned sample that plays the virtual WAV; its positions include the pre-roll.</param>
        /// <param name="preRollSeconds">The length of the prepended silence in seconds.</param>
        /// <param name="pcmLifetime">An optional object that owns the PCM reader and must outlive the played stream.</param>
        /// <param name="lengthOverride">The length to report instead of the source's, for a track that was built with a pre-roll.</param>
        /// <exception cref="ArgumentNullException">A sample is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="preRollSeconds"/> is negative.</exception>
        internal PreRollAudioSample(AudioSampleWrap source, AudioSampleWrap playback, double preRollSeconds,
            IDisposable? pcmLifetime = null, TimeSpan? lengthOverride = null)
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }
            if (playback is null)
            {
                throw new ArgumentNullException(nameof(playback));
            }
            else if (preRollSeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(preRollSeconds), preRollSeconds, "The pre-roll must not be negative.");
            }

            _source = source;
            _playback = playback;
            _pcmLifetime = pcmLifetime;
            _preRollSeconds = preRollSeconds;
            _length = lengthOverride ?? source.Length;
        }

        /// <inheritdoc/>
        public override bool IsEmpty => false;

        /// <inheritdoc/>
        public override bool IsPlaying => _playback.IsPlaying;

        /// <inheritdoc/>
        public override float Volume
        {
            get => _playback.Volume;
            set => _playback.Volume = value;
        }

        /// <inheritdoc/>
        public override float Speed
        {
            get => _playback.Speed;
            set => _playback.Speed = value;
        }

        /// <inheritdoc/>
        public override double CurrentSec
        {
            get => _playback.CurrentSec - _preRollSeconds;
            set => _playback.CurrentSec = value + _preRollSeconds;
        }

        /// <inheritdoc/>
        public override TimeSpan Length => _length;

        /// <summary>Gets the length of the prepended silence in seconds.</summary>
        internal double PreRollSeconds => _preRollSeconds;

#if UNITY_ANDROID || GODOT_ANDROID || UNITY_EDITOR || (GODOT && DEBUG)
        /// <summary>Gets the rendered position in chart seconds for BassSimple diagnostics.</summary>
        internal double RenderedSeconds => _playback is BassSimpleAudioSample bass
            ? bass.RenderedSeconds - _preRollSeconds
            : double.NaN;

        /// <summary>Gets the borrowed music reader for timing diagnostics. The answer track has no reader.</summary>
        internal BassPcmReader? MusicReader { get; init; }
#endif

        /// <inheritdoc/>
        public override bool IsLoop
        {
            get => _playback.IsLoop;
            set => _playback.IsLoop = value;
        }

        /// <inheritdoc/>
        public override AudioTrackFormat SourceFormat => _source.SourceFormat;

        /// <inheritdoc/>
        public override bool SupportsSpeedChange => _playback.SupportsSpeedChange;

        /// <inheritdoc/>
        public override bool TryGetHeardPosition(out double seconds)
        {
            if (!_playback.TryGetHeardPosition(out var virtualSeconds))
            {
                seconds = 0;
                return false;
            }
            seconds = virtualSeconds - _preRollSeconds;
            return true;
        }

        /// <inheritdoc/>
        public override void Play() => _playback.Play();

        /// <inheritdoc/>
        public override void Pause() => _playback.Pause();

        /// <inheritdoc/>
        public override void Stop() => _playback.Stop();

        /// <inheritdoc/>
        public override void PlayOneShot() => _playback.PlayOneShot();

        /// <inheritdoc/>
        public override void SetVolume(float volume) => _playback.SetVolume(volume);

        /// <summary>Decodes the original music, not the pre-roll stream, for analysis that needs the waveform.</summary>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The mono samples of the music.</returns>
        public ValueTask<float[]> DecodeMonoAsync(int sampleRate, System.Threading.CancellationToken token = default)
        {
            return ((IPcmSource)_source).DecodeMonoAsync(sampleRate, token);
        }

        /// <summary>Decodes the original music, not the pre-roll stream, for analysis that needs the waveform.</summary>
        /// <param name="sampleRate">The sample rate of the returned samples.</param>
        /// <param name="channels">The channel count of the returned samples.</param>
        /// <param name="token">Cancels the decode between blocks.</param>
        /// <returns>The interleaved samples of the music.</returns>
        public ValueTask<float[]> DecodeInterleavedAsync(int sampleRate, int channels, System.Threading.CancellationToken token = default)
        {
            return ((IPcmSource)_source).DecodeInterleavedAsync(sampleRate, channels, token);
        }

        /// <summary>Releases the played track before releasing the PCM reader that supplies it.</summary>
        public override void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _playback.Dispose();
            _pcmLifetime?.Dispose();
        }

        /// <inheritdoc/>
        public override ValueTask DisposeAsync()
        {
            Dispose();
            return new ValueTask(Task.CompletedTask);
        }
    }
}
