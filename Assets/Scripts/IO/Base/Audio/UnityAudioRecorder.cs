#nullable enable
using MajdataPlay.Diagnostics;
using System;
using System.Diagnostics;
using UnityEngine;

namespace MajdataPlay.IO
{
    /// <summary>Captures the final mix of Unity's audio engine, for platforms that do not play through BASS.</summary>
    /// <remarks>
    /// A <see cref="UnityAudioTap"/> beside the <see cref="AudioListener"/> delivers the mix on Unity's audio thread, which copies it
    /// under a short lock. Unity applies the global playback volume to every source before the mix, so <see cref="Read"/>
    /// divides by it to keep recordings independent of that volume. The tap exists as long as the recorder but only runs while
    /// recording. Create, start, stop and dispose the recorder on the Unity main thread.
    /// </remarks>
    internal sealed class UnityAudioRecorder : IAudioRecorder
    {
        /// <summary>Limits recorded channels to the front stereo pair.</summary>
        private const int MaximumRecordedChannels = 2;
        /// <summary>Sets the smallest lateness, in seconds, that counts as an output gap.</summary>
        /// <remarks>Unity mixes several blocks in a burst, so a block may be later than its position without any loss.</remarks>
        private const double MinimumGapSeconds = 0.05;
        /// <summary>Sets how many times the length of Unity's output queue a block may be late before it counts as a gap.</summary>
        private const int GapThresholdQueues = 2;

        /// <summary>Synchronizes the audio thread with Start, Stop, Read and Dispose.</summary>
        private readonly object _gate = new object();
        /// <summary>Stores captured frames until the consumer reads them.</summary>
        private readonly AudioSampleRingBuffer _buffer;
        /// <summary>Delivers the mix, or null when a test appends blocks itself.</summary>
        private readonly UnityAudioTap? _tap;
        /// <summary>Stores how long a mixed block waits in Unity's output queue, in seconds.</summary>
        private readonly double _outputLatencySeconds;
        /// <summary>Stores the lateness, in seconds, from which missing time is filled with silence.</summary>
        private readonly double _gapThresholdSeconds;
        /// <summary>Stores the factor that undoes the global playback volume.</summary>
        private float _gain = 1f;
        /// <summary>Stores the <see cref="Stopwatch"/> timestamp of the latest <see cref="Start"/>.</summary>
        private long _startTimestamp;
        /// <summary>Indicates whether a block has been captured since the latest <see cref="Start"/>.</summary>
        private bool _hasFirstBlock;
        /// <summary>Stores the time from <see cref="Start"/> until the first block was mixed, in seconds.</summary>
        private double _firstBlockSeconds;
        /// <summary>Counts the frames, including inserted silence, since the first block.</summary>
        private long _timelineFrames;
        /// <summary>Counts the silent frames inserted for output gaps.</summary>
        private long _insertedSilenceFrames;
        /// <summary>Counts the blocks that had fewer channels than the recording.</summary>
        private int _rejectedBlocks;
        /// <summary>Indicates whether blocks are stored.</summary>
        private bool _isRecording;
        /// <summary>Indicates whether the recorder has been released.</summary>
        private bool _isDisposed;

