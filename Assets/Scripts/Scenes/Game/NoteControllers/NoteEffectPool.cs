using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Utils;
using System;
using System.Runtime.CompilerServices;
#if !GODOT
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Serialization;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Controllers
{
#if GODOT
    /// <summary>Original hold and touch-hold slots projected onto the Godot playfield.</summary>
    internal sealed class NoteEffectPool : IDisposable
#else
    public sealed class NoteEffectPool : MonoBehaviour
#endif
    {
        private bool _isInited = false;

#if !GODOT
        [SerializeField]
        [FormerlySerializedAs("tapEffectPrefab")]
        private GameObject _tapEffectPrefab;

        [SerializeField]
        [FormerlySerializedAs("touchHoldEffectPrefab")]
        private GameObject _touchHoldEffectPrefab;

        [SerializeField]
        [FormerlySerializedAs("touchEffectPrefab")]
        private GameObject _touchEffectPrefab;

        [SerializeField]
        [FormerlySerializedAs("holdEffectPrefab")]
        private GameObject _holdEffectPrefab;

        [SerializeField]
        [FormerlySerializedAs("_touchFeedbackEffectPrefab")]
        private GameObject _touchFeedbackEffectPrefab;

        private TapEffectDisplayer[] _tapJudgeEffects = new TapEffectDisplayer[8];
        private TouchHoldEffectDisplayer[] _touchHoldJudgeEffects = new TouchHoldEffectDisplayer[33];
        private TouchEffectDisplayer[] _touchJudgeEffects = new TouchEffectDisplayer[33];

#endif
        private HoldEffectDisplayer[] _holdEffects = new HoldEffectDisplayer[8];
        private HoldEffectDisplayer[] _touchHoldEffects = new HoldEffectDisplayer[33];

#if !GODOT
        private TouchFeedbackDisplayer[] _touchFeedbackEffects = new TouchFeedbackDisplayer[33];

        private PooledArray<TapEffectDisplayer> _rentedArrayForGeneratedTapEffectDisplayers = default;
#endif
        private PooledArray<HoldEffectDisplayer> _rentedArrayForGeneratedHoldEffectDisplayers = default;
#if !GODOT
        private PooledArray<TouchEffectDisplayer> _rentedArrayForGeneratedTouchEffectDisplayers = default;

        private ReadOnlyMemory<TapEffectDisplayer> _generatedTapEffectDisplayers = Array.Empty<TapEffectDisplayer>();
#endif
        private ReadOnlyMemory<HoldEffectDisplayer> _generatedHoldEffectDisplayers = Array.Empty<HoldEffectDisplayer>();
#if GODOT
        /// <summary>Gets the displayers rented for the current chart.</summary>
        internal ReadOnlySpan<HoldEffectDisplayer> Holding => _generatedHoldEffectDisplayers.Span;
#else
        private ReadOnlyMemory<TouchEffectDisplayer> _generatedTouchEffectDisplayers = Array.Empty<TouchEffectDisplayer>();

        private GamePlayManager _gpManager;

        private FireworkDisplayer _fireworkDisplayer;

        private void Awake()
        {
            Majdata<NoteEffectPool>.Instance = this;
        }
        private void Start()
        {
            _fireworkDisplayer = Majdata<FireworkDisplayer>.Instance!;
        }
#endif
        internal void Reset()
        {
            // Keys and sensors the chart never uses have no effect displayer, so their slots are null.
#if !GODOT
            foreach (var effect in _tapJudgeEffects)
            {
                if (effect != null)
                {
                    effect.Reset();
                }
            }
            foreach (var effect in _touchHoldJudgeEffects)
            {
                if (effect != null)
                {
                    effect.Reset();
                }
            }
            foreach (var effect in _touchJudgeEffects)
            {
                if (effect != null)
                {
                    effect.Reset();
                }
            }
#endif
            foreach (var effect in _holdEffects)
            {
                if (effect != null)
                {
                    effect.Reset();
                }
            }
            foreach (var effect in _touchHoldEffects)
            {
                if (effect != null)
                {
                    effect.Reset();
                }
            }
        }

#if GODOT
        /// <summary>Releases the original hold pool at the chart boundary.</summary>
        public void Dispose()
        {
            _isInited = false;
            _generatedHoldEffectDisplayers = ReadOnlyMemory<HoldEffectDisplayer>.Empty;
#else
        private void OnDestroy()
        {
            Majdata<NoteEffectPool>.Free();
            _rentedArrayForGeneratedTapEffectDisplayers.Dispose();
            _rentedArrayForGeneratedTouchEffectDisplayers.Dispose();
#endif
            _rentedArrayForGeneratedHoldEffectDisplayers.Dispose();
        }
#if GODOT
        /// <summary>Allocates the same active sensor and ring slots as the source effect manager.</summary>
        /// <param name="noteLoader">Source loader that prepared the current chart.</param>
        internal void Init(NoteLoader noteLoader)
#else
        internal void Init()
#endif
        {
            if(_isInited)
            {
                return;
            }
            _isInited = false;
#if !GODOT
            using var generatedTapEffectDisplayers = new PooledList<TapEffectDisplayer>();
#endif
            using var generatedHoldEffectDisplayers = new PooledList<HoldEffectDisplayer>();
#if !GODOT
            using var generatedTouchEffectDisplayers = new PooledList<TouchEffectDisplayer>();
            var tapParent = transform.GetChild(0);
            var touchParent = transform.GetChild(1);
            var touchHoldParent = transform.GetChild(2);
            var touchFeedbackParent = transform.GetChild(3);

            _gpManager = Majdata<GamePlayManager>.Instance!;
            var noteLoader = Majdata<NoteLoader>.Instance!;
            var isHasTap = noteLoader.IsHasTap;
#endif
            var isHasHold = noteLoader.IsHasHold;
#if !GODOT
            var isHasTouch = noteLoader.IsHasTouch;
#endif
            var isHasTouchHold = noteLoader.IsHasTouchHold;
            // Judge Effect
#if !GODOT
            for (var i = 0; i < 8; i++)
            {
                if (!isHasTap[i])
                {
                    continue;
                }
                var rotation = Quaternion.Euler(0, 0, -22.5f + -45f * i);
                var obj = Instantiate(_tapEffectPrefab, tapParent);
                obj.name = $"TapEffect_{i + 1}";
                obj.transform.rotation = rotation;
                if (_gpManager != null && _gpManager.IsClassicMode)
                {
                    obj.transform.GetChild(0).localScale = new Vector3(1.4f, 1.4f, 1f);
                }
                var displayer = obj.GetComponent<TapEffectDisplayer>();
                displayer.DistanceRatio = MajEnv.UserSettings.Judge.OuterJudgeDistance;
                displayer.ResetAll();
                _tapJudgeEffects[i] = displayer;
                generatedTapEffectDisplayers.Add(displayer);
            }
            for (var i = 0; i < 33; i++)
            {
                if (!isHasTouch[i])
                {
                    continue;
                }
                var sensorPos = (SensorArea)i;
                var obj = Instantiate(_touchEffectPrefab, touchParent);
                var displayer = obj.GetComponent<TouchEffectDisplayer>();
                displayer.DistanceRatio = MajEnv.UserSettings.Judge.InnerJudgeDistance;
                obj.name = $"TouchEffect_{sensorPos}";
                displayer.SensorPos = sensorPos;
                displayer.ResetAll();
                _touchJudgeEffects[i] = displayer;    
                generatedTouchEffectDisplayers.Add(displayer);
            }
#endif
            // Hold Effect
            for (var i = 0; i < 8; i++)
            {
                if (!isHasHold[i])
                {
                    continue;
                }
#if !GODOT
                var obj = Instantiate(_holdEffectPrefab, tapParent);
                obj.name = $"HoldEffect_{i + 1}";
#endif
                var position = NoteHelper.GetTapPosition(i + 1, 4.8f);
#if GODOT
                var displayer = new HoldEffectDisplayer();
#else
                var displayer = obj.GetComponent<HoldEffectDisplayer>();
#endif
                displayer.Position = position;
                displayer.Reset();
                _holdEffects[i] = displayer;
                generatedHoldEffectDisplayers.Add(displayer);
            }
            for (var i = 0; i < 33; i++)
            {
                if (!isHasTouchHold[i])
                {
                    continue;
                }
                var sensorPos = (SensorArea)i;
#if !GODOT
                var obj = Instantiate(_holdEffectPrefab, touchHoldParent);
                obj.name = $"TouchHold_HoldingEffect_{sensorPos}";
#endif
                var position = NoteHelper.GetTouchAreaPosition(sensorPos);
#if GODOT
                var displayer = new HoldEffectDisplayer();
#else
                var displayer = obj.GetComponent<HoldEffectDisplayer>();
#endif
                displayer.Position = position;
                displayer.Reset();
                _touchHoldEffects[i] = displayer;

#if !GODOT
                var obj4Hold = Instantiate(_touchHoldEffectPrefab, touchHoldParent);
                var distance = NoteHelper.GetTouchAreaDistance(sensorPos.GetGroup());
                var position2 = Vector3.zero;
                position2.y += distance;
                var rotation = NoteHelper.GetTouchRoation(NoteHelper.GetTouchAreaPosition(sensorPos), sensorPos);
                var displayer4Hold = obj4Hold.GetComponent<TouchHoldEffectDisplayer>();
                obj4Hold.transform.rotation = rotation;
                displayer4Hold.DistanceRatio = MajEnv.UserSettings.Judge.InnerJudgeDistance;
                displayer4Hold.LocalPosition = position2;
                obj4Hold.name = $"TouchHoldEffect_{sensorPos}";
                displayer4Hold.ResetAll();
                _touchHoldJudgeEffects[i] = displayer4Hold;
                generatedTapEffectDisplayers.Add(displayer4Hold);
#endif
                generatedHoldEffectDisplayers.Add(displayer);
            }
            // Touch Feedback Effect
#if !GODOT
            for (var i = 0; i < 33; i++)
            {
                var pos = (SensorArea)i;
                var obj = Instantiate(_touchFeedbackEffectPrefab, touchFeedbackParent);
                obj.name = $"{pos}";
                if (pos < SensorArea.B1)
                {
                    var position = NoteHelper.GetTapPosition(i + 1, 4.8f);
                    NoteHelper.Sorting.SetPosition(obj.transform, position);
                }
                else
                {
                    var position = NoteHelper.GetTouchAreaPosition(pos);
                    NoteHelper.Sorting.SetPosition(obj.transform, position);
                }
                var displayer = obj.GetComponent<TouchFeedbackDisplayer>();
                displayer.Reset();
                obj.transform.localScale = new Vector3(0.5f, 0.5f, 1);
                _touchFeedbackEffects[i] = displayer;
            }
            _rentedArrayForGeneratedTapEffectDisplayers = Pool<TapEffectDisplayer>.Rent(generatedTapEffectDisplayers.Count);
#endif
            _rentedArrayForGeneratedHoldEffectDisplayers = Pool<HoldEffectDisplayer>.Rent(generatedHoldEffectDisplayers.Count);
#if !GODOT
            _rentedArrayForGeneratedTouchEffectDisplayers = Pool<TouchEffectDisplayer>.Rent(generatedTouchEffectDisplayers.Count);
            generatedTapEffectDisplayers.CopyTo(_rentedArrayForGeneratedTapEffectDisplayers);
#endif
            generatedHoldEffectDisplayers.CopyTo(_rentedArrayForGeneratedHoldEffectDisplayers);
#if !GODOT
            generatedTouchEffectDisplayers.CopyTo(_rentedArrayForGeneratedTouchEffectDisplayers);
            _generatedTapEffectDisplayers = _rentedArrayForGeneratedTapEffectDisplayers.AsMemory(0, generatedTapEffectDisplayers.Count);
#endif
            _generatedHoldEffectDisplayers = _rentedArrayForGeneratedHoldEffectDisplayers.AsMemory(0, generatedHoldEffectDisplayers.Count);
#if !GODOT
            _generatedTouchEffectDisplayers = _rentedArrayForGeneratedTouchEffectDisplayers.AsMemory(0, generatedTouchEffectDisplayers.Count);
#endif

            _isInited = true;
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnLateUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("NoteEffectPool.OnLateUpdate"))
#endif
            {
                if (!_isInited)
                {
                    return;
                }
#if !GODOT
                var s1 = _generatedTapEffectDisplayers.Span;
#endif
                var s2 = _generatedHoldEffectDisplayers.Span;
#if !GODOT
                var s3 = _generatedTouchEffectDisplayers.Span;
                var count1 = _generatedTapEffectDisplayers.Length;
#endif
                var count2 = _generatedHoldEffectDisplayers.Length;
#if !GODOT
                var count3 = _generatedTouchEffectDisplayers.Length;

                for (var i = 0; i < count1; i++)
                {
                    s1[i].OnLateUpdate();
                }
#endif
                for (var i = 0; i < count2; i++)
                {
                    s2[i].OnLateUpdate();
                }
#if !GODOT
                for (var i = 0; i < count3; i++)
                {
                    s3[i].OnLateUpdate();
                }
                _fireworkDisplayer.OnLateUpdate();
#endif
            }
        }
#if !GODOT
        /// <summary>
        /// Tap、Hold、Star
        /// </summary>
        /// <param name="judgeResult"></param>
        /// <param name="keyIndex"></param>
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayTapJudgeResult(in NoteJudgeResult judgeResult, int keyIndex)
        {
            var effectDisplayer = _tapJudgeEffects[keyIndex - 1];
            effectDisplayer.Play(judgeResult);
        }
        /// <summary>
        /// Touch
        /// </summary>
        /// <param name="judgeResult"></param>
        /// <param name="sensorPos"></param>
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayTouchJudgeResult(in NoteJudgeResult judgeResult, SensorArea sensorPos)
        {
            var effectDisplayer = _touchJudgeEffects[(int)sensorPos];
            effectDisplayer.Play(judgeResult);
        }
        /// <summary>
        /// TouchHold
        /// </summary>
        /// <param name="judgeResult"></param>
        /// <param name="sensorPos"></param>
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayTouchHoldJudgeResult(in NoteJudgeResult judgeResult, SensorArea sensorPos)
        {
            var effectDisplayer = _touchHoldJudgeEffects[(int)sensorPos];
            effectDisplayer.Play(judgeResult);
        }
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayHoldEffect(in JudgeGrade judgeType, int keyIndex)
        {
            var displayer = _holdEffects[keyIndex - 1];
            displayer.Play(judgeType);
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayHoldEffect(in JudgeGrade judgeType, SensorArea sensorPos)
        {
            var displayer = _touchHoldEffects[(int)sensorPos];
            displayer.Play(judgeType);
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ResetHoldEffect(int keyIndex)
        {
            var displayer = _holdEffects[keyIndex - 1];
            displayer.Reset();
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ResetHoldEffect(SensorArea sensorPos)
        {
            var displayer = _touchHoldEffects[(int)sensorPos];
            displayer.Reset();
        }
#if !GODOT
        /// <summary>
        /// Tap、Hold、Star
        /// </summary>
        /// <param name="keyIndex"></param>
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Reset(int keyIndex)
        {
            var effectDisplayer = _tapJudgeEffects[keyIndex - 1];
            effectDisplayer.Reset();
        }
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayFeedbackEffect(SensorArea sensorPos)
        {
            if (!_isInited)
            {
                return;
            }
            var effect = _touchFeedbackEffects[(int)sensorPos];
            effect.Play();
        }
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ResetFeedbackEffect(SensorArea sensorPos)
        {
            if (!_isInited)
            {
                return;
            }
            var effect = _touchFeedbackEffects[(int)sensorPos];
            effect.Reset();
        }
#endif
    }
}
