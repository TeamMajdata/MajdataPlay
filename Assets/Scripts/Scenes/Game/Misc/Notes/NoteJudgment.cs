#nullable enable
using MajdataPlay.Extensions;
using MajdataPlay.Numerics;
using MajdataPlay.Settings;
using System;
using System.Runtime.CompilerServices;

namespace MajdataPlay.Scenes.Game.Notes
{
    /// <summary>Grades the timing and hold samples collected by either engine before applying modifiers.</summary>
    internal static class NoteJudgment
    {
        /// <summary>Resolves the configured autoplay grade and directional timing indicator from NoteDrop.</summary>
        /// <param name="autoplayGrade">The grade supplied by the note controller.</param>
        /// <param name="style">The effective style for this note.</param>
        /// <param name="randomizer">The controller's generator for the random grade option.</param>
        /// <param name="diff">The signed timing indicator in milliseconds.</param>
        /// <returns>The grade reported by the original autoplay controller.</returns>
        internal static JudgeGrade Autoplay(JudgeGrade autoplayGrade, JudgeStyleOption style, Random randomizer, out float diff)
        {
            JudgeGrade result;
            if (((int)autoplayGrade).InRange(0, 14))
            {
                result = autoplayGrade;
            }
            else
            {
                result = (JudgeGrade)randomizer.Next(0, 15);
            }
            ConvertJudgeGrade(style, ref result);
            diff = result switch
            {
                < JudgeGrade.Perfect => 1,
                > JudgeGrade.Perfect => -1,
                _ => 0
            };
            return result;
        }

        /// <summary>Adjusts a timing grade with the same style rules in both engines.</summary>
        /// <param name="judgeStyle">Effective style after applying the course options.</param>
        /// <param name="grade">The grade to adjust.</param>
        internal static void ConvertJudgeGrade(JudgeStyleOption judgeStyle, ref JudgeGrade grade)
        {
            switch (judgeStyle)
            {
                case JudgeStyleOption.MAJI:
                    ConvertToMAJI(ref grade);
                    break;
                case JudgeStyleOption.GACHI:
                    ConvertToGACHI(ref grade);
                    break;
                case JudgeStyleOption.GORI:
                    ConvertToGORI(ref grade);
                    break;
                case JudgeStyleOption.DEFAULT:
                default:
                    return;
            }
        }
        /// <summary>Applies the source MAJI judgment style.</summary>
        /// <param name="judgeType">The grade to adjust in place.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ConvertToMAJI(ref JudgeGrade judgeType)
        {
            var isFast = (int)judgeType > 7;
            switch (judgeType)
            {
                case JudgeGrade.LateGreat:
                case JudgeGrade.LateGreat2nd:
                case JudgeGrade.LateGreat3rd:
                case JudgeGrade.FastGreat:
                case JudgeGrade.FastGreat2nd:
                case JudgeGrade.FastGreat3rd:
                    if (isFast)
                    {
                        judgeType = JudgeGrade.FastGood;
                    }
                    else
                    {
                        judgeType = JudgeGrade.LateGood;
                    }

                    break;
                case JudgeGrade.LatePerfect3rd:
                case JudgeGrade.FastPerfect3rd:
                    if (isFast)
                    {
                        judgeType = JudgeGrade.FastGreat;
                    }
                    else
                    {
                        judgeType = JudgeGrade.LateGreat;
                    }

                    break;
                default:
                    if (judgeType > JudgeGrade.Perfect)
                    {
                        judgeType = JudgeGrade.TooFast;
                    }
                    else if (judgeType < JudgeGrade.Perfect)
                    {
                        judgeType = JudgeGrade.Miss;
                    }

                    break;
                case JudgeGrade.LatePerfect2nd:
                case JudgeGrade.FastPerfect2nd:
                case JudgeGrade.Perfect:
                case JudgeGrade.Miss:
                case JudgeGrade.TooFast:
                    return;
            }
        }
        /// <summary>Applies the source GACHI judgment style.</summary>
        /// <param name="judgeType">The grade to adjust in place.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ConvertToGACHI(ref JudgeGrade judgeType)
        {
            var isFast = (int)judgeType > 7;
            switch (judgeType)
            {
                case JudgeGrade.LatePerfect3rd:
                case JudgeGrade.FastPerfect3rd:
                    if (isFast)
                    {
                        judgeType = JudgeGrade.FastGood;
                    }
                    else
                    {
                        judgeType = JudgeGrade.LateGood;
                    }

                    break;
                case JudgeGrade.LatePerfect2nd:
                case JudgeGrade.FastPerfect2nd:
                    if (isFast)
                    {
                        judgeType = JudgeGrade.FastGreat;
                    }
                    else
                    {
                        judgeType = JudgeGrade.LateGreat;
                    }

                    break;
                default:
                    if (judgeType > JudgeGrade.Perfect)
                    {
                        judgeType = JudgeGrade.TooFast;
                    }
                    else if (judgeType < JudgeGrade.Perfect)
                    {
                        judgeType = JudgeGrade.Miss;
                    }

                    break;
                case JudgeGrade.Perfect:
                case JudgeGrade.Miss:
                    return;
            }
        }
        /// <summary>Applies the source GORI judgment style.</summary>
        /// <param name="judgeType">The grade to adjust in place.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ConvertToGORI(ref JudgeGrade judgeType)
        {
            switch (judgeType)
            {
                case JudgeGrade.Perfect:
                case JudgeGrade.Miss:
                    return;
                default:
                    if (judgeType > JudgeGrade.Perfect)
                    {
                        judgeType = JudgeGrade.TooFast;
                    }
                    else if (judgeType < JudgeGrade.Perfect)
                    {
                        judgeType = JudgeGrade.Miss;
                    }

                    break;
            }
        }

