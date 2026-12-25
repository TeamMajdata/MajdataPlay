using System;
using System.Runtime.CompilerServices;
#if !GODOT
using MajdataPlay.Editor;
#endif
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
#if !GODOT
using UnityEngine;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
    internal abstract class NoteLongDrop : NoteDrop
    {
        protected const float SLIDE_JUDGE_MAXIMUM_ALLOWED_EXT_LENGTH_MSEC = NoteJudgment.SLIDE_JUDGE_MAXIMUM_ALLOWED_EXT_LENGTH_MSEC;
        protected const float SLIDE_JUDGE_SEG_BASE_3RD_PERFECT_MSEC = NoteJudgment.SLIDE_JUDGE_SEG_BASE_3RD_PERFECT_MSEC;
        protected const float SLIDE_JUDGE_SEG_1ST_GREAT_MSEC = NoteJudgment.SLIDE_JUDGE_SEG_1ST_GREAT_MSEC;
        protected const float SLIDE_JUDGE_SEG_2ND_GREAT_MSEC = NoteJudgment.SLIDE_JUDGE_SEG_2ND_GREAT_MSEC;
        protected const float SLIDE_JUDGE_SEG_3RD_GREAT_MSEC = NoteJudgment.SLIDE_JUDGE_SEG_3RD_GREAT_MSEC;

        protected const float SLIDE_JUDGE_CLASSIC_FAST_SEG_1ST_PERFECT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_FAST_SEG_1ST_PERFECT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_FAST_SEG_2ND_PERFECT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_FAST_SEG_2ND_PERFECT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_FAST_SEG_3RD_PERFECT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_FAST_SEG_3RD_PERFECT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_FAST_SEG_1ST_GREAT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_FAST_SEG_1ST_GREAT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_FAST_SEG_2ND_GREAT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_FAST_SEG_2ND_GREAT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_FAST_SEG_3RD_GREAT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_FAST_SEG_3RD_GREAT_MSEC;

        protected const float SLIDE_JUDGE_CLASSIC_LATE_SEG_1ST_PERFECT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_LATE_SEG_1ST_PERFECT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_LATE_SEG_2ND_PERFECT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_LATE_SEG_2ND_PERFECT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_LATE_SEG_3RD_PERFECT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_LATE_SEG_3RD_PERFECT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_LATE_SEG_1ST_GREAT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_LATE_SEG_1ST_GREAT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_LATE_SEG_2ND_GREAT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_LATE_SEG_2ND_GREAT_MSEC;
        protected const float SLIDE_JUDGE_CLASSIC_LATE_SEG_3RD_GREAT_MSEC = NoteJudgment.SLIDE_JUDGE_CLASSIC_LATE_SEG_3RD_GREAT_MSEC;

        protected const float SLIDE_JUDGE_GOOD_AREA_MSEC = NoteJudgment.SLIDE_JUDGE_GOOD_AREA_MSEC;

        protected const int HOLD_HEAD_STATE_NOT_JUDGED = 0;
        protected const int HOLD_HEAD_STATE_JUDGED_AND_NOT_FEEDBACK = 1;
        protected const int HOLD_HEAD_STATE_JUDGED = 2;
        protected const int HOLD_STATE_NONE = NoteJudgment.HOLD_STATE_NONE;
        protected const int HOLD_STATE_RELEASED = NoteJudgment.HOLD_STATE_RELEASED;
        protected const int HOLD_STATE_PRESSED = NoteJudgment.HOLD_STATE_PRESSED;

        protected const float HOLD_CLASSIC_END_JUDGE_PERFECT_FAST_AREA_MSEC = NoteJudgment.HOLD_CLASSIC_END_JUDGE_PERFECT_FAST_AREA_MSEC;
        protected const float HOLD_CLASSIC_END_JUDGE_PERFECT_LATE_AREA_MSEC = NoteJudgment.HOLD_CLASSIC_END_JUDGE_PERFECT_LATE_AREA_MSEC;

        protected const float HOLD_HEAD_IGNORE_LENGTH_SEC = NoteJudgment.HOLD_HEAD_IGNORE_LENGTH_SEC;
        protected const float HOLD_TAIL_IGNORE_LENGTH_SEC = NoteJudgment.HOLD_TAIL_IGNORE_LENGTH_SEC;
        protected const float TOUCH_HOLD_HEAD_IGNORE_LENGTH_SEC = NoteJudgment.TOUCH_HOLD_HEAD_IGNORE_LENGTH_SEC;
        protected const float TOUCH_HOLD_TAIL_IGNORE_LENGTH_SEC = NoteJudgment.TOUCH_HOLD_TAIL_IGNORE_LENGTH_SEC;
        protected const float DELUXE_HOLD_RELEASE_IGNORE_TIME_SEC = NoteJudgment.DELUXE_HOLD_RELEASE_IGNORE_TIME_SEC;
        protected const float CLASSIC_HOLD_ALLOW_OVER_LENGTH_SEC = NoteJudgment.CLASSIC_HOLD_ALLOW_OVER_LENGTH_SEC;


        public float Length
        {
            get => _length;
            set => _length = value;
        }

#if !GODOT
        [ReadOnlyField]
        [SerializeField]
#endif
        protected float PlayerReleaseTimeSec = 0;
#if !GODOT
        [ReadOnlyField]
        [SerializeField]
#endif
        protected float _length = 1f;

        protected readonly static Range<float> DEFAULT_HOLD_BODY_CHECK_RANGE = new Range<float>(float.MinValue, float.MinValue, ContainsType.Closed);
        protected readonly static Range<float> CLASSIC_HOLD_BODY_CHECK_RANGE = new Range<float>(float.MinValue, float.MaxValue, ContainsType.Closed);

        /// <summary>Reserves manual hold input from the head judgment window through the final body check.</summary>
        /// <param name="button">The ring button accepted by the note, or null for sensor-only holds.</param>
        protected void ReportHoldInput(ButtonZone? button)
        {
            if (!IsInited || IsEnded || IsMine || IsAutoplay || !NoteController.IsStart)
            {
                return;
            }
            // The body scoring window omits both ends and can be empty for a short hold.
            if (IsJudged || JudgableRange.InRange(ThisFrameSec))
            {
                NoteManager.ReportHoldInput(SensorPos, button);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected virtual float GetRemainingTime() => MathF.Max(Length - GetTimeSpanToJudgeTiming(), 0);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected virtual float GetRemainingTimeWithoutOffset() => MathF.Max(Length - GetTimeSpanToArriveTiming(), 0);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected JudgeGrade HoldEndJudge(in JudgeGrade headGrade, in float ingoreTimeSec)
        {
            if (!IsJudged)
            {
                return headGrade;
            }

            return NoteJudgment.Hold(headGrade, JudgeDiff, Length, ingoreTimeSec, PlayerReleaseTimeSec);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected JudgeGrade HoldClassicEndJudge(in JudgeGrade headGrade,float offset)
        {
            if (!IsJudged)
            {
                return headGrade;
            }
            else if (headGrade.IsMissOrTooFast())
            {
                return headGrade;
            }

            var releaseTiming = ThisFrameSec - USERSETTING_JUDGE_OFFSET_SEC - offset;
            var diffSec = Timing + Length - releaseTiming;
            return NoteJudgment.ClassicHold(headGrade, diffSec);
        }
    }
}
