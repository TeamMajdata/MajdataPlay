#if UNITY_OPENHARMONY && !UNITY_EDITOR
#nullable enable
using System;
using UnityEngine;

namespace MajdataPlay.FFmpeg
{
    /// <summary>
    /// Stands in for the video player of the FFmpeg plugin, whose assemblies exclude OpenHarmony because FFmpeg has no
    /// library for it.
    /// </summary>
    /// <remarks>
    /// It declares only the members the game uses, so the game compiles unchanged and its serialized player references keep
    /// their layout. It never opens a video, never raises an event and ignores every playback call.
    /// </remarks>
    public sealed class FFmpegVideoPlayer : MonoBehaviour
    {
        /// <summary>Never raised, because no video frame is ever decoded.</summary>
        public event Action<FFmpegVideoPlayer, Texture?>? TextureChanged
        {
            add
            {
            }
            remove
            {
            }
        }

        /// <summary>Never raised, because no video is ever opened.</summary>
        public event Action<FFmpegVideoPlayer, string>? ErrorReceived
        {
            add
            {
            }
            remove
            {
            }
        }

        /// <summary>Gets <see cref="VideoPlaybackState.Idle"/>.</summary>
        public VideoPlaybackState State => VideoPlaybackState.Idle;

        /// <summary>Gets false.</summary>
        public bool IsPrepared => false;

        /// <summary>Gets false.</summary>
        public bool IsSeekable => false;

        /// <summary>Gets zero, the length without a video.</summary>
        public double LengthSeconds => 0;

        /// <summary>Gets or sets the position, which nothing reads or advances.</summary>
        public double TimeSeconds { get; set; }

        /// <summary>Gets or sets the playback rate, which has no effect.</summary>
        public float PlaybackRate { get; set; } = 1f;

        /// <summary>Gets or sets whether a video loops, which has no effect.</summary>
        public bool Loop { get; set; }

        /// <summary>Gets or sets the preferred decoder, which has no effect.</summary>
        public VideoDecoderType PreferredDecoderType { get; set; }

        /// <summary>Does nothing.</summary>
        public void Play()
        {
        }

        /// <summary>Does nothing.</summary>
        public void Pause()
        {
        }

        /// <summary>Does nothing.</summary>
        public void Stop()
        {
        }

        /// <summary>Does nothing.</summary>
        public void Close()
        {
        }
    }
}
#endif