        /// <summary>Defines the tap judge seg 1st perfect threshold in milliseconds.</summary>
        internal const float TAP_JUDGE_SEG_1ST_PERFECT_MSEC = 1 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the tap judge seg 2nd perfect threshold in milliseconds.</summary>
        internal const float TAP_JUDGE_SEG_2ND_PERFECT_MSEC = 2 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the tap judge seg 3rd perfect threshold in milliseconds.</summary>
        internal const float TAP_JUDGE_SEG_3RD_PERFECT_MSEC = 3 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the tap judge seg 1st great threshold in milliseconds.</summary>
        internal const float TAP_JUDGE_SEG_1ST_GREAT_MSEC = 4 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the tap judge seg 2nd great threshold in milliseconds.</summary>
        internal const float TAP_JUDGE_SEG_2ND_GREAT_MSEC = 5 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the tap judge seg 3rd great threshold in milliseconds.</summary>
        internal const float TAP_JUDGE_SEG_3RD_GREAT_MSEC = 6 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the tap judge good area threshold in milliseconds.</summary>
        internal const float TAP_JUDGE_GOOD_AREA_MSEC = 9 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the touch judge seg 1st perfect threshold in milliseconds.</summary>
        internal const float TOUCH_JUDGE_SEG_1ST_PERFECT_MSEC = 9 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the touch judge seg 2nd perfect threshold in milliseconds.</summary>
        internal const float TOUCH_JUDGE_SEG_2ND_PERFECT_MSEC = 10.5f * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the touch judge seg 3rd perfect threshold in milliseconds.</summary>
        internal const float TOUCH_JUDGE_SEG_3RD_PERFECT_MSEC = 12 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the touch judge seg 1st great threshold in milliseconds.</summary>
        internal const float TOUCH_JUDGE_SEG_1ST_GREAT_MSEC = 13 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the touch judge seg 2nd great threshold in milliseconds.</summary>
        internal const float TOUCH_JUDGE_SEG_2ND_GREAT_MSEC = 14 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the touch judge seg 3rd great threshold in milliseconds.</summary>
        internal const float TOUCH_JUDGE_SEG_3RD_GREAT_MSEC = 15 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the touch judge good area threshold in milliseconds.</summary>
        internal const float TOUCH_JUDGE_GOOD_AREA_MSEC = 18 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic fast seg 1st perfect msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_FAST_SEG_1ST_PERFECT_MSEC = 4 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic fast seg 2nd perfect msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_FAST_SEG_2ND_PERFECT_MSEC = 8 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic fast seg 3rd perfect msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_FAST_SEG_3RD_PERFECT_MSEC = 12 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic fast seg 1st great msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_FAST_SEG_1ST_GREAT_MSEC = 16 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic fast seg 2nd great msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_FAST_SEG_2ND_GREAT_MSEC = 20 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic fast seg 3rd great msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_FAST_SEG_3RD_GREAT_MSEC = 24 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic late seg 1st perfect msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_LATE_SEG_1ST_PERFECT_MSEC = 4 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic late seg 2nd perfect msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_LATE_SEG_2ND_PERFECT_MSEC = 8 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic late seg 3rd perfect msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_LATE_SEG_3RD_PERFECT_MSEC = 12 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic late seg 1st great msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_LATE_SEG_1ST_GREAT_MSEC = 16 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic late seg 2nd great msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_LATE_SEG_2ND_GREAT_MSEC = 20 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source slide judge classic late seg 3rd great msec value.</summary>
        internal const float SLIDE_JUDGE_CLASSIC_LATE_SEG_3RD_GREAT_MSEC = 24 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source hold state none value.</summary>
        internal const int HOLD_STATE_NONE = -1;

