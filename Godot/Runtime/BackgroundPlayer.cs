#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Presents MajFFmpeg frames through the FFmpegVideoPlayer operations used by BGManager.</summary>
    internal sealed class BackgroundPlayer
    {
        /// <summary>The converted RawImage receiving the frames.</summary>
        private readonly TextureRect _target;

        /// <summary>The open decoder, or null while a cover is displayed.</summary>
        private VideoSurface? _surface;

        /// <summary>Cancels a preparation superseded by another picture or movie.</summary>
        private CancellationTokenSource? _preparation;

        /// <summary>Current position on the media timeline.</summary>
        private double _position;

        /// <summary>Reports a decoder failure after preparation has completed.</summary>
        internal event Action<BackgroundPlayer, string>? ErrorReceived;

        /// <summary>Gets the state consumed by the original background manager.</summary>
        internal VideoState State { get; private set; } = VideoState.Idle;

        /// <summary>Gets whether the first frame has been decoded.</summary>
        internal bool IsPrepared => State >= VideoState.Prepared;

        /// <summary>Gets whether the open media supports a different start position.</summary>
        internal bool IsSeekable => _surface?.CanSeek ?? false;

        /// <summary>Gets or sets media seconds per playback second.</summary>
        internal float PlaybackRate { get; set; } = 1;

        /// <summary>Gets the media duration in seconds, or zero when unknown.</summary>
        internal double LengthSeconds => _surface?.Duration ?? 0;

        /// <summary>Gets the timestamp of the displayed frame, or minus one before the first frame.</summary>
        internal double PresentationTime => _surface?.PresentationTime ?? -1;

        /// <summary>Gets or sets the media position in seconds.</summary>
        internal double TimeSeconds
        {
            get => _position;
            set
            {
                var time = double.IsFinite(value) ? Math.Max(0, value) : 0;
                _position = LengthSeconds > 0 ? Math.Min(time, LengthSeconds) : time;
            }
        }

        /// <summary>Creates a closed player.</summary>
        /// <param name="target">Rectangle displaying the movie.</param>
        internal BackgroundPlayer(TextureRect target)
        {
            _target = target;
        }

        /// <summary>Opens a movie and presents its first frame without starting the clock.</summary>
        /// <param name="path">Local movie file.</param>
        /// <returns>Completion of the first frame.</returns>
        /// <exception cref="OperationCanceledException">Another request closed this media.</exception>
        /// <exception cref="Exception">The file cannot be opened or contains no picture.</exception>
        internal async Task PreloadAsync(string path)
        {
            Close();
            var preparation = new CancellationTokenSource();
            _preparation = preparation;
            var surface = new VideoSurface(_target, path);
            _surface = surface;
            State = VideoState.Preparing;
            while (!surface.PresentFirst())
            {
                await PlayerSession.Instance.NextFrameAsync(preparation.Token);
            }
            State = VideoState.Prepared;
        }

        /// <summary>Starts the media clock at the current position.</summary>
        internal void Play()
        {
            if (IsPrepared)
            {
                State = VideoState.Playing;
            }
        }

        /// <summary>Stops the media clock at the current position.</summary>
        internal void Pause()
        {
            if (State == VideoState.Playing)
            {
                State = VideoState.Paused;
                _surface!.Pause();
            }
        }

        /// <summary>Returns to the first frame and stops the clock.</summary>
        internal void Stop()
        {
            if (IsPrepared)
            {
                _position = 0;
                State = VideoState.Prepared;
                _surface!.Pause();
            }
        }

        /// <summary>Releases the decoder and invalidates a pending preparation.</summary>
        internal void Close()
        {
            _preparation?.Cancel();
            _preparation = null;
            _surface?.Dispose();
            _surface = null;
            _position = 0;
            State = VideoState.Idle;
        }

        /// <summary>Advances the clock and presents the newest due frame.</summary>
        /// <param name="seconds">Playback seconds since the last frame, before applying the rate.</param>
        internal void Advance(double seconds)
        {
            if (State != VideoState.Playing)
            {
                return;
            }
            _position += seconds * PlaybackRate;
            var surface = _surface!;
            surface.Display(_position);
            if (surface.Failure is { } error)
            {
                State = VideoState.Paused;
                ErrorReceived?.Invoke(this, error);
                return;
            }
            if (surface.IsEnded(_position))
            {
                State = VideoState.Ended;
                surface.Pause();
                MajDebug.LogDebug("FFmpeg", $"[Player] Background movie ended at {_position:F3}s.");
            }
        }
    }
}
