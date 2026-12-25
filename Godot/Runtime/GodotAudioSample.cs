#nullable enable
using Godot;
using Cysharp.Threading.Tasks;
using MajdataPlay.IO;
using MajdataPlay.IO.Storage;
using MajdataPlay.Settings;
using MajdataPlay.Net;
using System.Threading;
using System;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Binds a MajdataPlay sound effect to one Godot mixer channel.</summary>
    internal sealed class GodotAudioSample : AudioSampleWrap
    {
        /// <summary>Player owned by the converted NoteAudioManager node.</summary>
        private readonly AudioStreamPlayer _player;

        /// <summary>Gets the borrowed mixer node for the live editor transport.</summary>
        internal AudioStreamPlayer Output => _player;

        /// <summary>The original decoded WAV, shared across repeated plays.</summary>
        private readonly AudioStream _stream;

        /// <summary>Position from which the next playback starts.</summary>
        private float _pendingSeek;

        /// <summary>Whether playback was started and has neither been stopped nor observed at its natural end.</summary>
        private bool _isStarted;

        /// <summary>Loads the original sounds by name and chart data through the shared decoder.</summary>
        /// <param name="owner">The Godot node holding the audio channel.</param>
        /// <param name="path">Native asset or chart path.</param>
        /// <returns>A playable engine sample.</returns>
        internal static GodotAudioSample Load(Node owner, string path)
        {
            if (path.GetBaseDir() == MajEnv.AssetsDirectory.Location.PathJoin("SFX"))
            {
                return new GodotAudioSample(owner, path.GetFile());
            }
            return new GodotAudioSample(owner, TrackDecoder.Decode(path, MajEnv.GlobalCT));
        }

        /// <summary>Loads a local track away from the Godot render thread.</summary>
        /// <param name="owner">The node holding the audio channel.</param>
        /// <param name="path">The track's local storage path.</param>
        /// <param name="token">Cancellation requested by the owner.</param>
        /// <returns>A sample created on the main thread after decoding.</returns>
        internal static async Task<AudioSampleWrap> LoadAsync(Node owner, string path, CancellationToken token)
        {
            var pcm = await Task.Run(() => TrackDecoder.Decode(path, token), token);
            await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
            token.ThrowIfCancellationRequested();
            return new GodotAudioSample(owner, pcm);
        }

        /// <summary>Decodes a track supplied by the player's original download provider.</summary>
        /// <param name="owner">The node retaining the channel.</param>
        /// <param name="source">The player-selected provider and resource.</param>
        /// <param name="token">The owning operation's cancellation token.</param>
        /// <returns>The corresponding engine sample.</returns>
        /// <exception cref="HttpException">No media was returned by the provider.</exception>
        internal static async Task<AudioSampleWrap> LoadAsync(Node owner, DownloadSource source, CancellationToken token)
        {
            var pcm = await DecodeAsync(source, token);
            await UniTask.SwitchToSynchronizationContext(PlayerSession.MainThread, token);
            token.ThrowIfCancellationRequested();
            return new GodotAudioSample(owner, pcm);
        }

        /// <summary>Reads and decodes a preview without scheduling work on the blocked engine thread.</summary>
        /// <param name="source">The original file provider.</param>
        /// <param name="token">Cancellation of the request or application.</param>
        /// <returns>Interleaved stereo PCM for the engine mixer.</returns>
        /// <exception cref="HttpException">The server returned no stream.</exception>
        /// <exception cref="OperationCanceledException">The request was cancelled.</exception>
        internal static async Task<byte[]> DecodeAsync(DownloadSource source, CancellationToken token)
        {
            using var download = await source.OpenAsync(0, token).ConfigureAwait(false);
            if (download.Content is not { } content)
            {
                throw new HttpException(source.Uri.GetLeftPart(UriPartial.Path), HttpErrorCode.Unsuccessful, download.StatusCode);
            }
            using var stream = new System.IO.MemoryStream();
            await content.CopyToAsync(stream, token).ConfigureAwait(false);
            return await Task.Run(() => TrackDecoder.Decode(stream.ToArray(), token), token).ConfigureAwait(false);
        }

        /// <summary>Wraps a decoded song preview as a source audio sample.</summary>
        /// <param name="owner">The scene owning this channel.</param>
        /// <param name="pcm">Interleaved stereo PCM from the selected track.</param>
        internal GodotAudioSample(Node owner, byte[] pcm)
        {
            Name = "Preview";
            SampleType = SFXSampleType.BGM;
            _stream = TrackDecoder.CreateStream(pcm);
            _player = new AudioStreamPlayer
            {
                Name = Name,
                Stream = _stream
            };
            owner.AddChild(_player);
            CanSeek = true;
            RefreshVolume();
        }

        /// <summary>Loads one of the note controller's existing sound files.</summary>
        /// <param name="owner">The scene node that owns this audio channel.</param>
        /// <param name="name">The file name selected by NoteAudioManager.</param>
        /// <exception cref="InvalidOperationException">The effect cannot be decoded as a WAV.</exception>
        internal GodotAudioSample(Node owner, string name)
        {
            Name = name;
            var file = FileSystem.File.Open(MajEnv.AssetsDirectory.Location + "/SFX/" + name);
            var bytes = file.ReadAllBytes();
            AudioStream? source = name.GetExtension() switch
            {
                "mp3" => AudioStreamMP3.LoadFromBuffer(bytes),
                "ogg" => AudioStreamOggVorbis.LoadFromBuffer(bytes),
                _ => AudioStreamWav.LoadFromBuffer(bytes)
            };
            _stream = source ?? throw new InvalidOperationException($"Could not decode sound effect {name}.");
            _player = new AudioStreamPlayer
            {
                Name = name.GetBaseName(),
                Stream = _stream
            };
            owner.AddChild(_player);
            CanSeek = true;
            SampleType = AudioManager.ClassifySfx(name, false, SFXSampleType.Tap);
            RefreshVolume();
        }

        /// <summary>Applies the original per-channel mixer settings.</summary>
        private void RefreshVolume()
        {
            Volume = AudioManager.GetSfxVolume(SampleType);
        }

        /// <inheritdoc/>
        public override bool IsEmpty => _isDisposed;

        /// <summary>Gets the current playback state.</summary>
        public override bool IsPlaying => _player.Playing;

        /// <summary>Gets or sets the channel gain before master volume.</summary>
        public override float Volume
        {
            get => _player.VolumeLinear;
            set => _player.VolumeLinear = value;
        }

        /// <summary>Gets or sets the playback rate of this sample.</summary>
        public override float Speed
        {
            get => _player.PitchScale;
            set => _player.PitchScale = value;
        }

        /// <summary>Gets or sets the playback position in seconds.</summary>
        public override double CurrentSec
        {
            get
            {
                RewindAfterEnd();
                return _player.Playing || _player.StreamPaused ? _player.GetPlaybackPosition() : _pendingSeek;
            }
            set
            {
                RewindAfterEnd();
                _pendingSeek = Math.Clamp((float)value, 0, (float)_stream.GetLength());
                if (_player.Playing)
                {
                    _player.Seek(_pendingSeek);
                }
            }
        }

        /// <summary>Gets the decoded sample duration.</summary>
        public override TimeSpan Length => TimeSpan.FromSeconds(_stream.GetLength());

        /// <summary>Gets or sets forward looping for this sample.</summary>
        public override bool IsLoop
        {
            get => _stream switch
            {
                AudioStreamWav wav => wav.LoopMode != AudioStreamWav.LoopModeEnum.Disabled,
                AudioStreamOggVorbis ogg => ogg.Loop,
                AudioStreamMP3 mp3 => mp3.Loop,
                _ => false
            };
            set
            {
                switch (_stream)
                {
                    case AudioStreamWav wav:
                        wav.LoopMode = value ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled;
                        break;
                    case AudioStreamOggVorbis ogg:
                        ogg.Loop = value;
                        break;
                    case AudioStreamMP3 mp3:
                        mp3.Loop = value;
                        break;
                }
            }
        }

        /// <summary>Returns a channel to its beginning once the sound has ended, as a Unity AudioSource does.</summary>
        private void RewindAfterEnd()
        {
            if (_isStarted && !_player.Playing && !_player.StreamPaused)
            {
                _isStarted = false;
                _pendingSeek = 0;
            }
        }

        /// <summary>Resumes or starts this channel.</summary>
        public override void Play()
        {
            RewindAfterEnd();
            _isStarted = true;
            if (_player.StreamPaused)
            {
                _player.StreamPaused = false;
            }
            else if (!_player.Playing)
            {
                _player.Play(_pendingSeek);
            }
        }

        /// <summary>Pauses playback without releasing the sample.</summary>
        public override void Pause()
        {
            _player.StreamPaused = true;
        }

        /// <summary>Stops the current sample.</summary>
        public override void Stop()
        {
            _pendingSeek = 0;
            _isStarted = false;
            _player.Stop();
            _player.StreamPaused = false;
        }

        /// <summary>Restarts the same channel, as in UnityAudioSample.PlayOneShot.</summary>
        public override void PlayOneShot()
        {
            _pendingSeek = 0;
            _isStarted = true;
            _player.Play();
        }

        /// <summary>Adjusts this channel's level.</summary>
        /// <param name="volume">Gain before master volume.</param>
        public override void SetVolume(float volume)
        {
            Volume = volume;
        }

        /// <summary>Detaches the sample and leaves node destruction to the scene tree.</summary>
        public override void Dispose()
        {
            if (SynchronizationContext.Current != PlayerSession.MainThread)
            {
                PlayerSession.MainThread.Post(_ => ReleasePlayer(), null);
                return;
            }
            ReleasePlayer();
        }

        /// <summary>Releases the native channel on its owning engine thread.</summary>
        private void ReleasePlayer()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            if (GodotObject.IsInstanceValid(_player))
            {
                _player.Stop();
                _player.Stream = null;
                if (_player.IsInsideTree())
                {
                    _player.QueueFree();
                }
            }
            _stream.Dispose();
        }

        /// <summary>Releases the main-thread audio resources synchronously.</summary>
        /// <returns>A completed operation after the stream has been detached.</returns>
        public override ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