        /// <summary>Source hold state released value.</summary>
        internal const int HOLD_STATE_RELEASED = 0;

        /// <summary>Source hold state pressed value.</summary>
        internal const int HOLD_STATE_PRESSED = 1;

        /// <summary>Source hold classic end judge perfect fast area msec value.</summary>
        internal const float HOLD_CLASSIC_END_JUDGE_PERFECT_FAST_AREA_MSEC = 9 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source hold classic end judge perfect late area msec value.</summary>
        internal const float HOLD_CLASSIC_END_JUDGE_PERFECT_LATE_AREA_MSEC = 14 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Source classic hold allow over length sec value.</summary>
        internal const float CLASSIC_HOLD_ALLOW_OVER_LENGTH_SEC = 20 * MajEnv.FRAME_LENGTH_SEC;

        /// <summary>Determines whether the release duration includes the last hold frame.</summary>
        /// <param name="state">The state of the last body sample.</param>
        /// <param name="grade">Judgment at the head of the hold.</param>
        /// <returns>True when the final frame is an unpressed sample.</returns>
        internal static bool CountLastRelease(int state, JudgeGrade grade)
        {
            return state == HOLD_STATE_RELEASED || (state == HOLD_STATE_NONE && grade == JudgeGrade.Miss);
        }

        /// <summary>Grades a classic hold release and keeps the worse of the head and tail.</summary>
        /// <param name="headGrade">The judgment of the hold head.</param>
        /// <param name="diffSec">Seconds from release until the tail, positive for an early release.</param>
        /// <returns>The classic grade for the whole hold.</returns>
        internal static JudgeGrade ClassicHold(JudgeGrade headGrade, float diffSec)
        {
            if (headGrade.IsMissOrTooFast())
            {
                return headGrade;
            }
            var isFast = diffSec > 0;
            var diffMSec = MathF.Abs(diffSec) * 1000;
            var endGrade = JudgeGrade.Miss;

            if (isFast)
            {
                if(diffMSec < HOLD_CLASSIC_END_JUDGE_PERFECT_FAST_AREA_MSEC)
                {
                    endGrade = JudgeGrade.Perfect;
                }
                else
                {
                    endGrade = JudgeGrade.FastGood;
                }
            }
            else
            {
                if (diffMSec < HOLD_CLASSIC_END_JUDGE_PERFECT_LATE_AREA_MSEC)
                {
                    endGrade = JudgeGrade.Perfect;
                }
                else
                {
                    endGrade = JudgeGrade.LateGood;
                }
            }

            var num = Math.Abs(7 - (int)headGrade);
            var endNum = Math.Abs(7 - (int)endGrade);
            if (endNum > num) // 取最差判定
            {
                return endGrade;
            }
            else
            {
                return headGrade;
            }
        }

