#if UNITY_OPENHARMONY || UNITY_EDITOR
using System;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Owns one voice of the engine: a track, a download or a sequence of clips.</summary>
    /// <remarks>
    /// Every member may be called from any thread. Commands go to the audio thread's queue and only wait while it is full. A
    /// command that fails is logged and otherwise ignored, because the game can go on without it; values that are not available
    /// are zero.
    /// </remarks>
    internal sealed class OHAudioChannel : OHAudioHandle
    {
        /// <summary>Takes ownership of a channel.</summary>
        /// <param name="pointer">The channel.</param>
        private OHAudioChannel(IntPtr pointer) : base(pointer)
        {
        }

        /// <summary>Gets whether the channel plays or is about to play.</summary>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal bool IsPlaying
        {
            get
            {
                using var channel = Borrow();
                return OHAudioNative.ChannelIsPlaying(channel.Pointer) > 0;
            }
        }

        /// <summary>Gets or sets the position of the next frame to be mixed, in seconds including the pre-roll.</summary>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal unsafe double Position
        {
            get
            {
                var seconds = 0d;
                using var channel = Borrow();
                OHAudioLog.ReportFailure(OHAudioNative.ChannelGetPosition(channel.Pointer, &seconds), nameof(Position));
                return seconds;
            }
            set
            {
                using var channel = Borrow();
                var result = OHAudioCommand.Submit(channel.Pointer, value, static (target, seconds) => OHAudioNative.ChannelSetPosition(target, seconds));
                OHAudioLog.ReportFailure(result, nameof(Position));
            }
        }

        /// <summary>Gets the length in seconds including the pre-roll, or zero while a download has not told it.</summary>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal unsafe double Length
        {
            get
            {
                var seconds = 0d;
                using var channel = Borrow();
                OHAudioLog.ReportFailure(OHAudioNative.ChannelGetLength(channel.Pointer, &seconds), nameof(Length));
                return seconds;
            }
        }

        /// <summary>Gets or sets the linear volume.</summary>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal unsafe float Volume
        {
            get
            {
                var volume = 0f;
                using var channel = Borrow();
                OHAudioLog.ReportFailure(OHAudioNative.ChannelGetVolume(channel.Pointer, &volume), nameof(Volume));
                return volume;
            }
            set
            {
                using var channel = Borrow();
                var result = OHAudioCommand.Submit(channel.Pointer, value, static (target, volume) => OHAudioNative.ChannelSetVolume(target, volume));
                OHAudioLog.ReportFailure(result, nameof(Volume));
            }
        }

        /// <summary>Gets or sets the playback speed; only channels created for speed changes accept another one than 1.</summary>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal unsafe float Speed
        {
            get
            {
                var speed = 1f;
                using var channel = Borrow();
                OHAudioLog.ReportFailure(OHAudioNative.ChannelGetSpeed(channel.Pointer, &speed), nameof(Speed));
                return speed;
            }
            set
            {
                using var channel = Borrow();
                var result = OHAudioCommand.Submit(channel.Pointer, value, static (target, speed) => OHAudioNative.ChannelSetSpeed(target, speed));
                OHAudioLog.ReportFailure(result, nameof(Speed));
            }
        }

        /// <summary>Gets or sets whether the channel continues at the end of its pre-roll when it reaches its end.</summary>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal unsafe bool IsLoop
        {
            get
            {
                var loop = 0;
                using var channel = Borrow();
                OHAudioLog.ReportFailure(OHAudioNative.ChannelGetLoop(channel.Pointer, &loop), nameof(IsLoop));
                return loop != 0;
            }
            set
            {
                using var channel = Borrow();
                var result = OHAudioCommand.Submit(channel.Pointer, value ? 1 : 0, static (target, loop) => OHAudioNative.ChannelSetLoop(target, loop));
                OHAudioLog.ReportFailure(result, nameof(IsLoop));
            }
        }

        /// <summary>Creates a stopped channel that plays a track.</summary>
        /// <param name="engine">The engine that mixes the channel.</param>
        /// <param name="track">The track, which the channel keeps alive.</param>
        /// <param name="config">The channel options; its size field is set here.</param>
        /// <returns>The channel.</returns>
        /// <exception cref="ObjectDisposedException">The engine or the track has been released.</exception>
        /// <exception cref="OHAudioException">The channel cannot be created.</exception>
        internal static unsafe OHAudioChannel Create(OHAudioEngine engine, OHAudioTrack track, OHAudioChannelConfig config)
        {
            config.StructSize = (uint)sizeof(OHAudioChannelConfig);
            var pointer = IntPtr.Zero;
            using (var borrowedEngine = engine.Borrow())
            {
                using var borrowedTrack = track.Borrow();
                var result = OHAudioNative.ChannelCreate(borrowedEngine.Pointer, borrowedTrack.Pointer, &config, &pointer);
                OHAudioException.ThrowIfFailed(result, "Creating the audio channel");
            }
            return new OHAudioChannel(pointer);
        }

        /// <summary>Creates a stopped channel that plays a download. Blocks until enough of it has arrived to know its format.</summary>
        /// <param name="engine">The engine that mixes the channel.</param>
        /// <param name="feed">The feed that another thread fills; ending it wakes this call.</param>
        /// <returns>The channel, which cannot seek.</returns>
        /// <exception cref="ObjectDisposedException">The engine or the feed has been released.</exception>
        /// <exception cref="OHAudioException">The format is not supported, or the download ended before it was known.</exception>
        internal static unsafe OHAudioChannel CreateFromFeed(OHAudioEngine engine, OHAudioFeed feed)
        {
            var pointer = IntPtr.Zero;
            using (var borrowedEngine = engine.Borrow())
            {
                using var borrowedFeed = feed.Borrow();
                var result = OHAudioNative.ChannelCreateFromFeed(borrowedEngine.Pointer, borrowedFeed.Pointer, &pointer);
                OHAudioException.ThrowIfFailed(result, "Opening the audio stream");
            }
            return new OHAudioChannel(pointer);
        }

        /// <summary>Creates a stopped channel that plays every answer sound at its exact frame.</summary>
        /// <param name="engine">The engine that mixes the channel.</param>
        /// <param name="content">The sounds and their onsets, in the engine's output format.</param>
        /// <param name="preRollFrames">The silent frames before the track.</param>
        /// <returns>The channel.</returns>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        /// <exception cref="OHAudioException">The channel cannot be created.</exception>
        internal static unsafe OHAudioChannel CreateAnswerTrack(OHAudioEngine engine, AnswerTrackContent content, long preRollFrames)
        {
            const int ClipCount = 2;
            var onsets = CollectOnsets(content);
            var pointer = IntPtr.Zero;
            fixed (float* normal = content.Normal.Samples)
            fixed (float* mine = content.Mine.Samples)
            fixed (OHAudioSequenceEvent* events = onsets)
            {
                var clips = stackalloc OHAudioClip[ClipCount];
                clips[(int)AnswerSoundKind.Normal] = CreateClip(normal, content.Normal);
                clips[(int)AnswerSoundKind.Mine] = CreateClip(mine, content.Mine);
                var config = new OHAudioSequenceConfig
                {
                    StructSize = (uint)sizeof(OHAudioSequenceConfig),
                    ClipCount = ClipCount,
                    Clips = clips,
                    Events = events,
                    EventCount = onsets.Length,
                    FrameCount = content.FrameCount,
                    PreRollSeconds = preRollFrames / (double)content.SampleRate,
                };
                using var borrowedEngine = engine.Borrow();
                var result = OHAudioNative.ChannelCreateSequence(borrowedEngine.Pointer, &config, &pointer);
                OHAudioException.ThrowIfFailed(result, "Creating the answer track");
            }
            return new OHAudioChannel(pointer);
        }

        /// <summary>Starts the channel.</summary>
        /// <param name="isRestart">Whether to start at the beginning instead of the current position.</param>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal void Play(bool isRestart)
        {
            using var channel = Borrow();
            var result = OHAudioCommand.Submit(channel.Pointer, isRestart ? 1 : 0, static (target, restart) => OHAudioNative.ChannelPlay(target, restart));
            OHAudioLog.ReportFailure(result, nameof(Play));
        }

        /// <summary>Pauses the channel at its position.</summary>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal void Pause()
        {
            using var channel = Borrow();
            var result = OHAudioCommand.Submit(channel.Pointer, 0, static (target, _) => OHAudioNative.ChannelPause(target));
            OHAudioLog.ReportFailure(result, nameof(Pause));
        }

        /// <summary>Pauses the channel and returns it to its beginning.</summary>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal void Stop()
        {
            using var channel = Borrow();
            var result = OHAudioCommand.Submit(channel.Pointer, 0, static (target, _) => OHAudioNative.ChannelStop(target));
            OHAudioLog.ReportFailure(result, nameof(Stop));
        }

        /// <summary>Gets the position that is being heard now, which already accounts for the output latency.</summary>
        /// <param name="seconds">Receives the position in seconds including the pre-roll.</param>
        /// <returns>False while the device has not reported its clock.</returns>
        /// <exception cref="ObjectDisposedException">The channel has been released.</exception>
        internal unsafe bool TryGetHeardPosition(out double seconds)
        {
            var heard = 0d;
            using var channel = Borrow();
            var result = OHAudioNative.ChannelGetHeardPosition(channel.Pointer, &heard);
            OHAudioLog.ReportFailure(result, nameof(TryGetHeardPosition));
            seconds = heard;
            return result >= OHAudioResult.Ok;
        }

        /// <inheritdoc/>
        protected override bool ReleaseHandle()
        {
            OHAudioNative.ChannelDestroy(handle);
            return true;
        }

        /// <summary>Converts the answer events to onsets, dropping those behind the end of the track.</summary>
        /// <param name="content">The answer track.</param>
        /// <returns>The onsets.</returns>
        private static OHAudioSequenceEvent[] CollectOnsets(AnswerTrackContent content)
        {
            var onsets = new OHAudioSequenceEvent[content.Events.Length];
            var count = 0;
            foreach (var answer in content.Events)
            {
                if (content.TryGetOnsetFrame(answer, out var frame))
                {
                    onsets[count++] = new OHAudioSequenceEvent
                    {
                        Frame = frame,
                        Clip = (int)answer.Kind,
                        Volume = 1f,
                    };
                }
            }
            Array.Resize(ref onsets, count);
            return onsets;
        }

        /// <summary>References the pinned samples of an answer sound.</summary>
        /// <param name="samples">The address of the samples.</param>
        /// <param name="sound">The sound that owns them.</param>
        /// <returns>The clip.</returns>
        private static unsafe OHAudioClip CreateClip(float* samples, AnswerSoundPcm sound)
        {
            return new OHAudioClip
            {
                Samples = samples,
                Frames = sound.FrameCount,
                Channels = sound.Channels,
            };
        }
    }
}
#endif