        /// <summary>Creates a stopped recorder.</summary>
        /// <param name="sampleRate">The sample rate of the mix in hertz.</param>
        /// <param name="sourceChannels">The channel count of the mix; at most two are recorded.</param>
        /// <param name="bufferSeconds">The number of seconds buffered for a slow consumer.</param>
        /// <param name="outputLatencySeconds">How long a mixed block waits before the device plays it, in seconds.</param>
        /// <param name="tap">The source of the mix, which this recorder owns, or null.</param>
        /// <exception cref="ArgumentOutOfRangeException">A count is less than one or the latency is negative.</exception>
        internal UnityAudioRecorder(int sampleRate, int sourceChannels, int bufferSeconds, double outputLatencySeconds, UnityAudioTap? tap)
        {
            if (sampleRate < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate));
            }
            if (bufferSeconds < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(bufferSeconds));
            }
            if (!(outputLatencySeconds >= 0))
            {
                throw new ArgumentOutOfRangeException(nameof(outputLatencySeconds));
            }
            SampleRate = sampleRate;
            Channels = Math.Min(sourceChannels, MaximumRecordedChannels);
            _buffer = new AudioSampleRingBuffer(Channels, checked(sampleRate * bufferSeconds));
            _outputLatencySeconds = outputLatencySeconds;
            _gapThresholdSeconds = Math.Max(MinimumGapSeconds, outputLatencySeconds * GapThresholdQueues);
            _tap = tap;
        }

        /// <summary>Attaches a new recorder to the mix of a listener.</summary>
        /// <param name="listener">The scene's active listener, which must live as long as the recorder records.</param>
        /// <param name="bufferSeconds">The number of seconds buffered for a slow consumer, at least one.</param>
        /// <returns>A stopped recorder at Unity's output sample rate.</returns>
        /// <exception cref="ArgumentNullException">The listener is missing or destroyed.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="bufferSeconds"/> is less than one.</exception>
        /// <exception cref="InvalidOperationException">Unity audio is disabled.</exception>
        internal static UnityAudioRecorder Create(AudioListener? listener, int bufferSeconds)
        {
            if (listener == null)
            {
                throw new ArgumentNullException(nameof(listener));
            }
            var sampleRate = AudioSettings.outputSampleRate;
            AudioSettings.GetDSPBufferSize(out var blockFrames, out var blockCount);
            if (sampleRate < 1 || blockFrames < 1)
            {
                throw new InvalidOperationException("Unity audio is disabled.");
            }
            // A block is mixed as soon as the queue has room for it, so the other blocks of the queue play first.
            var latency = Math.Max(0, blockCount - 1) * blockFrames / (double)sampleRate;
            var channels = AudioSettings.speakerMode == AudioSpeakerMode.Mono ? 1 : MaximumRecordedChannels;
            var tap = listener.gameObject.AddComponent<UnityAudioTap>();
            tap.enabled = false;
            try
            {
                var recorder = new UnityAudioRecorder(sampleRate, channels, bufferSeconds, latency, tap);
                tap.SetRecorder(recorder);
                MajDebug.LogInfo(nameof(UnityAudioRecorder), $"Attached to the listener: {sampleRate} Hz, {channels} channels, "
                    + $"{blockCount} blocks of {blockFrames} frames");
                return recorder;
            }
            catch
            {
                UnityEngine.Object.Destroy(tap);
                throw;
            }
        }

        /// <inheritdoc/>
        public int SampleRate { get; }
        /// <inheritdoc/>
        public int Channels { get; }
        /// <inheritdoc/>
        public bool IsRecording
        {
            get
            {
                lock (_gate)
                {
                    return _isRecording;
                }
            }
        }
        /// <inheritdoc/>
        public long DroppedFrames
        {
            get
            {
                lock (_gate)
                {
                    return _buffer.DroppedFrames;
                }
            }
        }
        /// <inheritdoc/>
        /// <remarks>Covers Unity's own output queue. Unity does not report the latency of the system behind it.</remarks>
        public TimeSpan PlaybackDelay
        {
            get
            {
                lock (_gate)
                {
                    var seconds = _hasFirstBlock ? _firstBlockSeconds + _outputLatencySeconds : 0;
                    return TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));
                }
            }
        }

        /// <inheritdoc/>
        /// <exception cref="InvalidOperationException">The listener has been destroyed.</exception>
        public void Start()
        {
            lock (_gate)
            {
                EnsureIsOpen();
                if (_isRecording)
                {
                    return;
                }
                if (_tap is not null && _tap == null)
                {
                    throw new InvalidOperationException("The audio listener has been destroyed.");
                }
                var volume = Math.Clamp(MajEnv.UserSettings.Volume.Global, 0f, 1f);
                // A muted mix holds no signal to restore.
                _gain = volume > 0f ? 1f / volume : 1f;
                _buffer.Clear();
                _hasFirstBlock = false;
                _firstBlockSeconds = 0;
                _timelineFrames = 0;
                _insertedSilenceFrames = 0;
                _rejectedBlocks = 0;
                _startTimestamp = Stopwatch.GetTimestamp();
                _isRecording = true;
            }
            // Outside the lock, because Unity may wait for the audio thread to change its filters.
            SetTapEnabled(true);
        }

        /// <inheritdoc/>
        public void Stop()
        {
            long droppedFrames;
            long insertedSilenceFrames;
            long timelineFrames;
            int rejectedBlocks;
            lock (_gate)
            {
                EnsureIsOpen();
                if (!_isRecording)
                {
                    return;
                }
                _isRecording = false;
                droppedFrames = _buffer.DroppedFrames;
                insertedSilenceFrames = _insertedSilenceFrames;
                timelineFrames = _timelineFrames;
                rejectedBlocks = _rejectedBlocks;
            }
            SetTapEnabled(false);
            if (droppedFrames > 0 || insertedSilenceFrames > 0 || rejectedBlocks > 0)
            {
                MajDebug.LogWarning(nameof(UnityAudioRecorder), $"Incomplete audio: dropped {droppedFrames} frames, filled output gaps "
                    + $"with {insertedSilenceFrames} silent frames, rejected {rejectedBlocks} blocks with too few channels");
            }
            MajDebug.LogInfo(nameof(UnityAudioRecorder), $"Captured {timelineFrames} frames; the first one was played "
                + $"{PlaybackDelay.TotalMilliseconds:F1} ms after Start");
        }

        /// <inheritdoc/>
        public int Read(Span<float> destination)
        {
            int count;
            float gain;
            lock (_gate)
            {
                EnsureIsOpen();
                count = _buffer.Read(destination);
                gain = _gain;
            }
            if (gain != 1f)
            {
                for (var i = 0; i < count; i++)
                {
                    destination[i] *= gain;
                }
            }
            return count;
        }

        /// <summary>Removes the tap from the listener and discards buffered audio.</summary>
        /// <remarks>Repeated disposal has no effect.</remarks>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_isDisposed)
                {
                    return;
                }
                _isDisposed = true;
                _isRecording = false;
            }
            if (_tap != null)
            {
                _tap.SetRecorder(null);
                UnityEngine.Object.Destroy(_tap);
            }
        }

        /// <summary>Stores one block that the audio thread has just mixed.</summary>
        /// <param name="samples">The interleaved samples.</param>
        /// <param name="sourceChannels">The number of interleaved channels.</param>
        internal void Capture(ReadOnlySpan<float> samples, int sourceChannels)
        {
            lock (_gate)
            {
                Append(samples, sourceChannels, (Stopwatch.GetTimestamp() - _startTimestamp) / (double)Stopwatch.Frequency);
            }
        }

        /// <summary>Places one block on the timeline and stores it while recording.</summary>
        /// <param name="samples">The interleaved samples.</param>
        /// <param name="sourceChannels">The number of interleaved channels.</param>
        /// <param name="mixedSeconds">The time from <see cref="Start"/> until the block was mixed, in seconds.</param>
        internal void Append(ReadOnlySpan<float> samples, int sourceChannels, double mixedSeconds)
        {
            lock (_gate)
            {
                if (!_isRecording)
                {
                    return;
                }
                if (sourceChannels < Channels)
                {
                    _rejectedBlocks++;
                    return;
                }
                if (!_hasFirstBlock)
                {
                    _hasFirstBlock = true;
                    _firstBlockSeconds = mixedSeconds;
                }
                var lateness = mixedSeconds - _firstBlockSeconds - _timelineFrames / (double)SampleRate;
                if (lateness > _gapThresholdSeconds)
                {
                    // Unity stopped mixing, so nothing was heard in the meantime.
                    var silence = (int)Math.Round(lateness * SampleRate);
                    _buffer.WriteSilence(silence);
                    _insertedSilenceFrames += silence;
                    _timelineFrames += silence;
                }
                _buffer.Write(samples, sourceChannels);
                _timelineFrames += samples.Length / sourceChannels;
            }
        }

        /// <summary>Runs or pauses the tap, if the listener still exists.</summary>
        /// <param name="isEnabled">Whether Unity delivers the mix.</param>
        private void SetTapEnabled(bool isEnabled)
        {
            if (_tap != null)
            {
                _tap.enabled = isEnabled;
            }
        }

        /// <summary>Throws when the recorder has been disposed.</summary>
        /// <exception cref="ObjectDisposedException">The recorder has been disposed.</exception>
        private void EnsureIsOpen()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(UnityAudioRecorder));
            }
        }
    }
}