        /// <summary>Grades a classic slide using the original fixed early and late windows.</summary>
        /// <param name="diffSec">Time of the final sensor minus the judgment target in seconds.</param>
        /// <returns>The slide grade before the style and subdivision rules.</returns>
        internal static JudgeGrade ClassicSlide(float diffSec)
        {
            var isFast = diffSec < 0;
            var diffMSec = MathF.Abs(diffSec) * 1000;
            var judge = JudgeGrade.Miss;
            if (isFast)
            {
                judge = diffMSec switch
                {
                    <= SLIDE_JUDGE_CLASSIC_FAST_SEG_1ST_PERFECT_MSEC => JudgeGrade.Perfect,
                    <= SLIDE_JUDGE_CLASSIC_FAST_SEG_2ND_PERFECT_MSEC => JudgeGrade.FastPerfect2nd,
                    <= SLIDE_JUDGE_CLASSIC_FAST_SEG_3RD_PERFECT_MSEC => JudgeGrade.FastPerfect3rd,
                    <= SLIDE_JUDGE_CLASSIC_FAST_SEG_1ST_GREAT_MSEC => JudgeGrade.FastGreat,
                    <= SLIDE_JUDGE_CLASSIC_FAST_SEG_2ND_GREAT_MSEC => JudgeGrade.FastGreat2nd,
                    <= SLIDE_JUDGE_CLASSIC_FAST_SEG_3RD_GREAT_MSEC => JudgeGrade.FastGreat3rd,
                    _ => JudgeGrade.FastGood
                };
            }
            else
            {
                judge = diffMSec switch
                {
                    <= SLIDE_JUDGE_CLASSIC_LATE_SEG_1ST_PERFECT_MSEC => JudgeGrade.Perfect,
                    <= SLIDE_JUDGE_CLASSIC_LATE_SEG_2ND_PERFECT_MSEC => JudgeGrade.LatePerfect2nd,
                    <= SLIDE_JUDGE_CLASSIC_LATE_SEG_3RD_PERFECT_MSEC => JudgeGrade.LatePerfect3rd,
                    <= SLIDE_JUDGE_CLASSIC_LATE_SEG_1ST_GREAT_MSEC => JudgeGrade.LateGreat,
                    <= SLIDE_JUDGE_CLASSIC_LATE_SEG_2ND_GREAT_MSEC => JudgeGrade.LateGreat2nd,
                    <= SLIDE_JUDGE_CLASSIC_LATE_SEG_3RD_GREAT_MSEC => JudgeGrade.LateGreat3rd,
                    _ => JudgeGrade.LateGood
                };
            }
            return judge;
        }

        /// <summary>Defines the hold head ignore length threshold in seconds.</summary>
        internal const float HOLD_HEAD_IGNORE_LENGTH_SEC = 6 * MajEnv.FRAME_LENGTH_SEC;

        /// <summary>Defines the hold tail ignore length threshold in seconds.</summary>
        internal const float HOLD_TAIL_IGNORE_LENGTH_SEC = 12 * MajEnv.FRAME_LENGTH_SEC;

        /// <summary>Defines the touch hold head ignore length threshold in seconds.</summary>
        internal const float TOUCH_HOLD_HEAD_IGNORE_LENGTH_SEC = 15 * MajEnv.FRAME_LENGTH_SEC;

        /// <summary>Defines the touch hold tail ignore length threshold in seconds.</summary>
        internal const float TOUCH_HOLD_TAIL_IGNORE_LENGTH_SEC = 12 * MajEnv.FRAME_LENGTH_SEC;

        /// <summary>Defines the deluxe hold release ignore time threshold in seconds.</summary>
        internal const float DELUXE_HOLD_RELEASE_IGNORE_TIME_SEC = 2 * MajEnv.FRAME_LENGTH_SEC;

        /// <summary>Defines the slide judge maximum allowed ext length threshold in milliseconds.</summary>
        internal const float SLIDE_JUDGE_MAXIMUM_ALLOWED_EXT_LENGTH_MSEC = 22 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the slide judge seg base 3rd perfect threshold in milliseconds.</summary>
        internal const float SLIDE_JUDGE_SEG_BASE_3RD_PERFECT_MSEC = 14 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the slide judge seg 1st great threshold in milliseconds.</summary>
        internal const float SLIDE_JUDGE_SEG_1ST_GREAT_MSEC = 21 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the slide judge seg 2nd great threshold in milliseconds.</summary>
        internal const float SLIDE_JUDGE_SEG_2ND_GREAT_MSEC = 25 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the slide judge seg 3rd great threshold in milliseconds.</summary>
        internal const float SLIDE_JUDGE_SEG_3RD_GREAT_MSEC = 29 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Defines the slide judge good area threshold in milliseconds.</summary>
        internal const float SLIDE_JUDGE_GOOD_AREA_MSEC = 36 * MajEnv.FRAME_LENGTH_MSEC;

