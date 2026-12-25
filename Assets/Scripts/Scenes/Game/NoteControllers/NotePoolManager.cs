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
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.Profiling;
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Controllers
{
    internal class NotePoolManager : MonoBehaviour
    {
        public ComponentState State { get; private set; } = ComponentState.Idle;

        NotePool<TapPoolingInfo, TapQueueInfo> tapPool;
        NotePool<HoldPoolingInfo, TapQueueInfo> holdPool;
        NotePool<TouchPoolingInfo, TouchQueueInfo> touchPool;
        NotePool<TouchHoldPoolingInfo, TouchQueueInfo> touchHoldPool;
        EachLinePool eachLinePool;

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

        INoteTimeProvider _noteTimeProvider;
        PooledList<TapPoolingInfo> _tapInfos = new();
        PooledList<HoldPoolingInfo> _holdInfos = new();
        PooledList<TouchPoolingInfo> _touchInfos = new();
        PooledList<TouchHoldPoolingInfo> _touchHoldInfos = new();
        PooledList<EachLinePoolingInfo> _eachLineInfos = new();
        void Awake()
        {
            Majdata<NotePoolManager>.Instance = this;
        }
        public void Init()
        {
            var noteLoader = Majdata<NoteLoader>.Instance!;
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
            State = ComponentState.Running;
        }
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
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnPreUpdate()
        {
            using (UnityProfiler.Create("NotePoolManager.PreUpdate"))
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
        [Il2CppSetOption(Option.NullChecks, false)]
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
        void OnDestroy()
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
            ReleaseTouchHoldBorders();
            eachLinePool?.Dispose();
            Majdata<NotePoolManager>.Free();
        }
        internal void Clear()
        {
            tapPool?.Dispose();
            holdPool?.Dispose();
            touchPool?.Dispose();
            touchHoldPool?.Dispose();
            ReleaseTouchHoldBorders();
            eachLinePool?.Dispose();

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

            _tapInfos.Clear();
            _holdInfos.Clear();
            _touchInfos.Clear();
            _touchHoldInfos.Clear();
            _eachLineInfos.Clear();
        }
    }
}
