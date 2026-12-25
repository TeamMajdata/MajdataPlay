#nullable enable
using Godot;
using MajdataPlay.IO;
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Bridges the game's stereo mix to the original recorder's background PCM drain.</summary>
    internal sealed class MixerCapture : IAudioRecorder
    {
        /// <summary>Protects the original single-owner audio ring across the two threads.</summary>
        private readonly Lock _gate = new();

        /// <summary>Bounded interleaved sample queue.</summary>
        private readonly AudioSampleRingBuffer _buffer;

        /// <summary>The tap installed on the game's master mix, with no microphone input.</summary>
        private AudioEffectCapture? _capture;

        /// <summary>Time until the first block after attaching the tap.</summary>
        private double _firstMix;

        /// <summary>Number of discarded source frames reported by Godot.</summary>
        private long _discarded;

        /// <inheritdoc/>
        public int SampleRate { get; } = (int)AudioServer.GetMixRate();

        /// <inheritdoc/>
        public int Channels => 2;

        /// <summary>The stereo bus sample position, shared by both recorded streams.</summary>
        /// <remarks>Virtual devices and suspended mixers need not advance at wall-clock speed.</remarks>
        internal double Position
        {
            get
            {
                if (_capture == null)
                {
                    return 0;
                }
                // The virtual driver mixes 4096 samples in one callback. Interpolate
                // within that block so video can advance on the intervening draws.
                var frames = _capture.GetPushedFrames();
                var next = AudioServer.GetTimeToNextMix();
                if (frames != _capture.GetPushedFrames())
                {
                    frames = _capture.GetPushedFrames();
                    next = AudioServer.GetTimeToNextMix();
                }
                return Math.Max(0, _firstMix + frames / (double)SampleRate - Math.Max(0, next));
            }
        }

        /// <inheritdoc/>
        public bool IsRecording => _capture != null;

        /// <inheritdoc/>
        public long DroppedFrames
        {
            get
            {
                lock (_gate)
                {
                    return _buffer.DroppedFrames + _discarded;
                }
            }
        }

        /// <inheritdoc/>
        public TimeSpan PlaybackDelay { get; private set; }

        /// <summary>Creates the shared audio ring for one second of stereo output.</summary>
        internal MixerCapture()
        {
            _buffer = new AudioSampleRingBuffer(Channels, SampleRate);
        }

        /// <inheritdoc/>
        public void Start()
        {
            if (_capture != null)
            {
                return;
            }
            lock (_gate)
            {
                _buffer.Clear();
                _discarded = 0;
            }
            var capture = new AudioEffectCapture { BufferLength = 1 };
            _capture = capture;
            AudioServer.AddBusEffect(0, capture);
            // A late device callback may report a negative wait.
            _firstMix = Math.Max(0, AudioServer.GetTimeToNextMix());
            PlaybackDelay = TimeSpan.FromSeconds(_firstMix + Math.Max(0, AudioServer.GetOutputLatency()));
            RenderingServer.FramePostDraw += CopyMix;
        }

        /// <summary>Transfers samples on the engine thread and publishes only PCM to the drain worker.</summary>
        private void CopyMix()
        {
            if (_capture is not { } capture)
            {
                return;
            }
            var available = capture.GetFramesAvailable();
            if (available == 0)
            {
                return;
            }
            var frames = capture.GetBuffer(available);
            var dropped = capture.GetDiscardedFrames();
            lock (_gate)
            {
                _discarded = dropped;
                _buffer.Write(MemoryMarshal.Cast<Vector2, float>(frames.AsSpan()), Channels);
            }
        }

        /// <inheritdoc/>
        public void Stop()
        {
            if (_capture is not { } capture)
            {
                return;
            }
            RenderingServer.FramePostDraw -= CopyMix;
            for (var i = AudioServer.GetBusEffectCount(0) - 1; i >= 0; i--)
            {
                if (AudioServer.GetBusEffect(0, i) == capture)
                {
                    AudioServer.RemoveBusEffect(0, i);
                    break;
                }
            }
            CopyMix();
            _capture = null;
            capture.Dispose();
        }

        /// <inheritdoc/>
        public int Read(Span<float> destination)
        {
            lock (_gate)
            {
                return _buffer.Read(destination);
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Stop();
        }
    }
}
