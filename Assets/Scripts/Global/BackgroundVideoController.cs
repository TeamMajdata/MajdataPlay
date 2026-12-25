using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.FFmpeg;
using UnityEngine;
using UnityEngine.Serialization;
#nullable enable
namespace MajdataPlay
{
    [DontDestroyOnLoad]
    public sealed class BackgroundVideoController : MajComponent
    {
        [SerializeField]
        private FFmpegVideoPlayer _videoPlayer = null!;
        // 背景保留普通 SpriteRenderer 绘制：不透明队列先画背景，再由 MRP 绘制 Live2D。
        // 显示/隐藏通过下面的 layer 切换完成，不再随场景切换接入 Cubism 合成 RT。
        [SerializeField]
        private SpriteRenderer _videoRenderer = null!;

#if !UNITY_OPENHARMONY || UNITY_EDITOR
        protected override void Awake()
        {
            base.Awake();
            Majdata<BackgroundVideoController>.SetAsSingleton(this);
            if (_videoPlayer == null || _videoRenderer == null)
            {
                MajDebug.LogError("Global background video references are not configured.");
            }
        }

        private void Start()
        {
            UniTask.Void(async () =>
            {
                while (!MajInstances.GameManager.IsInited)
                {
                    await UniTask.Yield();
                }
                await _videoPlayer.PrepareAsync();
                _videoPlayer.Play();
            });
        }

        public void Pause()
        {
            _videoPlayer.Pause();
        }

        public void Play()
        {
            _videoPlayer.Play();
        }

        public void Stop()
        {
            _videoPlayer.Stop();
        }

        public void Hide()
        {
            Pause();
            _videoRenderer.enabled = false;
        }

        public void Show()
        {
            _videoRenderer.enabled = true;
            Play();
        }
#else
        // FFmpeg has no OpenHarmony library. Without a video the renderer would show its placeholder sprite, so it stays hidden.
        protected override void Awake()
        {
            base.Awake();
            Majdata<BackgroundVideoController>.SetAsSingleton(this);
            _videoRenderer.enabled = false;
        }

        public void Pause()
        {
        }

        public void Play()
        {
        }

        public void Stop()
        {
        }

        public void Hide()
        {
        }

        public void Show()
        {
        }
#endif
    }
}
