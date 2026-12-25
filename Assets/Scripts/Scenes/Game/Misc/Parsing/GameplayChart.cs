#nullable enable
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Settings;
using MajSimai;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MajdataPlay.Scenes.Game
{
    /// <summary>Shares the chart preparation steps of GamePlayManager between the two engine hosts.</summary>
    internal static class GameplayChart
    {
        /// <summary>Original acquisition margin added to the virtual BASS music stream.</summary>
        internal const float PreRollMargin = 0.5f;

        /// <summary>Seconds taken by the background to reach its configured brightness.</summary>
        private const float BackgroundFadeSeconds = 0.25f;

        /// <summary>Computes the lead-in shared by the original and converted chart players.</summary>
        /// <param name="setting">The configured number of seconds before music starts.</param>
        /// <param name="firstClockTiming">Time of the first answer clock on the chart.</param>
        /// <param name="firstNoteAppearTiming">The earliest appearance requiring an extended lead-in.</param>
        /// <returns>The time available for the chart lead-in, in seconds.</returns>
        internal static float GetLeadIn(int setting, float firstClockTiming, float firstNoteAppearTiming)
        {
            var leadInTime = setting.Clamp(1, 5);
            float extraTime = leadInTime;
            if (firstClockTiming < 0f)
            {
                extraTime = (-(float)firstClockTiming) + leadInTime;
            }
            if (firstNoteAppearTiming < 0f)
            {
                extraTime = MathF.Min(extraTime, (-firstNoteAppearTiming + leadInTime));
            }
            return extraTime;
        }

        /// <summary>Aligns a sampled audio timestamp with the input clock used for this frame.</summary>
        /// <param name="position">Playback position in output seconds.</param>
        /// <param name="sampleTicks">Input clock midpoint of the playback position query.</param>
        /// <param name="frameTicks">Input clock timestamp paired with the timeline sample.</param>
        /// <param name="preRoll">Whether the stream can report negative chart positions.</param>
        /// <returns>The original heard position corrected for the sampling delay.</returns>
        internal static double AlignHeardPosition(double position, long sampleTicks, long frameTicks, bool preRoll)
        {
            if (frameTicks <= 0)
            {
                return position;
            }
            var sampleDelay = InputClock.SecondsBetween(frameTicks, sampleTicks);
            return preRoll ? position - sampleDelay : Math.Max(0, position - sampleDelay);
        }

        /// <summary>Reads the original audio and display offsets in the configured timing unit.</summary>
        /// <param name="user">Current player settings.</param>
        /// <param name="system">Device settings.</param>
        /// <param name="chart">Stored settings for this chart.</param>
        /// <returns>Audio and display offsets in seconds.</returns>
        internal static (float Audio, float Display) GetOffsets(UserSetting user, SystemSetting system, ChartSetting chart)
        {
            float audio;
            float display;
            if (user.Judge.OffsetUnit == OffsetUnitOption.Second)
            {
                audio = user.Judge.AudioOffset;
                audio += chart.AudioOffset;
                display = system.Debug.DisplayOffset;
            }
            else
            {
                audio = user.Judge.AudioOffset * MajEnv.FRAME_LENGTH_SEC;
                audio += chart.AudioOffset * MajEnv.FRAME_LENGTH_SEC;
                display = system.Debug.DisplayOffset * MajEnv.FRAME_LENGTH_SEC;
            }
            return (audio, display);
        }

        /// <summary>Applies the original game modifiers and timing adjustments in source order.</summary>
        /// <param name="chart">Parsed chart after any range selection.</param>
        /// <param name="mods">Active modifiers, including course overrides.</param>
        /// <param name="audioOffset">Sum of file, chart and user audio offsets in seconds.</param>
        /// <param name="displayOffset">Display delay in seconds.</param>
        /// <returns>The chart used by the note loader and answer track.</returns>
        /// <exception cref="EmptyChartException">No notes remain after range selection and conversion.</exception>
        internal static SimaiChart ApplyModifiers(SimaiChart chart, in GameModInfo mods, float audioOffset, float displayOffset)
        {
            chart = chart.AddOffset(audioOffset);
            if (mods.PlaybackSpeed != 1)
            {
                chart = chart.Scale(mods.PlaybackSpeed);
            }
            if (mods.AllBreak)
            {
                chart = chart.ConvertToBreak();
            }
            if (mods.AllEx)
            {
                chart = chart.ConvertToEx();
            }
            if (mods.AllTouch)
            {
                chart = chart.ConvertToTouch();
            }
            if (chart.IsEmpty)
            {
                throw new EmptyChartException();
            }
            return chart.AddOffset(-displayOffset);
        }

        /// <summary>Reads the video commands of a chart file and reports unusable values.</summary>
        /// <param name="commands">All commands of the loaded file.</param>
        /// <returns>The first video position and the delay after opening the scene, in seconds.</returns>
        internal static (float Seek, float Wait) GetVideoTiming(IEnumerable<SimaiCommand> commands)
        {
            var seek = 0f;
            var wait = 0f;
            var mvSeekCmd = commands.FirstOrDefault(x => x.Prefix == "mv_seek");
            var mvWaitCmd = commands.FirstOrDefault(x => x.Prefix == "mv_wait");
            if (float.TryParse(mvSeekCmd.Value, out var offsetSec))
            {
                if (offsetSec < 0)
                {
                    MajDebug.LogWarning($"Invalid \"&mv_seek\" value: {offsetSec}. Value must be non-negative. Ignored.");
                }
                else
                {
                    seek = offsetSec;
                }
            }
            else
            {
                MajDebug.LogWarning($"Failed to parse \"&mv_seek\" value: {mvSeekCmd.Value}");
            }
            if (float.TryParse(mvWaitCmd.Value, out var waitTimeSec))
            {
                if (waitTimeSec < 0)
                {
                    MajDebug.LogWarning($"Invalid \"&mv_wait\" value: {waitTimeSec}. Value must be non-negative. Ignored.");
                }
                else
                {
                    wait = waitTimeSec;
                }
            }
            else
            {
                MajDebug.LogWarning($"Failed to parse \"&mv_wait\" value: {mvSeekCmd.Value}");
            }
            return (seek, wait);
        }

        /// <summary>Gets the media position at which the background video starts.</summary>
        /// <param name="startSeconds">Start of the played range in the original track.</param>
        /// <param name="seekSeconds">Position requested by the chart.</param>
        /// <param name="playbackSpeed">Source seconds per playback second.</param>
        /// <returns>The first video position in seconds.</returns>
        internal static float GetVideoStart(float startSeconds, float seekSeconds, float playbackSpeed)
        {
            return startSeconds + (seekSeconds * playbackSpeed);
        }

        /// <summary>Gets the background fade during the lead-in.</summary>
        /// <param name="time">Current chart time, negative before the music starts.</param>
        /// <param name="firstClockTiming">Time of the first answer clock on the chart.</param>
        /// <returns>The fraction of the configured brightness from zero to one.</returns>
        internal static float GetBackgroundFade(float time, float firstClockTiming)
        {
            var start = MathF.Min(firstClockTiming, -BackgroundFadeSeconds);
            return ((time - start) / BackgroundFadeSeconds).Clamp(0f, 1f);
        }

        /// <summary>Describes the progress of the note loader on the loading canvas.</summary>
        /// <param name="progress">Fraction of the chart loaded so far.</param>
        /// <returns>The localized text including the percentage.</returns>
        internal static string GetLoadingText(double progress)
        {
            return $"{"MAJTEXT_LOADING_CHART".i18n()}...\n{progress * 100:F2}%";
        }

        /// <summary>Describes an error raised by the note loader.</summary>
        /// <param name="error">The original exception.</param>
        /// <returns>The localized text including the message of the exception.</returns>
        internal static string GetLoadFailureText(Exception error)
        {
            return $"{"MAJTEXT_ERR_LOAD_CHART_FAILED".i18n()}\n{error.Message}%";
        }

        /// <summary>Gets whether the title of the center display is hidden after the start of the music.</summary>
        /// <param name="option">The configured center display.</param>
        /// <returns>True for the scores, whose value explains itself.</returns>
        internal static bool HidesInfoHeader(BGInfoOption option)
        {
            switch (option)
            {
                case BGInfoOption.Achievement_101:
                case BGInfoOption.Achievement_100:
                case BGInfoOption.Achievement:
                case BGInfoOption.AchievementClassical:
                case BGInfoOption.AchievementClassical_100:
                case BGInfoOption.S_Border:
                case BGInfoOption.SS_Border:
                case BGInfoOption.SSS_Border:
                case BGInfoOption.MyBest:
                case BGInfoOption.DXScore:
                    return true;
                case BGInfoOption.CPCombo:
                case BGInfoOption.PCombo:
                case BGInfoOption.Combo:
                case BGInfoOption.DXScoreRank:
                case BGInfoOption.Diff:
                default:
                    return false;
            }
        }

        /// <summary>Converts the configured tap speed to the original world-space movement rate.</summary>
        /// <param name="configuredSpeed">Signed speed shown in the settings UI.</param>
        /// <returns>Signed world units per second.</returns>
        internal static float GetNoteSpeed(float configuredSpeed)
        {
            var tapSpeed = Math.Abs(configuredSpeed);

            if (configuredSpeed < 0)
            {
                return -((float)(107.25 / (71.4184491 * MathF.Pow(tapSpeed + 0.9975f, -0.985558604f))));
            }
            else
            {
                return ((float)(107.25 / (71.4184491 * MathF.Pow(tapSpeed + 0.9975f, -0.985558604f))));
            }
        }

        /// <summary>Gets the original practice window around a speed-adjusted playback time.</summary>
        /// <param name="gameTime">Playback clock in seconds.</param>
        /// <param name="playbackSpeed">Source seconds per playback second.</param>
        /// <param name="trackLength">Duration in source seconds.</param>
        /// <returns>The selected range within the original track.</returns>
        internal static Range<double> GetFastPracticeRange(double gameTime, double playbackSpeed, double trackLength)
        {
            var position = Math.Min(Math.Max(gameTime * playbackSpeed, 0d), trackLength);
            return new Range<double>(Math.Max(position - 5d, 0d), Math.Min(position + 10d, trackLength));
        }

        /// <summary>Applies the source course overrides without mutating the player's settings.</summary>
        /// <param name="mods">Current game and system options.</param>
        /// <param name="danInfo">Loaded course definition.</param>
        /// <returns>The effective game modifiers for the current course.</returns>
        internal static GameModInfo WithDanSettings(in GameModInfo mods, DanInfo danInfo)
        {
            var playbackSpeed = mods.PlaybackSpeed;
            var isAllBreak = mods.AllBreak;
            var isAllEx = mods.AllEx;
            var isAllTouch = mods.AllTouch;
            var isUseButtonRingForTouch = mods.ButtonRingForTouch;
            var isSlideNoHead = mods.SlideNoHead;
            var isSlideNoTrack = mods.SlideNoTrack;
            var autoplayMode = mods.AutoPlay;
            var judgeStyle = mods.JudgeStyle;
            var subdivideSlideJudgeGrade = mods.SubdivideSlideJudgeGrade;
            var noteMask = mods.NoteMask;
            foreach (var (k, v) in danInfo.Mods)
            {
                switch (k)
                {
                    case "PlaybackSpeed":
                        {
                            if (v.Type == JTokenType.Float || v.Type == JTokenType.Integer)
                            {
                                playbackSpeed = v.ToObject<float>();
                            }
                            else if (float.TryParse(v.ToString(), out var playbackSpeed1))
                            {
                                playbackSpeed = playbackSpeed1;
                            }
                        }
                        break;
                    case "AllBreak":
                    case "AllEx":
                    case "AllTouch":
                    case "ButtonRingForTouch":
                    case "IsSlideNoHead":
                    case "IsSlideNoTrack":
                    case "SubdivideSlideJudgeGrade":
                        {
                            if (v.Type == JTokenType.Boolean)
                            {
                                bool value = v.ToObject<bool>();
                                switch (k)
                                {
                                    case "AllBreak":
                                        isAllBreak = value;
                                        break;
                                    case "AllEx":
                                        isAllEx = value;
                                        break;
                                    case "AllTouch":
                                        isAllTouch = value;
                                        break;
                                    case "ButtonRingForTouch":
                                        isUseButtonRingForTouch = value;
                                        break;
                                    case "IsSlideNoHead":
                                        isSlideNoHead = value;
                                        break;
                                    case "IsSlideNoTrack":
                                        isSlideNoTrack = value;
                                        break;
                                    case "SubdivideSlideJudgeGrade":
                                        subdivideSlideJudgeGrade = value;
                                        break;
                                }
                            }
                            else if (bool.TryParse(v.ToString(), out var boolValue))
                            {
                                switch (k)
                                {
                                    case "AllBreak":
                                        isAllBreak = boolValue;
                                        break;
                                    case "AllEx":
                                        isAllEx = boolValue;
                                        break;
                                    case "AllTouch":
                                        isAllTouch = boolValue;
                                        break;
                                    case "ButtonRingForTouch":
                                        isUseButtonRingForTouch = boolValue;
                                        break;
                                    case "IsSlideNoHead":
                                        isSlideNoHead = boolValue;
                                        break;
                                    case "IsSlideNoTrack":
                                        isSlideNoTrack = boolValue;
                                        break;
                                    case "SubdivideSlideJudgeGrade":
                                        subdivideSlideJudgeGrade = boolValue;
                                        break;
                                }
                            }
                        }
                        break;
                    case "AutoPlay":
                        {
                            if (v.Type == JTokenType.Integer)
                            {
                                autoplayMode = (AutoplayModeOption)v.ToObject<int>();
                            }
                            else if (Enum.TryParse<AutoplayModeOption>(v.ToString(), out var autoplayMode1))
                            {
                                autoplayMode = autoplayMode1;
                            }
                        }
                        break;
                    case "JudgeStyle":
                        {
                            if (v.Type == JTokenType.Integer)
                            {
                                judgeStyle = (JudgeStyleOption)v.ToObject<int>();
                            }
                            else if (Enum.TryParse<JudgeStyleOption>(v.ToString(), out var judgeStyle1))
                            {
                                judgeStyle = judgeStyle1;
                            }
                        }
                        break;
                    case "NoteMask":
                        noteMask = v.ToString();
                        break;
                }
            }
            return new GameModInfo(mods)
            {
                PlaybackSpeed = playbackSpeed,
                AllBreak = isAllBreak,
                AllEx = isAllEx,
                AllTouch = isAllTouch,
                ButtonRingForTouch = isUseButtonRingForTouch,
                SlideNoHead = isSlideNoHead,
                SlideNoTrack = isSlideNoTrack,
                AutoPlay = autoplayMode,
                JudgeStyle = judgeStyle,
                NoteMask = noteMask,
                SubdivideSlideJudgeGrade = subdivideSlideJudgeGrade
            };
        }
    }
}
