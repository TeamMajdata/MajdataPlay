using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
#if GODOT
using MajdataPlay.GodotPlayer;
using Color = MajdataPlay.GodotPlayer.LedColor;
#else
using MajdataPlay.Threading;
#endif
using MajdataPlay.Utils;
using ManagedBass;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
#if !GODOT
using UnityEngine;
#endif

namespace MajdataPlay.Scenes.List
{
#nullable enable
#if GODOT
    /// <summary>Plays the shared demo schedule on the exported preview node.</summary>
    internal sealed class PreviewSoundPlayer : IDisposable
    {
        /// <summary>Owner of the current source preview.</summary>
        private readonly Godot.Node _owner;

        /// <summary>The mixer channel to detach immediately on scene exit.</summary>
        private AudioSampleWrap? _active;

        /// <summary>Attaches to the List scene's original preview object.</summary>
        /// <param name="owner">The converted PreviewPlayer.</param>
        internal PreviewSoundPlayer(Godot.Node owner)
        {
            _owner = owner;
        }
#else
    public class PreviewSoundPlayer : MonoBehaviour
    {
#endif
        ISongDetail? _currentPreviewSong = null;
        bool _isPreviewPlaying = false;
        int _previewVersion = 0;

        public bool IsPreviewPending(ISongDetail info)
        {
            return ReferenceEquals(_currentPreviewSong, info);
        }

