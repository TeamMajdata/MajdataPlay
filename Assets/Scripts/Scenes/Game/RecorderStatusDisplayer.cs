using MajdataPlay.Recording;
#if GODOT
using Godot;
using Sprite = Godot.Texture2D;
#else
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game
{
#if GODOT
    /// <summary>Maps the status renderer to its converted Unity sprites.</summary>
    internal sealed class RecorderStatusDisplayer
    {
        /// <summary>Inactive or inaccessible recorder.</summary>
        private readonly Sprite _notReady;

        /// <summary>Connected, idle recorder.</summary>
        private readonly Sprite _ready;

        /// <summary>Ongoing recording.</summary>
        private readonly Sprite _recording;

        /// <summary>Converted sprite rectangle.</summary>
        private readonly TextureRect _renderer;

        /// <summary>Binds the component to the original recording indicator.</summary>
        /// <param name="renderer">Converted renderer with the three referenced sprites.</param>
        internal RecorderStatusDisplayer(TextureRect renderer)
        {
            _renderer = renderer;
            _notReady = renderer.GetMeta("notReady").As<Texture2D>();
            _ready = renderer.GetMeta("ready").As<Texture2D>();
            _recording = renderer.GetMeta("recording").As<Texture2D>();
            _renderer.Visible = Recorder.IsEnabled;
            OnLateUpdate();
        }
#else
    internal class RecorderStatusDisplayer : MajComponent
    {
        [SerializeField]
        Sprite _notReady;
        [SerializeField]
        Sprite _ready;
        [SerializeField]
        Sprite _recording;

        SpriteRenderer _renderer;

        protected override void Awake()
        {
            base.Awake();
            Majdata<RecorderStatusDisplayer>.Instance = this;
            _renderer = GetComponent<SpriteRenderer>();
            if (!Recorder.IsEnabled)
            {
                SetActive(false);
                gameObject.layer = MajEnv.HIDDEN_LAYER;
            }
        }
#endif

        /// <summary>Changes the icon only when the recorder state changes.</summary>
        /// <param name="image">The selected source sprite.</param>
        private void Display(Sprite image)
        {
#if GODOT
            if (_renderer.Texture != image)
            {
                _renderer.Texture = image;
            }
#else
            _renderer.sprite = image;
#endif
        }

        /// <summary>Displays the current connection and recording status.</summary>
        internal void OnLateUpdate()
        {
            if (!Recorder.IsEnabled)
            {
                return;
            }
            if (Recorder.IsRecording)
            {
                Display(_recording);
            }
            else if (Recorder.IsConnected && !Recorder.IsSaving)
            {
                Display(_ready);
            }
            else
            {
                Display(_notReady);
            }
        }
#if !GODOT
        void OnDestroy()
        {
            Majdata<RecorderStatusDisplayer>.Free();
        }
#endif
    }
}
