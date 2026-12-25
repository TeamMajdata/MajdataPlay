using Cysharp.Threading.Tasks;
using MajdataPlay.Extensions;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
#nullable enable
namespace MajdataPlay.IO
{
    public class UnityAudioSample : AudioSampleWrap
    {
        private AudioClip? _audioClip;
        private AudioSource? _audioSource;
        private GameObject _gameObject;
        public override bool IsLoop
        {
            get
            {
                ThrowIfDisposed();
                return _audioSource!.loop;
            }
            set 
            {
                ThrowIfDisposed();
                _audioSource!.loop = value; 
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
                return _audioSource!.time;
            }
            set
            {
                ThrowIfDisposed();
                _audioSource!.time = (float)value;
            }
        }
        public override float Volume
        {
            get
            {
                ThrowIfDisposed();
                return _audioSource!.volume;
            }
            set
            {
                ThrowIfDisposed();
                var volume = value.Clamp(0, 1) * MajEnv.UserSettings.Volume.Global.Clamp(0, 1);
                _audioSource!.volume = volume;
            }
        }
        public override float Speed
        {
            get
            {
                ThrowIfDisposed();
                return _audioSource!.pitch;
            }
            set
            {
                ThrowIfDisposed();
                _audioSource!.pitch = value;
            }
        }// this is not perfect and will change the pitch. FUCK YOU UNITY
        public override TimeSpan Length
        {
            get
            {
                return TimeSpan.FromSeconds(_audioClip!.length);
            }
        }
        public override bool IsPlaying
        {
            get
            {
                ThrowIfDisposed();
                return _audioSource!.isPlaying;
            }
        }

        /// <inheritdoc/>
        public override AudioTrackFormat SourceFormat
        {
            get
            {
                ThrowIfDisposed();
                return new AudioTrackFormat(_audioClip!.frequency, _audioClip.channels);
            }
        }
        public UnityAudioSample(AudioClip audioClip, GameObject gameObject)
        {
            this._audioClip = audioClip;
            this._gameObject = gameObject;
            this._audioClip.LoadAudioData();
            _audioSource = this._gameObject.AddComponent<AudioSource>();
            _audioSource.clip = audioClip;
            _audioSource.loop = false;
            _audioSource.bypassEffects = true;
        }
        ~UnityAudioSample()
        {
            Dispose();
        }

