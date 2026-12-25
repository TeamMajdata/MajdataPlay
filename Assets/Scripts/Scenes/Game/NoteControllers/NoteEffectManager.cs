using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using Color = MajdataPlay.GodotPlayer.LedColor;
#else
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Controllers
{
#if GODOT
    internal sealed class NoteEffectManager : IDisposable
    {
        /// <summary>Per-chart hold emitters, active independently of the immediate judgment display.</summary>
        internal NoteEffectPool? HoldEffects { get; set; }

        /// <summary>Active hit animations in the current Game or View playfield.</summary>
        internal JudgmentEffects? Judgments { get; set; }

        /// <summary>Converted feedback pool bound to this scene's animator samples.</summary>
        private readonly TouchFeedback _effectPool;

        /// <summary>Button colors exported from the active gameplay scene.</summary>
        private readonly Color buttonGoodColor, buttonGreatColor, buttonPerfectColor;

        /// <summary>Reads the Unity LED palette for the shared judgment conversion.</summary>
        /// <param name="scene">The active Game or View root.</param>
        internal NoteEffectManager(Node scene)
        {
            buttonGoodColor = scene.GetMeta(nameof(buttonGoodColor)).AsColor();
            buttonGreatColor = scene.GetMeta(nameof(buttonGreatColor)).AsColor();
            buttonPerfectColor = scene.GetMeta(nameof(buttonPerfectColor)).AsColor();
            var path = scene is GameScene or SlideTestScene ? "Effects/NoteEffects" : "NoteEffects";
            _effectPool = new TouchFeedback(scene.GetNode<Node2D>(path + "/TouchFeedbackEffects"));
            Awake();
        }

        /// <summary>Applies the active display mapping to the input animations.</summary>
        internal void RefreshLayout()
        {
            _effectPool.RefreshLayout();
        }

        /// <summary>Advances active source clips on the Godot process frame.</summary>
        internal void Update()
        {
            _effectPool.Update();
        }

        /// <summary>Releases the input subscription at scene exit.</summary>
        public void Dispose()
        {
            OnDestroy();
        }
#else
    [Il2CppSetOption(Option.NullChecks, false)]
    [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
    public class NoteEffectManager : MonoBehaviour
    {
        NoteEffectPool _effectPool;
        private FireworkDisplayer _fireworkDisplayer;

        public Color buttonGoodColor = Color.green;
        public Color buttonGreatColor = Color.red;
        public Color buttonPerfectColor = Color.yellow;

#endif
        Dictionary<SensorArea, TimeSpan> _lastTriggerTimes = new();

        readonly UserSetting _setting = MajEnv.UserSettings;
        Range<int> _touchFeedbackLevel = new Range<int>(0, 0, ContainsType.Open);

#if !GODOT
        readonly static int FIREWORK_ANIM_HASH = Animator.StringToHash("Fire");
#endif

        void Awake()
        {
            Majdata<NoteEffectManager>.Instance = this;

            if (_setting.Display.TouchFeedback != TouchFeedbackLevel.Disable)
            {
                InputManager.BindAnyArea(OnAnyAreaClick);
                switch (_setting.Display.TouchFeedback)
                {
                    case TouchFeedbackLevel.All:
                        _touchFeedbackLevel = new Range<int>(0, 32, ContainsType.Closed);
                        break;
                    case TouchFeedbackLevel.Outer_Only:
                        _touchFeedbackLevel = new Range<int>(0, 7, ContainsType.Closed);
                        break;
                    case TouchFeedbackLevel.Inner_Only:
                        _touchFeedbackLevel = new Range<int>(8, 32, ContainsType.Closed);
                        break;
                }
            }


            for (var i = 0; i < 33; i++)
            {
                var pos = (SensorArea)i;
                _lastTriggerTimes[pos] = TimeSpan.Zero;
            }
        }
        void OnDestroy()
        {
            Majdata<NoteEffectManager>.Free();
            InputManager.UnbindAnyArea(OnAnyAreaClick);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void OnAnyAreaClick(object? sender, InputEventArgs args)
        {
            var pos = args.IsButton?(SensorArea)args.BZone: args.SArea;
            if(args.IsButton && args.BZone >ButtonZone.A8)
            {
                return;
            }
            if (!args.IsDown)
            {
                return;
            }
            else if (pos > SensorArea.E8)
            {
                return;
            }
            else if (pos.GetGroup() == SensorGroup.D)
            {
                return;
            }
            else if (!_touchFeedbackLevel.InRange((int)pos))
            {
                return;
            }

            var now = MajTimeline.Time;
            var lastTriggerTime = _lastTriggerTimes[pos];

            if ((now - lastTriggerTime).TotalMilliseconds < 416.6675f)
            {
                return;
            }

            _effectPool.PlayFeedbackEffect(pos);
        }
#if !GODOT
        void Start()
        {
            _fireworkDisplayer = Majdata<FireworkDisplayer>.Instance!;
            _effectPool = Majdata<NoteEffectPool>.Instance!;
        }
#endif
        /// <summary>Starts the firework of a completed Touch or TouchHold.</summary>
        /// <param name="position">World position of the note.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayFireworkEffect(in Vector3 position)
        {
#if GODOT
            Judgments?.PlayFirework(position);
#else
            _fireworkDisplayer.Play(position);
#endif
        }
        /// <summary>Applies tap, hold and star judgments to the cabinet and input feedback.</summary>
        /// <param name="position">One-based ring position.</param>
        /// <param name="judgeResult">Grade and timing of the head or final judgment.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayTapJudgeResult(int position, in NoteJudgeResult judgeResult)
        {
            var pos = (SensorArea)(position - 1);
#if !GODOT || GODOT_PC
            CabinetLed.SetButtonLightWithTimeout(GetColor(judgeResult.Grade), position - 1);
#endif

            ResetFeedback(pos, judgeResult);
#if !GODOT
            _effectPool.PlayTapJudgeResult(judgeResult, position);
#endif
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayHoldEffect(int keyIndex, in JudgeGrade judgeType)
        {
#if !GODOT || GODOT_PC
            CabinetLed.SetButtonLight(GetColor(judgeType), keyIndex - 1);
#endif
#if GODOT
            HoldEffects?.PlayHoldEffect(judgeType, keyIndex);
#else
            _effectPool.PlayHoldEffect(judgeType, keyIndex);
#endif
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayHoldEffect(SensorArea sensorPos, in JudgeGrade judgeType)
        {
#if GODOT
            HoldEffects?.PlayHoldEffect(judgeType, sensorPos);
#else
            _effectPool.PlayHoldEffect(judgeType, sensorPos);
#endif
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ResetHoldEffect(int keyIndex)
        {
#if !GODOT || GODOT_PC
            CabinetLed.SetButtonLight(Color.white, keyIndex - 1);
#endif
#if GODOT
            HoldEffects?.ResetHoldEffect(keyIndex);
#else
            _effectPool.ResetHoldEffect(keyIndex);
#endif
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ResetHoldEffect(SensorArea sensorPos)
        {
#if GODOT
            HoldEffects?.ResetHoldEffect(sensorPos);
#else
            _effectPool.ResetHoldEffect(sensorPos);
#endif
        }
#if !GODOT
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayTouchJudgeResult(SensorArea sensorPos, in NoteJudgeResult judgeResult)
        {
            ResetFeedback(sensorPos, judgeResult);
            _effectPool.PlayTouchJudgeResult(judgeResult, sensorPos);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PlayTouchHoldJudgeResult(SensorArea sensorPos, in NoteJudgeResult judgeResult)
        {
            _effectPool.PlayTouchHoldJudgeResult(judgeResult, sensorPos);
        }
#endif

        /// <summary>Suppresses touch feedback while the successful judgment is visible.</summary>
        /// <param name="sensorPos">The judged lane or touch area.</param>
        /// <param name="judgeResult">Original judgment and timing flags.</param>
        internal void ResetFeedback(SensorArea sensorPos, in NoteJudgeResult judgeResult)
        {
            if (!judgeResult.IsMissOrTooFast)
            {
                _lastTriggerTimes[sensorPos] = MajTimeline.Time;
                _effectPool.ResetFeedbackEffect(sensorPos);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CheckJudgeDisplaySetting(in JudgeDisplayOption setting, in NoteJudgeResult judgeResult)
        {
            var result = judgeResult.Grade;
            var resultValue = (int)result;
            var absValue = Math.Abs(7 - resultValue);

            return setting switch
            {
                JudgeDisplayOption.All => true,
                JudgeDisplayOption.BelowCP => resultValue != 7,
                JudgeDisplayOption.BelowP => absValue > 2,
                JudgeDisplayOption.BelowGR => absValue > 5,
                JudgeDisplayOption.MissOnly => judgeResult.IsMissOrTooFast,
                _ => false
            };
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ResetEffect(int position)
        {
#if GODOT
            Judgments?.ResetHit(position - 1);
#else
            _effectPool.Reset(position);
#endif
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Color GetColor(JudgeGrade judgeType)
        {
            switch (judgeType)
            {
                case JudgeGrade.LateGood:
                case JudgeGrade.FastGood:
                    return buttonGoodColor;
                case JudgeGrade.LateGreat:
                case JudgeGrade.LateGreat2nd:
                case JudgeGrade.LateGreat3rd:
                case JudgeGrade.FastGreat3rd:
                case JudgeGrade.FastGreat2nd:
                case JudgeGrade.FastGreat:
                    return buttonGreatColor;
                case JudgeGrade.LatePerfect3rd:
                case JudgeGrade.FastPerfect3rd:
                case JudgeGrade.LatePerfect2nd:
                case JudgeGrade.FastPerfect2nd:
                case JudgeGrade.Perfect:
                    return buttonPerfectColor;
                default:
                    return Color.white;
            }
        }
    }
}