        /// <summary>Grades a tap or the head of a hold inside its judgment window.</summary>
        /// <param name="diffSec">The press time minus the note time in seconds.</param>
        /// <param name="isEx">Whether EX upgrades the press to a critical perfect.</param>
        /// <returns>The grade before judgment style conversion.</returns>
        internal static JudgeGrade Tap(float diffSec, bool isEx)
        {
            var isFast = diffSec < 0;
            var diffMSec = MathF.Abs(diffSec * 1000);
            var result = diffMSec switch
            {
                <= TAP_JUDGE_SEG_1ST_PERFECT_MSEC => JudgeGrade.Perfect,
                <= TAP_JUDGE_SEG_2ND_PERFECT_MSEC => isFast ? JudgeGrade.FastPerfect2nd : JudgeGrade.LatePerfect2nd,
                <= TAP_JUDGE_SEG_3RD_PERFECT_MSEC => isFast ? JudgeGrade.FastPerfect3rd : JudgeGrade.LatePerfect3rd,
                <= TAP_JUDGE_SEG_1ST_GREAT_MSEC => isFast ? JudgeGrade.FastGreat : JudgeGrade.LateGreat,
                <= TAP_JUDGE_SEG_2ND_GREAT_MSEC => isFast ? JudgeGrade.FastGreat2nd : JudgeGrade.LateGreat2nd,
                <= TAP_JUDGE_SEG_3RD_GREAT_MSEC => isFast ? JudgeGrade.FastGreat3rd : JudgeGrade.LateGreat3rd,
                _ => isFast ? JudgeGrade.FastGood : JudgeGrade.LateGood
            };

            if (isEx)
            {
                result = JudgeGrade.Perfect;
            }
            return result;
        }

        /// <summary>Grades a touch inside its asymmetric judgment window.</summary>
        /// <param name="diffMSec">The absolute timing difference in milliseconds.</param>
        /// <returns>The touch head grade.</returns>
        internal static JudgeGrade Touch(float diffMSec)
        {
            return diffMSec switch
            {
                <= TOUCH_JUDGE_SEG_1ST_PERFECT_MSEC => JudgeGrade.Perfect,
                <= TOUCH_JUDGE_SEG_2ND_PERFECT_MSEC => JudgeGrade.LatePerfect2nd,
                <= TOUCH_JUDGE_SEG_3RD_PERFECT_MSEC => JudgeGrade.LatePerfect3rd,
                <= TOUCH_JUDGE_SEG_1ST_GREAT_MSEC => JudgeGrade.LateGreat,
                <= TOUCH_JUDGE_SEG_2ND_GREAT_MSEC => JudgeGrade.LateGreat2nd,
                <= TOUCH_JUDGE_SEG_3RD_GREAT_MSEC => JudgeGrade.LateGreat3rd,
                _ => JudgeGrade.LateGood
            };
        }

        /// <summary>Grades a completed modern slide against the last sensor timing.</summary>
        /// <remarks>Original modern slide judgment by Minepig.</remarks>
        /// <param name="diffSec">The signed difference from the judgment time in seconds.</param>
        /// <param name="lastWaitTimeSec">The time between the judgment point and the end of the slide.</param>
        /// <returns>The slide grade before judgment style conversion.</returns>
        internal static JudgeGrade Slide(float diffSec, float lastWaitTimeSec)
        {
            var stayTimeMSec = lastWaitTimeSec * 1000;

            var isFast = diffSec < 0;
            var diffMSec = MathF.Abs(diffSec) * 1000;
            var ext = MathF.Min(stayTimeMSec / 4, SLIDE_JUDGE_MAXIMUM_ALLOWED_EXT_LENGTH_MSEC);
            var JUDGE_SEG_3RD_PERFECT_MSEC = SLIDE_JUDGE_SEG_BASE_3RD_PERFECT_MSEC + ext;
            var JUDGE_SEG_1ST_PERFECT_MSEC = JUDGE_SEG_3RD_PERFECT_MSEC * 0.333333f;
            var JUDGE_SEG_2ND_PERFECT_MSEC = JUDGE_SEG_3RD_PERFECT_MSEC * 0.666666f;

            return diffMSec switch
            {
                _ when diffMSec <= JUDGE_SEG_1ST_PERFECT_MSEC => JudgeGrade.Perfect,
                _ when diffMSec <= JUDGE_SEG_2ND_PERFECT_MSEC => isFast ? JudgeGrade.FastPerfect2nd : JudgeGrade.LatePerfect2nd,
                _ when diffMSec <= JUDGE_SEG_3RD_PERFECT_MSEC => isFast ? JudgeGrade.FastPerfect3rd : JudgeGrade.LatePerfect3rd,
                <= SLIDE_JUDGE_SEG_1ST_GREAT_MSEC => isFast ? JudgeGrade.FastGreat : JudgeGrade.LateGreat,
                <= SLIDE_JUDGE_SEG_2ND_GREAT_MSEC => isFast ? JudgeGrade.FastGreat2nd : JudgeGrade.LateGreat2nd,
                <= SLIDE_JUDGE_SEG_3RD_GREAT_MSEC => isFast ? JudgeGrade.FastGreat3rd : JudgeGrade.LateGreat3rd,
                _ => isFast ? JudgeGrade.FastGood : JudgeGrade.LateGood
            };
        }