        public override void PlayOneShot()
        {
            ThrowIfDisposed();
            _audioSource!.time = 0;
            _audioSource.Play();
        }
        public override void SetVolume(float volume)
        {
            ThrowIfDisposed();
            Volume = volume;
        }
        public override void Play()
        {
            ThrowIfDisposed();
            _audioSource!.Play();
        }
        public override void Pause()
        {
            ThrowIfDisposed();
            _audioSource!.Pause();
        }
        public override void Stop()
        {
            ThrowIfDisposed();
            _audioSource!.Stop();
            _audioSource.time = 0;
        }
        public override void Dispose()
        {
            if(_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            UniTask.Post(() =>
            {
                _audioSource!.Stop();
                _audioClip!.UnloadAudioData();
                UnityEngine.Object.Destroy(_audioSource);
                UnityEngine.Object.DestroyImmediate(_audioClip, true);
            });
        }
        public override async ValueTask DisposeAsync()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            await using (UniTask.ReturnToCurrentSynchronizationContext())
            {
                await UniTask.SwitchToMainThread();
                _audioSource!.Stop();
                _audioClip!.UnloadAudioData();
                UnityEngine.Object.Destroy(_audioSource);
                UnityEngine.Object.DestroyImmediate(_audioClip, true);

                _audioClip = null;
                _audioSource = null;
            }
        }
        /// <summary>Loads an audio track, blocking the calling main thread until it is decoded.</summary>
        /// <param name="filePath">The file or HTTP address of the track.</param>
        /// <param name="gameObject">The object that receives the audio source.</param>
        /// <returns>The created sample.</returns>
        /// <exception cref="InvalidAudioTrackException">On OpenHarmony, the track is unsupported or cannot be loaded.</exception>
        public static UnityAudioSample Create(string filePath, GameObject gameObject)
        {
            using (var www = CreateAudioRequest(filePath))
            {
                www.SendWebRequest();
                while (!www.isDone) ;
                return new UnityAudioSample(GetAudioClip(www, filePath), gameObject)
                {
                    CanSeek = filePath.StartsWith("file://"),
                };
            }
        }
        /// <summary>Loads an audio track without blocking the calling main thread.</summary>
        /// <param name="filePath">The file or HTTP address of the track.</param>
        /// <param name="gameObject">The object that receives the audio source.</param>
        /// <returns>The created sample.</returns>
        /// <exception cref="InvalidAudioTrackException">On OpenHarmony, the track is unsupported or cannot be loaded.</exception>
        public static async UniTask<UnityAudioSample> CreateAsync(string filePath, GameObject gameObject)
        {
            using (var www = CreateAudioRequest(filePath))
            {
#if UNITY_OPENHARMONY
                try
                {
                    await www.SendWebRequest();
                }
                catch (UnityWebRequestException e)
                {
                    throw new InvalidAudioTrackException(e.Message, filePath);
                }
#else
                await www.SendWebRequest();
#endif
                return new UnityAudioSample(GetAudioClip(www, filePath), gameObject)
                {
                    CanSeek = filePath.StartsWith("file://")
                };
            }
        }
        /// <summary>Creates the request that downloads and decodes an audio track.</summary>
        /// <param name="filePath">The file or HTTP address of the track.</param>
        /// <returns>An unsent request that the caller disposes.</returns>
        /// <exception cref="InvalidAudioTrackException">The track is an Opus file on OpenHarmony.</exception>
        private static UnityWebRequest CreateAudioRequest(string filePath)
        {
            var audioType = GetAudioType(filePath);
            var encoded = Uri.EscapeUriString(filePath.Replace('\\', '/')).Replace("+", "%2B");
            var www = UnityWebRequestMultimedia.GetAudioClip(encoded, audioType);
            www.SetRequestHeader("User-Agent", MajEnv.UserAgent);
            return www;
        }
        /// <summary>Gets the decoded clip of a finished request.</summary>
        /// <param name="www">The finished request.</param>
        /// <param name="filePath">The address of the track, used in error reports.</param>
        /// <returns>The decoded clip.</returns>
        /// <exception cref="InvalidAudioTrackException">On OpenHarmony, the request or the decoding failed.</exception>
        private static AudioClip GetAudioClip(UnityWebRequest www, string filePath)
        {
#if UNITY_OPENHARMONY
            if (www.result != UnityWebRequest.Result.Success)
            {
                throw new InvalidAudioTrackException(www.error ?? "Failed to load audio track", filePath);
            }
            var clip = DownloadHandlerAudioClip.GetContent(www);
            if (clip == null)
            {
                throw new InvalidAudioTrackException("Failed to decode audio track", filePath);
            }
            return clip;
#else
            return DownloadHandlerAudioClip.GetContent(www);
#endif
        }
        /// <summary>Selects the decoder of an audio track.</summary>
        /// <param name="filePath">The file or HTTP address of the track.</param>
        /// <returns>The type named by the file extension on OpenHarmony, or <see cref="AudioType.UNKNOWN"/> to let Unity detect it.</returns>
        /// <exception cref="InvalidAudioTrackException">The track is an Opus file on OpenHarmony.</exception>
        private static AudioType GetAudioType(string filePath)
        {
#if UNITY_OPENHARMONY
            var isFileUri = Uri.TryCreate(filePath, UriKind.Absolute, out var uri) && uri.IsFile;
            var extension = System.IO.Path.GetExtension(isFileUri ? uri.LocalPath : filePath).ToLowerInvariant();
            return extension switch
            {
                ".opus" => throw new InvalidAudioTrackException("Unity audio cannot play Opus tracks on OpenHarmony; select the OHAudio backend", filePath),
                ".mp3" => AudioType.MPEG,
                ".ogg" => AudioType.OGGVORBIS,
                ".wav" => AudioType.WAV,
                ".aif" or ".aiff" => AudioType.AIFF,
                _ => AudioType.UNKNOWN
            };
#else
            return AudioType.UNKNOWN;
#endif
        }
    }
}