        public bool IsPreviewPlaying(ISongDetail info)
        {
            return ReferenceEquals(_currentPreviewSong, info) && _isPreviewPlaying;
        }

#if GODOT
        /// <summary>Starts a cancellable preview with the source selection delay.</summary>
        /// <param name="info">Selected song.</param>
        /// <param name="loadDelayMS">Delay before decoding a stable selection.</param>
        /// <param name="token">Cancelled on song change or scene exit.</param>
        /// <returns>The pending playback lifetime.</returns>
        public Task PlayPreviewSound(ISongDetail info, int loadDelayMS = 1000, CancellationToken token = default)
#else
        public void PlayPreviewSound(ISongDetail info, int loadDelayMS = 1000, CancellationToken token = default)
#endif
        {
            _currentPreviewSong = info;
            _isPreviewPlaying = false;
            var previewVersion = ++_previewVersion;
#if !GODOT || GODOT_PC
            CabinetLed.SetButtonLight(Color.green, 3);
            CabinetLed.SetCabinetLight(1.0f);
#endif
#if GODOT
            ReleasePreview();
            return PlayPreviewAsync(info, loadDelayMS, token, previewVersion);
#else
            ListManager.AllBackgroundTasks.Add(PlayPreviewAsync(info, loadDelayMS, token, previewVersion)
                                               .Register($"[{nameof(PreviewSoundPlayer)}]Load song preview"));
#endif
        }
        async Task PlayPreviewAsync(ISongDetail info, int loadDelayMS, CancellationToken token, int previewVersion)
        {
            var selectSound = MajInstances.AudioManager.GetSFX("bgm_select.mp3");
            AudioSampleWrap? previewSample = null;
#if (UNITY_ANDROID || GODOT_ANDROID) && !UNITY_EDITOR
            var requested = MajDebug.MinLogLevel == LogLevel.Debug ? InputClock.Now : 0;
            var stage = "delay";
#endif
            try
            {
                selectSound.SetVolume(MajEnv.UserSettings.Volume.BGM);
#if !GODOT
                await UniTask.SwitchToThreadPool();
#endif
                await Task.Delay(loadDelayMS, cancellationToken: token);

#if (UNITY_ANDROID || GODOT_ANDROID) && !UNITY_EDITOR
                stage = "chart";
#endif
                var simaiChart = await info.GetMaidataAsync(token: token);
#if (UNITY_ANDROID || GODOT_ANDROID) && !UNITY_EDITOR
                stage = "load";
#endif
#if GODOT
                if (AudioManager.UsesGodotMixer)
                {
                    var path = info.TrackPath;
                    if (string.IsNullOrEmpty(path) && info is OnlineSongDetail online)
                    {
                        previewSample = await GodotAudioSample.LoadAsync(_owner, online.PreviewSource, token);
                    }
                    else
                    {
                        previewSample = await GodotAudioSample.LoadAsync(_owner, path, token);
                    }
                }
                else
                {
                    previewSample = await info.GetPreviewAudioTrackAsync(token: token).AsTask();
                }
                token.ThrowIfCancellationRequested();
                if (_previewVersion != previewVersion || !ReferenceEquals(_currentPreviewSong, info))
                {
                    return;
                }
                _active = previewSample;
#else
                previewSample = await info.GetPreviewAudioTrackAsync(token: token);
#endif

                var previewOffsetSec = -1f;
                var previewLengthSec = -1f;
                if (previewSample is null || previewSample.IsEmpty)
                {
                    throw new InvalidAudioTrackException("Failed to decode audio track", string.Empty);
                }
                for (var i = 0; i < simaiChart.Commands.Count; i++)
                {
                    var command = simaiChart.Commands[i];
                    switch(command.Prefix)
                    {
                        case "demo_seek":
                            if (float.TryParse(command.Value, out var offsetSec))
                            {
                                if(previewOffsetSec != -1)
                                {
                                    MajDebug.LogWarning($"Multiple \"&demo_seek\" commands found. Previous value: {previewOffsetSec}, new value: {offsetSec}. Ignored.");
                                }
                                else if(offsetSec < 0)
                                {
                                    MajDebug.LogWarning($"Invalid \"&demo_seek\" value: {offsetSec}. Value must be non-negative. Ignored.");
                                }
                                else
                                {
                                    previewOffsetSec = offsetSec;
                                }
                            }
                            else
                            {
                                MajDebug.LogWarning($"Failed to parse \"&demo_seek\" value: {command.Value}");
                            }
                            break;
                        case "demo_len":
                            if (float.TryParse(command.Value, out var lenSec))
                            {
                                if (previewLengthSec != -1)
                                {
                                    MajDebug.LogWarning($"Multiple \"&demo_len\" commands found. Previous value: {previewOffsetSec}, new value: {lenSec}, ignored");
                                }
                                else if (lenSec <= 0)
                                {
                                    MajDebug.LogWarning($"Invalid \"&demo_len\" value: {lenSec}. Value must be positive. Ignored.");
                                }
                                else
                                {
                                    previewLengthSec = lenSec;
                                }
                            }
                            else
                            {
                                MajDebug.LogWarning($"Failed to parse \"&demo_len\" value: {command.Value}");
                            }
                            break;
                    }
                }
                if(previewOffsetSec == -1)
                {
                    previewOffsetSec = 0;
                }
                else
                {
                    if(previewOffsetSec >= (float)previewSample.Length.TotalSeconds)
                    {
                        previewOffsetSec = 0;
                    }    
                }
                if (previewLengthSec == -1)
                {
                    previewLengthSec = (float)previewSample.Length.TotalSeconds;
                }
                else
                {
                    previewLengthSec = Math.Min(previewLengthSec, (float)previewSample.Length.TotalSeconds - previewOffsetSec);
                    previewLengthSec = Math.Max(0, previewLengthSec);
                }
                MajDebug.LogDebug($"Playing preview song\nOffset: {previewOffsetSec}s\nLength: {previewLengthSec}s");
                previewSample.SetVolume(MajEnv.UserSettings.Volume.BGM);
                //set sample.CurrentSec Not implmented
                previewSample.IsLoop = true;
                if(previewSample.CanSeek)
                {
                    previewSample.CurrentSec = previewOffsetSec;
                }
                else
                {
                    previewSample.Stop();
                }
                previewSample.Speed = 1.0f;
                if (_previewVersion != previewVersion || !ReferenceEquals(_currentPreviewSong, info))
                {
                    return;
                }
                previewSample.Play();
#if (UNITY_ANDROID || GODOT_ANDROID) && !UNITY_EDITOR
                stage = "playing";
#endif
                _isPreviewPlaying = true;
                token.ThrowIfCancellationRequested();
#if GODOT
                await Task.Delay(500, token);
#else
                await UniTask.Delay(500, cancellationToken: token, cancelImmediately: true);
#endif
                token.ThrowIfCancellationRequested();
                for (var i = 1f; i > 0; i = i - 0.2f)
                {
                    token.ThrowIfCancellationRequested();
                    selectSound.Volume = i * MajEnv.UserSettings.Volume.BGM;
#if GODOT
                    await Task.Delay(100, token);
#else
                    await UniTask.Delay(100, cancellationToken: token, cancelImmediately: true);
#endif
                }
                while (true)
                {
                    if(previewSample.CanSeek)
                    {
                        var currentSec = previewSample.CurrentSec;
                        if (previewLengthSec != 0)
                        {
                            if (currentSec - (previewOffsetSec + previewLengthSec) > -0.5f)
                            {
                                for (var i = 1f; i > 0; i = i - 0.2f)
                                {
                                    token.ThrowIfCancellationRequested();
                                    previewSample.Volume = i * MajEnv.UserSettings.Volume.BGM;
#if GODOT
                                    await Task.Delay(100, token);
#else
                                    await UniTask.Delay(100, cancellationToken: token, cancelImmediately: true);
#endif
                                }
                                previewSample.Pause();
#if GODOT
                                await Task.Delay(1000, token);
#else
                                await UniTask.Delay(1000, cancellationToken: token, cancelImmediately: true);
#endif
                                previewSample.Volume = MajEnv.UserSettings.Volume.BGM;
                                previewSample.CurrentSec = previewOffsetSec;
                                previewSample.Play();
                            }
                        }
                    }
                    previewSample.Volume = MajEnv.UserSettings.Volume.BGM;
#if GODOT
                    token.ThrowIfCancellationRequested();
                    await _owner.ToSignal(_owner.GetTree(), Godot.SceneTree.SignalName.ProcessFrame);
                    token.ThrowIfCancellationRequested();
#else
                    await UniTask.Yield(token, cancelImmediately: true);
#endif
                }
            }
            finally
            {
                if (_previewVersion == previewVersion && ReferenceEquals(_currentPreviewSong, info))
                {
                    _currentPreviewSong = null;
                    _isPreviewPlaying = false;
                }
                if (previewSample is not null && !previewSample.IsEmpty)
                {
#if GODOT
                    if (_previewVersion == previewVersion && ReferenceEquals(_active, previewSample))
                    {
                        ReleasePreview();
                    }
                    else if (previewSample is GodotAudioSample)
                    {
                        previewSample.Dispose();
                    }
#else
                    previewSample.Pause();
                    previewSample.IsLoop = false;
#endif
                }
#if (UNITY_ANDROID || GODOT_ANDROID) && !UNITY_EDITOR
                if (requested != 0)
                {
                    MajDebug.LogDebug("Audio", $"[SyncTrace] preview song={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(info):X8} " +
                        $"request={previewVersion} stage={stage} loaded={previewSample is not null} cancelled={token.IsCancellationRequested} " +
                        $"stale={_previewVersion != previewVersion} elapsedMs={InputClock.SecondsBetween(requested, InputClock.Now) * 1000:F1}");
                }
#endif
            }
        }
#if GODOT
        /// <summary>Stops cached BASS previews and releases scene-owned engine streams.</summary>
        private void ReleasePreview()
        {
            var sample = _active;
            _active = null;
            if (sample is GodotAudioSample)
            {
                sample.Dispose();
            }
            else if (sample != null && !sample.IsEmpty)
            {
                sample.Pause();
                sample.IsLoop = false;
            }
        }

        /// <summary>Releases the preview and restores the original selection music level.</summary>
        public void Dispose()
        {
            Stop();
        }

        /// <summary>Stops this selection without retiring the converted preview owner.</summary>
        internal void Stop()
        {
            _previewVersion++;
            _currentPreviewSong = null;
            _isPreviewPlaying = false;
            ReleasePreview();
#else
        private void OnDestroy()
        {
#endif
            var selectSound = MajInstances.AudioManager.GetSFX("bgm_select.mp3");
            selectSound.SetVolume(MajEnv.UserSettings.Volume.BGM);
        }
    }
}