        /// <summary>Combines the slide perfect grades when subdivision is disabled.</summary>
        /// <param name="result">The grade to adjust before reporting the slide.</param>
        internal static void CorrectSlideGrade(ref JudgeGrade result)
        {
            switch (result)
            {
                case JudgeGrade.LatePerfect3rd:
                case JudgeGrade.LatePerfect2nd:
                case JudgeGrade.FastPerfect2nd:
                case JudgeGrade.FastPerfect3rd:
                    result = JudgeGrade.Perfect;
                    break;
            }
        }

        /// <summary>Combines a hold head judgment with the measured body coverage.</summary>
        /// <param name="headGrade">The grade of the initial press.</param>
        /// <param name="headDiff">The signed head timing difference in milliseconds.</param>
        /// <param name="length">The duration of the note in seconds.</param>
        /// <param name="ignoredSeconds">The combined head and tail grace periods.</param>
        /// <param name="releaseSeconds">The time released during the scored part.</param>
        /// <returns>The final modern hold or touch hold grade.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The head grade is unknown.</exception>
        internal static JudgeGrade Hold(JudgeGrade headGrade, float headDiff, float length,
                                        float ignoredSeconds, float releaseSeconds)
        {
            var realityHT = (length - ignoredSeconds).Clamp(0, length - 0.3f);
            var percent = ((realityHT - releaseSeconds) / realityHT).Clamp(0, 1);

            if (realityHT <= 0)
            {
                return headGrade;
            }
            //See also: https://www.bilibili.com/opus/694985211225571337/
            var pressGrade = percent switch
            {
                >= 1f => 0,   // >= 100%
                >= 0.67f => 1,// [0.67, 1)
                >= 0.33f => 2,// [0.33, 0.67)
                >= 0.05f => 3,// [0.05, 0.33)
                _ => 4,       // [0, 0.05)
            };

            switch (pressGrade)
            {
                case 0:// >= 100%
                    {
                        switch (headGrade)
                        {
                            case JudgeGrade.LatePerfect3rd:
                            case JudgeGrade.LatePerfect2nd:
                            case JudgeGrade.Perfect:
                            case JudgeGrade.FastPerfect2nd:
                            case JudgeGrade.FastPerfect3rd:
                                return headGrade;
                            case JudgeGrade.LateGood:
                            case JudgeGrade.LateGreat3rd:
                            case JudgeGrade.LateGreat2nd:
                            case JudgeGrade.LateGreat:
                                return JudgeGrade.LateGreat;
                            case JudgeGrade.FastGreat:
                            case JudgeGrade.FastGreat2nd:
                            case JudgeGrade.FastGreat3rd:
                            case JudgeGrade.FastGood:
                                return JudgeGrade.FastGreat;
                            case JudgeGrade.Miss:
                                return JudgeGrade.LateGood;
                            case JudgeGrade.TooFast:
                                return JudgeGrade.FastGood;
                        }
                    }
                    break;
                case 1:// [0.67, 1)
                    {
                        switch (headGrade)
                        {
                            case JudgeGrade.Perfect:
                                if (headDiff >= 0)
                                {
                                    return JudgeGrade.LatePerfect2nd;
                                }
                                else
                                {
                                    return JudgeGrade.FastPerfect2nd;
                                }
                            case JudgeGrade.LatePerfect3rd:
                            case JudgeGrade.LatePerfect2nd:
                            case JudgeGrade.FastPerfect2nd:
                            case JudgeGrade.FastPerfect3rd:
                                return headGrade;
                            case JudgeGrade.LateGood:
                            case JudgeGrade.LateGreat3rd:
                            case JudgeGrade.LateGreat2nd:
                            case JudgeGrade.LateGreat:
                                return JudgeGrade.LateGreat;
                            case JudgeGrade.FastGreat:
                            case JudgeGrade.FastGreat2nd:
                            case JudgeGrade.FastGreat3rd:
                            case JudgeGrade.FastGood:
                                return JudgeGrade.FastGreat;
                            case JudgeGrade.Miss:
                                return JudgeGrade.LateGood;
                            case JudgeGrade.TooFast:
                                return JudgeGrade.FastGood;
                        }
                    }
                    break;
                case 2:// [0.33, 0.67)
                    {
                        switch (headGrade)
                        {
                            case JudgeGrade.Perfect:
                                if (headDiff >= 0)
                                {
                                    return JudgeGrade.LateGreat2nd;
                                }
                                else
                                {
                                    return JudgeGrade.FastGreat2nd;
                                }
                            case JudgeGrade.LateGood:
                            case JudgeGrade.LateGreat3rd:
                            case JudgeGrade.LateGreat2nd:
                            case JudgeGrade.LateGreat:
                            case JudgeGrade.LatePerfect3rd:
                            case JudgeGrade.LatePerfect2nd:
                                return JudgeGrade.LateGreat;
                            case JudgeGrade.FastPerfect2nd:
                            case JudgeGrade.FastPerfect3rd:
                            case JudgeGrade.FastGreat:
                            case JudgeGrade.FastGreat2nd:
                            case JudgeGrade.FastGreat3rd:
                            case JudgeGrade.FastGood:
                                return JudgeGrade.FastGreat;
                            case JudgeGrade.Miss:
                                return JudgeGrade.LateGood;
                            case JudgeGrade.TooFast:
                                return JudgeGrade.FastGood;
                        }
                    }
                    break;
                case 3:// [0.05, 0.33)
                    {
                        switch (headGrade)
                        {
                            case JudgeGrade.Perfect:
                                if (headDiff >= 0)
                                {
                                    return JudgeGrade.LateGood;
                                }
                                else
                                {
                                    return JudgeGrade.FastGood;
                                }
                            case JudgeGrade.Miss:
                            case JudgeGrade.LateGood:
                            case JudgeGrade.LateGreat3rd:
                            case JudgeGrade.LateGreat2nd:
                            case JudgeGrade.LateGreat:
                            case JudgeGrade.LatePerfect3rd:
                            case JudgeGrade.LatePerfect2nd:
                                return JudgeGrade.LateGood;
                            case JudgeGrade.FastPerfect2nd:
                            case JudgeGrade.FastPerfect3rd:
                            case JudgeGrade.FastGreat:
                            case JudgeGrade.FastGreat2nd:
                            case JudgeGrade.FastGreat3rd:
                            case JudgeGrade.FastGood:
                            case JudgeGrade.TooFast:
                                return JudgeGrade.FastGood;
                        }
                    }
                    break;
                case 4:// [0, 0.05)
                    {
                        switch (headGrade)
                        {
                            case JudgeGrade.Perfect:
                                if (headDiff >= 0)
                                {
                                    return JudgeGrade.LateGood;
                                }
                                else
                                {
                                    return JudgeGrade.FastGood;
                                }
                            case JudgeGrade.LateGood:
                            case JudgeGrade.LateGreat3rd:
                            case JudgeGrade.LateGreat2nd:
                            case JudgeGrade.LateGreat:
                            case JudgeGrade.LatePerfect3rd:
                            case JudgeGrade.LatePerfect2nd:
                                return JudgeGrade.LateGood;
                            case JudgeGrade.FastPerfect2nd:
                            case JudgeGrade.FastPerfect3rd:
                            case JudgeGrade.FastGreat:
                            case JudgeGrade.FastGreat2nd:
                            case JudgeGrade.FastGreat3rd:
                            case JudgeGrade.FastGood:
                                return JudgeGrade.FastGood;
                            case JudgeGrade.Miss:
                            case JudgeGrade.TooFast:
                                return headGrade;
                        }
                    }
                    break;
            }

            throw new ArgumentOutOfRangeException();
        }
    }
}
