#if !GODOT
using MajdataPlay.Editor;
#endif
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Settings;
using System;
using System.Runtime.CompilerServices;
#if !GODOT
using UnityEngine;
#endif
using Random = System.Random;
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
#if GODOT
    internal abstract class NoteDrop : IStatefulNote
#else
    internal abstract class NoteDrop : MajComponent, IStatefulNote
#endif
    {
        public int StartPos
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _startPos;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                if (value.InRange(1, 8))
                {
                    _startPos = value;
                }
                else
                {
                    throw new ArgumentOutOfRangeException("Start position must be between 1 and 8");
                }
            }
        }
        public float Timing
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _timing;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _timing = value;
        }
        public int SortOrder
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _sortOrder;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _sortOrder = value;
        }
        public float Speed
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _speed;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _speed = value;
        }
        public bool IsEach
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _isEach;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _isEach = value;
        }
        public bool IsBreak
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _isBreak;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _isBreak = value;
        }
        public bool IsEX
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _isEX;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _isEX = value;
        }
        public bool IsMine
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _isMine;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _isMine = value;
        }
        public bool IsInited
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State >= NoteStatus.Inited;
        }
        public bool IsEnded
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => State == NoteStatus.End;
        }
        public bool IsClassic
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => USERSETTING_SLIDE_JUDGE_MODE == JudgeModeOption.Classic;
        }
        public NoteStatus State
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _state;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            protected set => _state = value;
        }
        public float JudgeTimingWithOffset
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => JudgeTiming + USERSETTING_JUDGE_OFFSET_SEC;
        }
        public float ThisFrameSec
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _noteController.ThisFrameSec;
        }

        protected bool IsUseButtonRingForTouch
        {
            get; private set;
        }
        protected INoteController NoteController
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _noteController;
        }
#if GODOT
        /// <summary>The break material referenced by RuntimeDatabase.Note.</summary>
        protected const GodotPlayer.NoteMaterial BreakMaterial = GodotPlayer.NoteMaterial.Break;

        /// <summary>The ordinary unlit note material.</summary>
        protected const GodotPlayer.NoteMaterial DefaultMaterial = GodotPlayer.NoteMaterial.Default;

        /// <summary>The material selected while a hold is pressed.</summary>
        protected const GodotPlayer.NoteMaterial HoldShineMaterial = GodotPlayer.NoteMaterial.HoldShine;
#else
        protected Material BreakMaterial
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _breakMaterial;
        }
        protected Material DefaultMaterial
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _defaultMaterial;
        }
        protected Material HoldShineMaterial
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _holdShineMaterial;
        }
#endif
        protected GameModInfo ModInfo
        {
            get;
            private set;
        }
        protected bool IsAutoplay
        {
            get => AutoplayMode != AutoplayModeOption.Disable;
        }
        protected bool IsJudged = false;
        protected JudgeGrade AutoplayGrade = JudgeGrade.Perfect;
        protected AutoplayModeOption AutoplayMode = AutoplayModeOption.Disable;
        /// <summary>
        /// The answer frame
        /// </summary>
        protected float JudgeTiming;
        protected float JudgeDiff = -1;
        protected Range<float> JudgableRange = new(float.MinValue, float.MinValue + 1, ContainsType.Closed);
        protected JudgeGrade JudgeResult = JudgeGrade.Miss;

        protected SensorArea SensorPos;

        protected ObjectCounter ObjectCounter = null!;
        protected NoteManager NoteManager = null!;
        protected NoteEffectManager EffectManager = null!;
#if GODOT
        /// <summary>Gets the audio service once the loader has finished preparing the chart.</summary>
        protected NoteAudioManager AudioEffMana => View.Sounds;
#else
        protected NoteAudioManager AudioEffMana = null!;
