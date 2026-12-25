using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.Game.Notes;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using System;
#if GODOT
using Mathf = Godot.Mathf;
#else
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.U2D;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
#if GODOT
    /// <summary>Feeds each-line visibility, scale and lifetime into the shared Godot canvas.</summary>
    internal sealed class EachLineDrop : IPoolableNote<EachLinePoolingInfo, NoteQueueInfo>
    {
        /// <summary>Receives guides active on the current chart.</summary>
        private readonly GodotPlayer.NotePlayback _playback;

        /// <summary>Gets the original guide visibility.</summary>
        internal RendererStatus RendererState { get; private set; }

        /// <summary>Gets the original skin region of the selected curve.</summary>
        internal Godot.Texture2D? Sprite { get; private set; }

        /// <summary>Gets its angle on the Y-down canvas, in radians.</summary>
        internal float Angle { get; private set; }

        /// <summary>Gets the uniform sprite scale in playfield units.</summary>
        internal float Scale { get; private set; }

        /// <summary>Connects one reusable guide to its owner.</summary>
        /// <param name="playback">Active chart whose pool owns the guide.</param>
        internal EachLineDrop(GodotPlayer.NotePlayback playback)
        {
            _playback = playback;
            _poolManager = playback.Pools;
            _noteAppearRate = MajEnv.UserSettings.Game.NoteAppearRate;
        }
#else
    [Il2CppSetOption(Option.NullChecks, false)]
    [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
    internal class EachLineDrop : MajComponent, IPoolableNote<EachLinePoolingInfo, NoteQueueInfo>, IStateful<NoteStatus>, IRendererContainer
    {
        public RendererStatus RendererState
        {
            get => _rendererState;
            set
            {
                if (State < NoteStatus.Inited)
                {
                    return;
                }
                switch (value)
                {
                    case RendererStatus.Off:
                        _sr.enabled = false;
                        break;
                    case RendererStatus.On:
                        _sr.enabled = true;
                        break;
                }
            }
        }
#endif
        public NoteStatus State { get; set; } = NoteStatus.Start;
        public bool IsDestroyed => State == NoteStatus.End;
        public NoteQueueInfo QueueInfo => TapQueueInfo.Default;
        public bool IsInitialized => State >= NoteStatus.Inited;

        public float timing;
        public int startPosition = 1;
        public int curvLength = 1;
        public float speed = 1;
        float _noteAppearRate = 0.265f;
        
#if GODOT
        /// <summary>Pool that owns this guide.</summary>
        private readonly NotePoolManager _poolManager;

        /// <summary>Source binding for the two endpoints.</summary>
        private IEachLineDistanceProvider _distanceProvider = null!;
#else
        SpriteRenderer _sr;
        UserSetting _userSetting = new();
        INoteController _noteController;
        NotePoolManager _poolManager;

        IEachLineDistanceProvider _distanceProvider;
        
        static Sprite[] _curvSprites = Array.Empty<Sprite>();
        static bool _isCurvSpritesInited = false;

        protected override void Awake()
        {
            base.Awake();
            _noteController = Majdata<INoteController>.Instance!;
            _poolManager = FindObjectOfType<NotePoolManager>();
            _userSetting = MajEnv.UserSettings;
            _noteAppearRate = _userSetting.Game.NoteAppearRate;
            _sr = gameObject.GetComponent<SpriteRenderer>();
            _sr.sprite = null!;
            RendererState = RendererStatus.Off;
            _sr.enabled = false;
            GameObject.layer = MajEnv.HIDDEN_LAYER;
            Active = true;
            if (!_isCurvSpritesInited)
            {
                _curvSprites = new Sprite[4];
                var skin = MajInstances.SkinManager.GetEachLineSkin();
                skin.EachGuideLines.CopyTo(_curvSprites);
                _isCurvSpritesInited = true;
            }
        }
#endif
        public void Init(EachLinePoolingInfo poolingInfo)
        {
            if (State >= NoteStatus.Inited && State < NoteStatus.End)
            {
                return;
            }
            startPosition = poolingInfo.StartPos;
            timing = poolingInfo.Timing;
            speed = poolingInfo.Speed;
            curvLength = poolingInfo.CurvLength;
#if GODOT
            Scale = 1.225f / 4.8f;
            Sprite = MajInstances.SkinManager.SelectedSkin.EachLines[curvLength - 1];
            Angle = (startPosition - 1) * Mathf.Pi / 4;
            _playback.Activate(this);
#else
            _sr.sprite = _curvSprites[curvLength - 1];
            Transform.localScale = new Vector3(1.225f / 4.8f, 1.225f / 4.8f, 1f);
            Transform.rotation = Quaternion.Euler(0, 0, -45f * (startPosition - 1));
            NoteHelper.Sorting.Apply(_sr, NoteHelper.Sorting.NoteLayer.TapLines, 100);
#endif
            State = NoteStatus.Inited;
            RendererState = RendererStatus.Off;
            _distanceProvider = poolingInfo.DistanceProvider;
        }
        public void End()
        {
            State = NoteStatus.End;
            RendererState = RendererStatus.Off;
#if !GODOT
            GameObject.layer = MajEnv.HIDDEN_LAYER;
#endif
            _distanceProvider = null!;
            _poolManager.Collect(this);
        }
#if !GODOT
        [OnLateUpdate]
#endif
        internal void OnLateUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("EachLineDrop.OnLateUpdate"))
#endif
            {
                if (State < NoteStatus.Inited || IsDestroyed)
                {
                    return;
                }
                if(_distanceProvider.IsAnyNoteEnded)
                {
                    End();
                    return;
                }
                var distance = _distanceProvider.Distance;
                var scaleRate = _noteAppearRate;
                var destScale = (distance * scaleRate) + (1 - (scaleRate * 1.225f));
                var lineScale = Mathf.Abs(distance / 4.8f);

                switch (State)
                {
                    case NoteStatus.Inited:
                        if (destScale >= 0f)
                        {
                            RendererState = RendererStatus.Off;

                            State = NoteStatus.Scaling;
                            goto case NoteStatus.Scaling;
                        }
                        return;
                    case NoteStatus.Scaling:
                        if (destScale > 0.3f)
                        {
                            RendererState = RendererStatus.On;
#if !GODOT
                            GameObject.layer = MajEnv.DEFAULT_LAYER;
#endif
                        }
                        if (distance < 1.225f)
                        {
#if GODOT
                            Scale = 1.225f / 4.8f;
#else
                            Transform.localScale = new Vector3(1.225f / 4.8f, 1.225f / 4.8f, 1f);
#endif
                        }
                        else
                        {
                            State = NoteStatus.Running;
                            goto case NoteStatus.Running;
                        }
                        break;
                    case NoteStatus.Running:
#if GODOT
                        Scale = lineScale;
#else
                        Transform.localScale = new Vector3(lineScale, lineScale, 1f);
#endif
                        break;
                }
            }
        }
#if !GODOT
        void OnDestroy()
        {
            Active = false;
            if(_isCurvSpritesInited)
            {
                _curvSprites = Array.Empty<Sprite>();
                _isCurvSpritesInited = false;
            }
        }
        RendererStatus _rendererState = RendererStatus.Off;
#endif
    }
}
