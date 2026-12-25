using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.Rendering;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Skins;
using MajdataPlay.Scenes.View;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
#if !GODOT
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.Profiling;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Controllers
{
#if GODOT
    /// <summary>Connects the original note pools to the Godot playfield.</summary>
    internal sealed class NotePoolManager : IDisposable
    {
        /// <summary>Receives notes activated by the shared timing points.</summary>
        private readonly GodotPlayer.NotePlayback _playback;

        /// <summary>Connects the pool to the current song clock.</summary>
        /// <param name="playback">Owner of every active note view.</param>
        internal NotePoolManager(GodotPlayer.NotePlayback playback)
        {
            _playback = playback;
            _noteTimeProvider = playback;
        }
#else
    internal class NotePoolManager : MonoBehaviour
    {
#endif
        public ComponentState State { get; private set; } = ComponentState.Idle;

        NotePool<TapPoolingInfo, TapQueueInfo> tapPool = null!;
        NotePool<HoldPoolingInfo, TapQueueInfo> holdPool = null!;
        NotePool<TouchPoolingInfo, TouchQueueInfo> touchPool = null!;
        NotePool<TouchHoldPoolingInfo, TouchQueueInfo> touchHoldPool = null!;
        EachLinePool eachLinePool = null!;

#if !GODOT
        /// <summary>Keeps the chart's border resources alive between uses by pooled notes.</summary>
        private readonly List<(Sprite Sprite, RawSpriteResources.MeshEntry? Mesh, RawSpriteResources.MaterialEntry? Material)> _touchHoldBorders = new();

        [SerializeField]
        GameObject tapPrefab;
        [SerializeField]
        GameObject holdPrefab;
        [SerializeField]
        GameObject touchPrefab;
        [SerializeField]
        GameObject touchHoldPrefab;
        [SerializeField]
        GameObject eachLinePrefab;

#endif
        INoteTimeProvider _noteTimeProvider;
        PooledList<TapPoolingInfo> _tapInfos = new();
        PooledList<HoldPoolingInfo> _holdInfos = new();
        PooledList<TouchPoolingInfo> _touchInfos = new();
        PooledList<TouchHoldPoolingInfo> _touchHoldInfos = new();
        PooledList<EachLinePoolingInfo> _eachLineInfos = new();
#if GODOT
        /// <summary>Creates the configured per-category pools when the shared loader completes.</summary>
        /// <param name="noteLoader">Loader providing the chart presence flags.</param>
        internal void Init(NoteLoader noteLoader)
        {
#else
        void Awake()
        {
            Majdata<NotePoolManager>.Instance = this;
        }
        public void Init()
        {
            var noteLoader = Majdata<NoteLoader>.Instance!;
#endif
            var debugOptions = MajEnv.SystemSettings.Debug;
            var isHadTap = false;
            var isHadHold = false;
            var isHadTouch = false;
            var isHadTouchHold = false;
            var isHadEachLine = false;

            for (var i = 0; i < noteLoader.IsHasTap.Length; i++) 
            {
                isHadTap |= noteLoader.IsHasTap[i];
                isHadHold |= noteLoader.IsHasHold[i];
            }
            for (var i = 0; i < noteLoader.IsHasTouch.Length; i++)
            {
                isHadTouch |= noteLoader.IsHasTouch[i];
                isHadTouchHold |= noteLoader.IsHasTouchHold[i];
            }
            isHadEachLine = isHadTap || isHadHold;
            var tapPoolCapacity = isHadTap ? debugOptions.TapPoolCapacity : 0;
            var holdPoolCapacity = isHadHold ? debugOptions.HoldPoolCapacity : 0;
            var touchPoolCapacity = isHadTouch ? debugOptions.TouchPoolCapacity : 0;
            var touchHoldPoolCapacity = isHadTouchHold ? debugOptions.TouchHoldPoolCapacity : 0;
            var eachLinePoolCapacity = isHadEachLine ? debugOptions.EachLinePoolCapacity : 0;

#if GODOT
            var manager = _playback.Input;
            var tapSlots = manager._tapUpdater.Init(Math.Max(tapPoolCapacity, 0), _playback.CreateHead<TapDrop>);
            tapPool = new(tapSlots, _tapInfos.ToArray());
            var holdSlots = manager._holdUpdater.Init(Math.Max(holdPoolCapacity, 0), _playback.CreateHead<HoldDrop>);
            holdPool = new(holdSlots, _holdInfos.ToArray());
            var touchSlots = manager._touchUpdater.Init(Math.Max(touchPoolCapacity, 0), _playback.CreateHead<TouchDrop>);
            touchPool = new(touchSlots, _touchInfos.ToArray());
            var touchHoldSlots = manager._touchHoldUpdater.Init(Math.Max(touchHoldPoolCapacity, 0), _playback.CreateHead<TouchHoldDrop>);
            touchHoldPool = new(touchHoldSlots, _touchHoldInfos.ToArray());
            var eachLineSlots = manager._eachLineUpdater.Init(Math.Max(eachLinePoolCapacity, 0), () => new EachLineDrop(_playback));
            eachLinePool = new(eachLineSlots, _eachLineInfos.ToArray());
#else
            var tapParent = transform.GetChild(0);
            var holdParent = transform.GetChild(1);
            var touchParent = transform.GetChild(4);
            var touchHoldParent = transform.GetChild(5);
            var eachLineParent = transform.GetChild(6);
            
            tapPool = new(tapPrefab, tapParent, _tapInfos.ToArray(), Math.Max(tapPoolCapacity, 0));
            holdPool = new(holdPrefab, holdParent, _holdInfos.ToArray(), Math.Max(holdPoolCapacity, 0));
            touchPool = new(touchPrefab, touchParent, _touchInfos.ToArray(), Math.Max(touchPoolCapacity, 0));
            if (touchHoldPoolCapacity > 0 && _touchHoldInfos.Count > 0)
            {
                var border = touchHoldPrefab.GetComponentInChildren<RawSpriteRenderer>(true);
                PrepareTouchHoldBorders(border, MajInstances.SkinManager.GetTouchHoldSkin());
            }
            touchHoldPool = new(touchHoldPrefab, touchHoldParent, _touchHoldInfos.ToArray(), Math.Max(touchHoldPoolCapacity, 0));
            eachLinePool = new(eachLinePrefab, eachLineParent, _eachLineInfos.ToArray(), Math.Max(eachLinePoolCapacity, 0));
#endif
            State = ComponentState.Running;
        }
#if !GODOT
        /// <summary>Builds shared resources before the first TouchHold enables its border.</summary>
        /// <param name="border">The prefab renderer defining the mesh and material settings.</param>
        /// <param name="skin">The selected skin for this chart.</param>
        internal void PrepareTouchHoldBorders(RawSpriteRenderer border, TouchHoldSkin skin)
        {
            if (_touchHoldInfos.Count == 0)
            {
                return;
            }

            foreach (var info in _touchHoldInfos)
            {
                PrepareBorder(border, skin.GetBorder(info.IsBreak, info.IsMine));
            }
            PrepareBorder(border, skin.Off);
        }

        /// <summary>Retains one shared mesh and material per distinct border sprite.</summary>
        /// <param name="border">The source renderer, which remains unmodified.</param>
        /// <param name="sprite">The skin sprite to prepare, if available.</param>
        private void PrepareBorder(RawSpriteRenderer border, Sprite? sprite)
        {
            if (sprite == null)
            {
                return;
            }
            foreach (var entry in _touchHoldBorders)
            {
                if (entry.Sprite == sprite)
                {
                    return;
                }
            }

            var mesh = RawSpriteResources.AcquireMesh(sprite, border.FlipX, border.FlipY,
                border.DrawMode, border.Size, border.TileMode, border.AdaptiveModeThreshold);
            var material = RawSpriteResources.AcquireMaterial(border.SharedMaterial, sprite.texture);
            _touchHoldBorders.Add((sprite, mesh, material));
        }

        /// <summary>Releases only the pool's references, leaving live renderers intact.</summary>
        private void ReleaseTouchHoldBorders()
        {
            foreach (var entry in _touchHoldBorders)
            {
                RawSpriteResources.Release(entry.Mesh);
                RawSpriteResources.Release(entry.Material);
            }
            _touchHoldBorders.Clear();
        }

        void Start()
        {
            _noteTimeProvider = Majdata<INoteController>.Instance!;
        }
        [Il2CppSetOption(Option.NullChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnPreUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("NotePoolManager.PreUpdate"))
#endif
            {
                switch (State)
                {
                    case ComponentState.Idle:
                    case ComponentState.Scanning:
                    case ComponentState.Loading:
                    case ComponentState.Parsing:
                        return;
                }
                var currentSec = _noteTimeProvider.ThisFrameSec;
                tapPool.OnPreUpdate(currentSec);
                holdPool.OnPreUpdate(currentSec);
                touchPool.OnPreUpdate(currentSec);
                touchHoldPool.OnPreUpdate(currentSec);
                eachLinePool.OnPreUpdate(currentSec);
            }
        }
        public void AddTap(TapPoolingInfo tapInfo)
        {
            _tapInfos.Add(tapInfo);
        }
        public void AddHold(HoldPoolingInfo holdInfo)
        {
            _holdInfos.Add(holdInfo);
        }
        public void AddTouch(TouchPoolingInfo touchInfo)
        {
            _touchInfos.Add(touchInfo);
        }
        public void AddTouchHold(TouchHoldPoolingInfo touchHoldInfo)
        {
            _touchHoldInfos.Add(touchHoldInfo);
        }
        public void AddEachLine(EachLinePoolingInfo eachLineInfo)
        {
            _eachLineInfos.Add(eachLineInfo);
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Collect<TNote>(TNote endNote)
        {
            switch (endNote)
            {
                case TapDrop tap:
                    tapPool.Collect(tap);
                    break;
                case HoldDrop hold:
                    holdPool.Collect(hold);
                    break;
                case EachLineDrop eachLine:
                    eachLinePool.Collect(eachLine);
                    break;
                case TouchDrop touch:
                    touchPool.Collect(touch);
                    break;
                case TouchHoldDrop touchHold:
                    touchHoldPool.Collect(touchHold);
                    break;
            }
        }
#if GODOT
        /// <summary>Returns timing tables and pooled storage when the host leaves this chart.</summary>
        public void Dispose()
#else
        void OnDestroy()
#endif
        {
            _tapInfos.Dispose();
            _holdInfos.Dispose();
            _touchInfos.Dispose();
            _touchHoldInfos.Dispose();
            _eachLineInfos.Dispose();

            tapPool?.Dispose();
            holdPool?.Dispose();
            touchPool?.Dispose();
            touchHoldPool?.Dispose();
#if !GODOT
            ReleaseTouchHoldBorders();
#endif
            eachLinePool?.Dispose();
#if GODOT
            ReleaseSlots();
#else
            Majdata<NotePoolManager>.Free();
#endif
        }
#if GODOT
        /// <summary>Removes the callbacks previously attached to the five reusable pools.</summary>
        private void ReleaseSlots()
        {
            var manager = _playback.Input;
            manager._tapUpdater.Clear();
            manager._holdUpdater.Clear();
            manager._touchUpdater.Clear();
            manager._touchHoldUpdater.Clear();
            manager._eachLineUpdater.Clear();
            State = ComponentState.Idle;
        }
#endif
        internal void Clear()
        {
            tapPool?.Dispose();
            holdPool?.Dispose();
            touchPool?.Dispose();
            touchHoldPool?.Dispose();
#if !GODOT
            ReleaseTouchHoldBorders();
#endif
            eachLinePool?.Dispose();

#if GODOT
            ReleaseSlots();
#else
            for (var i = 0; i < transform.childCount; i++)
            {
                var child = transform.GetChild(i);
                var childCountInChild = child.childCount;
                for (var ii = 0; ii < childCountInChild; ii++)
                {
                    var childInChild = child.GetChild(ii);
                    Destroy(childInChild.gameObject);
                }
            }

#endif
            _tapInfos.Clear();
            _holdInfos.Clear();
            _touchInfos.Clear();
            _touchHoldInfos.Clear();
            _eachLineInfos.Clear();
        }
    }
}