#endif
        protected UserSetting UserSettings = null!;
        protected Random Randomizer = null!;

        protected bool USERSETTING_SLIDE_SKIPPING = false;
        protected float USERSETTING_JUDGE_OFFSET_SEC = 0f;
        protected float USERSETTING_TOUCHPANEL_OFFSET_SEC = 0f;
        protected float USERSETTING_TAP_SCALE = 1;
        protected float USERSETTING_HOLD_SCALE = 1;
        protected float USERSETTING_TOUCH_SCALE = 1;
        protected float USERSETTING_SLIDE_SCALE = 1;
        protected bool USERSETTING_DISPLAY_HOLD_HEAD_JUDGE_RESULT = false;
        protected JudgeModeOption USERSETTING_SLIDE_JUDGE_MODE = JudgeModeOption.Modern;
        protected DJAutoPolicyOption USERSETTING_DJAUTO_POLICY = DJAutoPolicyOption.Strict;

        protected const float FRAME_LENGTH_SEC = MajEnv.FRAME_LENGTH_SEC;
        protected const float FRAME_LENGTH_MSEC = MajEnv.FRAME_LENGTH_MSEC;

        protected const float TAP_JUDGE_SEG_1ST_PERFECT_MSEC = NoteJudgment.TAP_JUDGE_SEG_1ST_PERFECT_MSEC;
        protected const float TAP_JUDGE_SEG_2ND_PERFECT_MSEC = NoteJudgment.TAP_JUDGE_SEG_2ND_PERFECT_MSEC;
        protected const float TAP_JUDGE_SEG_3RD_PERFECT_MSEC = NoteJudgment.TAP_JUDGE_SEG_3RD_PERFECT_MSEC;
        protected const float TAP_JUDGE_SEG_1ST_GREAT_MSEC = NoteJudgment.TAP_JUDGE_SEG_1ST_GREAT_MSEC;
        protected const float TAP_JUDGE_SEG_2ND_GREAT_MSEC = NoteJudgment.TAP_JUDGE_SEG_2ND_GREAT_MSEC;
        protected const float TAP_JUDGE_SEG_3RD_GREAT_MSEC = NoteJudgment.TAP_JUDGE_SEG_3RD_GREAT_MSEC;
        protected const float TAP_JUDGE_GOOD_AREA_MSEC = NoteJudgment.TAP_JUDGE_GOOD_AREA_MSEC;

        protected const float TOUCH_JUDGE_SEG_1ST_PERFECT_MSEC = NoteJudgment.TOUCH_JUDGE_SEG_1ST_PERFECT_MSEC;
        protected const float TOUCH_JUDGE_SEG_2ND_PERFECT_MSEC = NoteJudgment.TOUCH_JUDGE_SEG_2ND_PERFECT_MSEC;
        protected const float TOUCH_JUDGE_SEG_3RD_PERFECT_MSEC = NoteJudgment.TOUCH_JUDGE_SEG_3RD_PERFECT_MSEC;
        protected const float TOUCH_JUDGE_SEG_1ST_GREAT_MSEC = NoteJudgment.TOUCH_JUDGE_SEG_1ST_GREAT_MSEC;
        protected const float TOUCH_JUDGE_SEG_2ND_GREAT_MSEC = NoteJudgment.TOUCH_JUDGE_SEG_2ND_GREAT_MSEC;
        protected const float TOUCH_JUDGE_SEG_3RD_GREAT_MSEC = NoteJudgment.TOUCH_JUDGE_SEG_3RD_GREAT_MSEC;
        protected const float TOUCH_JUDGE_GOOD_AREA_MSEC = NoteJudgment.TOUCH_JUDGE_GOOD_AREA_MSEC;

        protected const float TOUCH_DISPLAY_OFFSET_SEC = 0 * FRAME_LENGTH_SEC;
        protected const float TOUCH_HOLD_DISPLAY_OFFSET_SEC = 0 * FRAME_LENGTH_SEC;

        protected const float HOLD_HEAD_IGNORE_LENGTH_SEC = NoteJudgment.HOLD_HEAD_IGNORE_LENGTH_SEC;
        protected const float HOLD_TAIL_IGNORE_LENGTH_SEC = NoteJudgment.HOLD_TAIL_IGNORE_LENGTH_SEC;
        protected const float TOUCH_HOLD_HEAD_IGNORE_LENGTH_SEC = NoteJudgment.TOUCH_HOLD_HEAD_IGNORE_LENGTH_SEC;
        protected const float TOUCH_HOLD_TAIL_IGNORE_LENGTH_SEC = NoteJudgment.TOUCH_HOLD_TAIL_IGNORE_LENGTH_SEC;
        protected const float DELUXE_HOLD_RELEASE_IGNORE_TIME_SEC = NoteJudgment.DELUXE_HOLD_RELEASE_IGNORE_TIME_SEC;
        protected const float CLASSIC_HOLD_ALLOW_OVER_LENGTH_SEC = 20 * FRAME_LENGTH_SEC;

        protected const float TouchFanStartDistance = 0.30f;
        protected const float TouchFadeInRatio = TouchFanStartDistance / 0.4f;
