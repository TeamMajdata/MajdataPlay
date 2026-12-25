#if GODOT
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.GodotPlayer;
using MajdataPlay.Numerics;
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Sprite = Godot.Texture2D;
using VideoPlaybackState = MajdataPlay.GodotPlayer.VideoState;
#else
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.FFmpeg;
using MajdataPlay.Numerics;
using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UI;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game
{
#if GODOT
    /// <summary>Shares the gameplay cover, movie fallback and brightness with the converted canvas.</summary>
    internal sealed class BGManager : IDisposable
#else
    [RequireComponent(typeof(FFmpegVideoPlayer))]
    public class BGManager : MajBehaviour
#endif
    {
        public float CurrentSec
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (float)_videoPlayer.TimeSeconds;
        }
        public TimeSpan MediaLength
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => TimeSpan.FromSeconds(_videoPlayer.LengthSeconds);
        }
        public bool IsVideoEnded => !_usePictureAsBackground && _videoPlayer.State == VideoPlaybackState.Ended;

#if GODOT
        /// <summary>The converted cover graphic.</summary>
        private readonly Godot.TextureRect _coverRenderer;

        /// <summary>The converted movie graphic.</summary>
        private readonly Godot.TextureRect _videoRenderer;

        /// <summary>Decodes the movie selected by the song.</summary>
        private readonly BackgroundPlayer _videoPlayer;

        /// <summary>Black quad for songs without a picture, as the converted project omits the shared empty cover.</summary>
        private readonly Sprite _defaultSprite;

        /// <summary>Gets the timestamp of the presented movie frame, or minus one while a cover is shown.</summary>
        internal double VideoPosition => _videoPlayer.PresentationTime;
#else
        [SerializeField]
        private Vector3 _defaultScale;

        [SerializeField]
        private Image _coverRenderer = null!;

        [SerializeField]
        private RawImage _videoRenderer = null!;

        [SerializeField]
        private Sprite _defaultSprite = null!;

        /// <summary>Owns the private background material shared by the cover and video graphics.</summary>
        private Material _backgroundMaterial = null!;
        private FFmpegVideoPlayer _videoPlayer = null!;
#endif
        private Sprite? _videoFallback;
        private bool _usePictureAsBackground = true;
        private int _videoLoadVersion;

        /// <summary>
        /// Indicates whether this manager has released its playback resources.
        /// </summary>
        private bool _destroyed;

#if GODOT
        /// <summary>Binds the graphics of the converted Background object.</summary>
        /// <param name="background">Object holding the original BGManager component.</param>
        internal BGManager(Godot.Control background)
        {
            _coverRenderer = background.GetNode<Godot.TextureRect>("Cover");
            _videoRenderer = background.GetNode<Godot.TextureRect>("VideoRenderer");
            // The source draws both graphics with one shared material.
            _videoRenderer.SelfModulate = _coverRenderer.SelfModulate;
            _videoPlayer = new BackgroundPlayer(_videoRenderer);
            _videoPlayer.ErrorReceived += OnVideoError;
            using var pixel = Godot.Image.CreateEmpty(1, 1, false, Godot.Image.Format.Rgb8);
            _defaultSprite = Godot.ImageTexture.CreateFromImage(pixel);
            SetBackgroundPic(null);
        }

        /// <summary>Releases the decoder when the gameplay scene closes.</summary>
        public void Dispose()
        {
            if (_destroyed)
            {
                return;
            }
            _destroyed = true;
            ++_videoLoadVersion;
            _videoPlayer.ErrorReceived -= OnVideoError;
            _videoPlayer.Close();
            _coverRenderer.Texture = null;
            _defaultSprite.Dispose();
        }

        /// <summary>Advances a playing movie, whose clock is not owned by an engine component.</summary>
        /// <param name="seconds">Playback seconds since the previous frame.</param>
        internal void Advance(double seconds)
        {
            _videoPlayer.Advance(seconds);
        }
#else
        protected override void Awake()
        {
            base.Awake();
            Majdata<BGManager>.Instance = this;
            if (_defaultSprite == null)
            {
                _defaultSprite = RuntimeDatabase.Sprite.EmptySongCover;
            }
            _videoPlayer = GetComponent<FFmpegVideoPlayer>();
            _videoPlayer.Loop = false;
            _videoPlayer.TextureChanged += OnVideoTextureChanged;
            _videoPlayer.ErrorReceived += OnVideoError;
            _videoPlayer.PreferredDecoderType = (VideoDecoderType)MajEnv.SystemSettings.Decoding.PreferredDecoder;
            _backgroundMaterial = new Material(_coverRenderer.material);
            _coverRenderer.material = _backgroundMaterial;
            _videoRenderer.material = _backgroundMaterial;
            _defaultScale = _coverRenderer.transform.localScale;

            DisableVideo();
        }

        private void OnDestroy()
        {
            if (_destroyed)
            {
                return;
            }
            _destroyed = true;
            ++_videoLoadVersion;
            try
            {
                if (_videoPlayer != null)
                {
                    _videoPlayer.TextureChanged -= OnVideoTextureChanged;
                    _videoPlayer.ErrorReceived -= OnVideoError;
                    _videoPlayer.Close();
                }
            }
            finally
            {
                try
                {
                    var material = _backgroundMaterial;
                    _backgroundMaterial = null!;
                    if (material != null)
                    {
                        Destroy(material);
                    }
                }
                finally
                {
                    if (ReferenceEquals(Majdata<BGManager>.Instance, this))
                    {
                        Majdata<BGManager>.Free();
                    }
                }
            }
        }

