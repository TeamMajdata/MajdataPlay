using MajdataPlay.Collections;
using MajdataPlay.Extensions;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Notes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
#if !GODOT
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game
{
#if GODOT
    /// <summary>Selects a clip exported from the original animator controller.</summary>
    internal sealed class TouchJudgeEffectDisplayer
    {
        /// <summary>Current Unity clip name, cleared before each judgment.</summary>
        internal string? Clip { get; private set; }

        /// <summary>Clears the last request before reusing the effect controller.</summary>
        internal void Reset()
        {
            Clip = null;
        }
#else
    [Il2CppSetOption(Option.NullChecks, false)]
    [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
    internal sealed class TouchJudgeEffectDisplayer: MajComponent
    {
        Animator _animator;
        GameObject[] _children = Array.Empty<GameObject>();

        static readonly int TOUCH_PERFECT_ANIM_HASH = Animator.StringToHash("perfect");
        static readonly int TOUCH_GREAT_ANIM_HASH = Animator.StringToHash("great");
        static readonly int TOUCH_GOOD_ANIM_HASH = Animator.StringToHash("good");

        const float ANIM_LENGTH_SEC = 1 / 60f * 20;

        float _animRemainingTime = ANIM_LENGTH_SEC;
        private long _expectedTrigger = long.MaxValue;


        protected override void Awake()
        {
            base.Awake();
            _animator = GameObject.GetComponent<Animator>();
            _children = Transform.GetChildren()
                                 .Select(x => x.gameObject)
                                 .ToArray();
            _animator.enabled = false;
            SetActiveInternal(false);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnLateUpdate()
        {
            if(!Active || _animRemainingTime < 0)
            {
                return;
            }
            if (_expectedTrigger != long.MaxValue)
            {
                _animator.SetTrigger((int)_expectedTrigger);
                _expectedTrigger = long.MaxValue;
            }
            var deltaTime = MajTimeline.DeltaTime;
            _animator.Update(deltaTime);
            _animRemainingTime -= deltaTime;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Reset()
        {
            SetActive(false);
        }
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayEffect(in NoteJudgeResult judgeResult)
        {
            var grade = judgeResult.Grade;
            switch (grade)
            {
                case JudgeGrade.LateGood:
                case JudgeGrade.FastGood:
#if GODOT
                    Clip = "touchGood";
#else
                    SetActive(true);
                    _expectedTrigger = TOUCH_GOOD_ANIM_HASH;
                    _animRemainingTime = ANIM_LENGTH_SEC;
#endif
                    break;
                case JudgeGrade.LateGreat:
                case JudgeGrade.LateGreat2nd:
                case JudgeGrade.LateGreat3rd:
                case JudgeGrade.FastGreat3rd:
                case JudgeGrade.FastGreat2nd:
                case JudgeGrade.FastGreat:
#if GODOT
                    Clip = "touchGreat";
#else
                    SetActive(true);
                    _expectedTrigger = TOUCH_GREAT_ANIM_HASH;
                    _animRemainingTime = ANIM_LENGTH_SEC;
#endif
                    break;
                case JudgeGrade.LatePerfect3rd:
                case JudgeGrade.FastPerfect3rd:
                case JudgeGrade.LatePerfect2nd:
                case JudgeGrade.FastPerfect2nd:
                case JudgeGrade.Perfect:
#if GODOT
                    Clip = "touchPerfect";
#else
                    SetActive(true);
                    _expectedTrigger = TOUCH_PERFECT_ANIM_HASH;
                    _animRemainingTime = ANIM_LENGTH_SEC;
#endif
                    break;
            }
        }
#if !GODOT
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override void SetActive(bool state)
        {
            if (Active == state)
                return;
            SetActiveInternal(state);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void SetActiveInternal(bool state)
        {
            Active = state;
            base.SetActive(state);
            switch (state)
            {
                case true:
                    foreach (var child in ArrayHelper.ToEnumerable(_children))
                    {
                        if (child is null)
                            continue;
                        child.layer = MajEnv.DEFAULT_LAYER;
                    }
                    GameObject.layer = MajEnv.DEFAULT_LAYER;
                    break;
                case false:
                    foreach (var child in ArrayHelper.ToEnumerable(_children))
                    {
                        if (child is null)
                            continue;
                        child.layer = MajEnv.HIDDEN_LAYER;
                    }
                    GameObject.layer = MajEnv.HIDDEN_LAYER;
                    break;
            }
        }
#endif
    }
}