#if GODOT
        /// <summary>View of this note in its original category pool.</summary>
        internal GodotPlayer.PlayableNote View { get; private set; } = null!;

        /// <summary>Gets the grade once the original note has judged its head.</summary>
        internal JudgeGrade? HeadGrade => IsJudged ? JudgeResult : null;

        /// <summary>Runs the source input, judgment and autoplay callbacks for this frame.</summary>
        internal abstract void OnPreUpdate();

        /// <summary>Connects a newly rented note to the original managers and the Godot clock.</summary>
        /// <param name="owner">The chart's shared note controller.</param>
        /// <param name="view">Presentation slot allocated by the pool.</param>
        internal void Attach(GodotPlayer.NotePlayback owner, GodotPlayer.PlayableNote view)
        {
            _noteController = owner;
            View = view;
#else
        protected override void Awake()
        {
            base.Awake();

#endif
            var gameInfo = Majdata<GameInfo>.Instance;
            UserSettings = MajEnv.UserSettings;
            Randomizer = new();
#if GODOT
            ObjectCounter = owner.Counter;
            NoteManager = owner.Input;
            EffectManager = Majdata<NoteEffectManager>.Instance!;
#else
            ObjectCounter = Majdata<ObjectCounter>.Instance!;
            NoteManager = Majdata<NoteManager>.Instance!;
            EffectManager = Majdata<NoteEffectManager>.Instance!;
            AudioEffMana = Majdata<NoteAudioManager>.Instance!;

#endif
            USERSETTING_SLIDE_SKIPPING = gameInfo?.ChartSettings.SlideSkipping ?? UserSettings.Game.SlideSkipping;
            USERSETTING_JUDGE_OFFSET_SEC = ((MajEnv.UserSettings?.Judge.JudgeOffset ?? 0) + (MajEnv.SystemSettings?.Debug.DisplayOffset ?? 0)) * ((MajEnv.UserSettings?.Judge.OffsetUnit ?? OffsetUnitOption.Second) == OffsetUnitOption.Second ? 1 : FRAME_LENGTH_SEC);
            USERSETTING_TOUCHPANEL_OFFSET_SEC = (MajEnv.UserSettings?.Judge.TouchPanelOffset ?? 0) * ((MajEnv.UserSettings?.Judge.OffsetUnit ?? OffsetUnitOption.Second) == OffsetUnitOption.Second ? 1 : FRAME_LENGTH_SEC);
            USERSETTING_TAP_SCALE = MajEnv.UserSettings?.Display.TapScale ?? 1;
            USERSETTING_HOLD_SCALE = MajEnv.UserSettings?.Display.HoldScale ?? 1;
            USERSETTING_TOUCH_SCALE = MajEnv.UserSettings?.Display.TouchScale ?? 1;
            USERSETTING_SLIDE_SCALE = MajEnv.UserSettings?.Display.SlideScale ?? 1;
            USERSETTING_DISPLAY_HOLD_HEAD_JUDGE_RESULT = MajEnv.UserSettings?.Judge.DisplayHoldHeadJudgeResult ?? false;
            USERSETTING_SLIDE_JUDGE_MODE = MajEnv.UserSettings?.Judge.Mode ?? JudgeModeOption.Modern;
            USERSETTING_DJAUTO_POLICY = MajEnv.SystemSettings?.Common.DJAutoPolicy ?? DJAutoPolicyOption.Strict;

#if !GODOT
            _noteController = Majdata<INoteController>.Instance!;
#endif
            ModInfo = _noteController.ModInfo;
#if !GODOT
            _breakMaterial = _noteController.BreakMaterial;
            _defaultMaterial = _noteController.DefaultMaterial;
            _holdShineMaterial = _noteController.HoldShineMaterial;
#endif
            AutoplayMode = ModInfo.AutoPlay;
            AutoplayGrade = _noteController.AutoplayGrade;
#if UNITY_ANDROID || UNITY_IOS || GODOT_ANDROID || GODOT_IOS
            IsUseButtonRingForTouch = false;
#else
            IsUseButtonRingForTouch = ModInfo.ButtonRingForTouch;
#endif
        }
#if !GODOT
        private void OnDestroy()
        {
            Active = false;
        }
        protected abstract void LoadSkin();
#endif
        protected abstract void PlaySFX();
        protected abstract void PlayJudgeSFX(in NoteJudgeResult judgeResult);
        protected virtual void Judge(float currentSec)
        {
            if (IsJudged)
            {
                return;
            }

            var diffSec = currentSec - JudgeTimingWithOffset;
            JudgeDiff = diffSec * 1000;
            var result = NoteJudgment.Tap(diffSec, IsEX);
            ConvertJudgeGrade(ref result);
            JudgeResult = result;
            IsJudged = true;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected virtual void Autoplay()
        {
            if (IsJudged || !IsAutoplay)
            {
                return;
            }

            if (GetTimeSpanToArriveTiming() >= -0.016667f)
            {
                JudgeResult = NoteJudgment.Autoplay(NoteController.AutoplayGrade, ModInfo.JudgeStyle, Randomizer, out var diff);
                JudgeDiff = diff;
                IsJudged = true;
            }
        }

        /// <summary>
        /// Gets the time offset from the current moment to the judgment line.
        /// </summary>
        /// <returns>
        /// If the current moment is behind the judgment line, the result is a positive number.
        /// <para>If the current moment is ahead of the judgment line, the result is a negative number.</para>
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected virtual float GetTimeSpanToArriveTiming() => ThisFrameSec - Timing;
        /// <summary>
        /// Gets the time offset from the current moment to the answer frame.
        /// </summary>
        /// <returns>
        /// If the current moment is behind the answer frame, the result is a positive number.
        /// <para>If the current moment is ahead of the answer frame, the result is a negative number.</para>
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected float GetTimeSpanToJudgeTiming() => ThisFrameSec - JudgeTimingWithOffset;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected float GetTimeSpanToJudgeTiming(float baseTiming) => baseTiming - JudgeTimingWithOffset;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void ConvertJudgeGrade(ref JudgeGrade grade)
        {
            NoteJudgment.ConvertJudgeGrade(ModInfo.JudgeStyle, ref grade);
        }
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private int _startPos = 1;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private float _timing;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private float _speed = 7;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private int _sortOrder;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private bool _isEach = false;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private bool _isBreak = false;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private bool _isEX = false;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private bool _isMine = false;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private NoteStatus _state = NoteStatus.Start;

#if !GODOT
        private Material _breakMaterial;
        private Material _defaultMaterial;
        private Material _holdShineMaterial;

#endif
        private INoteController _noteController = null!;
    }
}