#endif
        public void PauseVideo()
        {
            if (_usePictureAsBackground)
            {
                return;
            }
            _videoPlayer.Pause();
        }

        public void StopVideo()
        {
            if (_usePictureAsBackground)
            {
                return;
            }
            _videoPlayer.Stop();
        }

        public void PlayVideo(float time, float speed)
        {
            if (_usePictureAsBackground || !_videoPlayer.IsPrepared)
            {
                return;
            }
            _videoPlayer.PlaybackRate = speed;
            if (_videoPlayer.IsSeekable)
            {
                _videoPlayer.TimeSeconds = time;
            }
            _videoPlayer.Play();
        }

        public void SetVideoSpeed(float speed)
        {
            if (_usePictureAsBackground)
            {
                return;
            }
            _videoPlayer.PlaybackRate = speed;
        }

        public void SetBackgroundPic(Sprite? sprite)
        {
            DisableVideo();
#if GODOT
            sprite ??= _defaultSprite;
            _coverRenderer.Texture = sprite;
            _coverRenderer.Scale = new Godot.Vector2(1, (float)sprite.GetHeight() / sprite.GetWidth());
#else
            var rectTransform = _coverRenderer.rectTransform;
            if (sprite is null)
            {
                _coverRenderer.sprite = _defaultSprite;
                _coverRenderer.transform.localScale = _defaultScale;
                rectTransform.sizeDelta = new Vector2(1080, 1080);
                return;
            }
            _coverRenderer.sprite = sprite;
            var tex = sprite.texture;
            var scale = 1080f / tex.width;
            rectTransform.sizeDelta = new Vector2(tex.width, tex.height);
            _coverRenderer.transform.localScale = new Vector3(scale, scale, scale);
#endif
        }

        public void DisableVideo()
        {
            // Invalidate pending loads even when the cover is already visible.
            ++_videoLoadVersion;
            _usePictureAsBackground = true;
            _videoFallback = null;
#if GODOT
            _videoRenderer.Visible = false;
            _coverRenderer.Visible = true;
#else
            _videoRenderer.enabled = false;
            _videoRenderer.texture = null!;
            _coverRenderer.enabled = true;
#endif
            _videoPlayer.Close();
        }

        public void SetBrightness(float brightness)
        {
#if GODOT
            var value = brightness.Clamp(0, 1);
            _coverRenderer.SelfModulate = new Godot.Color(value, value, value);
            _videoRenderer.SelfModulate = _coverRenderer.SelfModulate;
#else
            _backgroundMaterial.SetFloat("_Brightness", brightness.Clamp(0, 1));
#endif
        }

#if GODOT
        /// <summary>Prepares a movie and falls back to the cover after an error or fifteen seconds.</summary>
        /// <param name="path">Local movie file.</param>
        /// <param name="fallback">Cover shown when the movie is unavailable.</param>
        /// <returns>Completion of the first frame or of the fallback.</returns>
        public async Task SetMovieAsync(string path, Sprite? fallback)
#else
        public async UniTask SetMovieAsync(string path, Sprite? fallback)
#endif
        {
            if (_destroyed)
            {
                return;
            }
            SetBackgroundPic(fallback);
            _videoFallback = fallback;
            var loadVersion = _videoLoadVersion;
            try
            {
                // Preload presents the first frame without advancing the playback clock.
#if GODOT
                await _videoPlayer.PreloadAsync(path).WaitAsync(TimeSpan.FromSeconds(15));
#else
                await _videoPlayer.PreloadAsync(path).AsUniTask()
                    .Timeout(TimeSpan.FromSeconds(15), DelayType.Realtime);
#endif
                if (loadVersion != _videoLoadVersion)
                {
                    return;
                }
                _usePictureAsBackground = false;
#if GODOT
                _coverRenderer.Visible = false;
#else
                _coverRenderer.enabled = false;
                OnVideoTextureChanged(_videoPlayer, _videoPlayer.Texture);
#endif
            }
            catch (Exception e)
            {
                // A newer load, a picture change, or destruction owns the background now.
                if (loadVersion != _videoLoadVersion)
                {
                    return;
                }
                if (e is TimeoutException)
                {
                    MajDebug.LogError("MAJTEXT_ERR_VIDEO_PLAYER_PREPARE_TIMEOUT".i18n());
                }
                else
                {
                    MajDebug.LogException(e);
                }
                SetBackgroundPic(fallback);
            }
        }

#if !GODOT
        private void OnVideoTextureChanged(FFmpegVideoPlayer player, Texture? texture)
        {
            if (_videoRenderer == null)
            {
                return;
            }
            _videoRenderer.texture = texture!;
            _videoRenderer.enabled = !_usePictureAsBackground && texture != null;
            if (texture != null)
            {
                var scale = (float)texture.height / texture.width;
                _videoRenderer.transform.localScale = new Vector3(1f, scale, 1f);
            }
        }

#endif
#if GODOT
        /// <summary>Restores the cover after a playback failure.</summary>
        /// <param name="player">Player owned by this manager.</param>
        /// <param name="error">Decoder message already written to the log.</param>
        private void OnVideoError(BackgroundPlayer player, string error)
#else
        private void OnVideoError(FFmpegVideoPlayer player, string error)
#endif
        {
            // Preparation failures are handled by SetMovieAsync; playback failures
            // also need to restore the cover after the preload task has completed.
            if (!_usePictureAsBackground)
            {
                SetBackgroundPic(_videoFallback);
            }
        }
    }
}
