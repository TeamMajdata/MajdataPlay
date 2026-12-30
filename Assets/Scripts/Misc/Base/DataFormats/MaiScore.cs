using AccountScore = MajdataNet.Client.Models.AccountScore;
using MajdataPlay.Collections;
using Sdk = MajdataNet.Client.Models;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Settings;
using System;

#nullable enable
namespace MajdataPlay
{
    /// <summary>Stores local achievements for one normalized difficulty chart, identified by its level hash.</summary>
    public class MaiScore
    {
        /// <summary>Gets or sets the best DX and classic accuracy.</summary>
        public Accurate Acc { get; set; }
        /// <summary>Gets or sets the best DX score.</summary>
        public long DXScore { get; set; }
        /// <summary>Gets or sets the maximum possible DX score of the latest play.</summary>
        public long TotalDXScore { get; set; }
        /// <summary>Gets or sets the fast judgment count of the latest play.</summary>
        public long Fast { get; set; }
        /// <summary>Gets or sets the late judgment count of the latest play.</summary>
        public long Late { get; set; }
        /// <summary>Gets the normalized difficulty chart's SHA-256 hash, or an empty value before it is known.</summary>
        public string LevelHash { get; init; } = string.Empty;
        /// <summary>Gets or sets the number of plays represented by this record.</summary>
        public long PlayCount { get; set; }
        /// <summary>Gets or sets the detailed judgments of the latest play.</summary>
        public JudgeDetail? JudgeDetail { get; set; }
        /// <summary>Gets the judgment style captured for a single play, or null for scores without a reported style.</summary>
        public JudgeStyleOption? JudgeStyle { get; init; }
        /// <summary>Gets or sets the local time of the latest play.</summary>
        public DateTime Timestamp { get; set; }
        /// <summary>Gets or sets the best combo state.</summary>
        public ComboState ComboState { get; set; }

        /// <summary>Copies a completed game into a local score record without incrementing the stored play count.</summary>
        /// <param name="result">The completed game and its judgments.</param>
        /// <param name="level">The difficulty whose level hash identifies the record.</param>
        /// <returns>A score containing this play's values.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The difficulty is outside the supported seven levels.</exception>
        public static MaiScore CreateFromResult(in GameResult result, ChartLevel level)
        {
            return new MaiScore
            {
                LevelHash = result.SongDetail.GetLevelHash(level) ?? string.Empty,
                Acc = result.Acc,
                DXScore = result.DXScore,
                TotalDXScore = result.TotalDXScore,
                JudgeDetail = result.JudgeRecord,
                JudgeStyle = result.JudgeStyle,
                Fast = result.Fast,
                Late = result.Late,
                ComboState = result.ComboState,
                Timestamp = DateTime.Now,
            };
        }

        /// <summary>Creates a local display record from an account's best score for one level.</summary>
        /// <param name="score">The score returned by the server.</param>
        /// <param name="levelHash">The hash resolved from chart metadata when an older server omits it.</param>
        /// <returns>A single play with the resolved or reported level hash, or an empty hash if neither is known.</returns>
        public static MaiScore FromOnlineScore(AccountScore score, string? levelHash = null)
        {
            return new MaiScore
            {
                LevelHash = levelHash ?? score.LevelHash ?? string.Empty,
                Acc = new Accurate { DX = score.Acc.Dx, Classic = score.Acc.Classic },
                DXScore = score.DxScore,
                ComboState = (ComboState)score.ComboState,
                Timestamp = score.Timestamp.UtcDateTime,
                PlayCount = 1,
            };
        }

        /// <summary>Creates a level score request without including local-only statistics.</summary>
        /// <param name="chartId">The identifier of the played chart.</param>
        /// <param name="playbackRecord">The complete recording, or null to submit only the score.</param>
        /// <returns>The SDK score body. The level hash travels in the route.</returns>
        public Sdk.ScoreRequest ToOnlineScore(Guid chartId, Sdk.PlaybackRecord? playbackRecord = null)
        {
            return new Sdk.ScoreRequest
            {
                ChartId = chartId,
                Acc = new Sdk.Accuracy { Dx = Acc.DX, Classic = Acc.Classic },
                DxScore = DXScore,
                ComboState = (Sdk.ComboState)ComboState,
                Detail = ToOnlineDetail(),
                JudgeStyle = (Sdk.JudgeStyle?)JudgeStyle,
                PlaybackRecord = playbackRecord
            };
        }

        /// <summary>Creates the score body used by servers without level-hash routing.</summary>
        /// <param name="hash">The whole-chart hash.</param>
        /// <param name="level">The difficulty played.</param>
        /// <param name="playbackRecord">The complete recording, or null to submit only the score.</param>
        /// <returns>The legacy SDK score body.</returns>
        /// <exception cref="ArgumentException">The chart hash is missing.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The difficulty is invalid.</exception>
        public Sdk.LegacyScoreRequest ToLegacyScore(string hash, ChartLevel level, Sdk.PlaybackRecord? playbackRecord = null)
        {
            if (string.IsNullOrWhiteSpace(hash))
            {
                throw new ArgumentException("A chart hash is required.", nameof(hash));
            }
            if ((uint)level > (uint)ChartLevel.UTAGE)
            {
                throw new ArgumentOutOfRangeException(nameof(level));
            }
            return new Sdk.LegacyScoreRequest
            {
                Hash = hash,
                ChartLevel = (int)level,
                Acc = new Sdk.Accuracy { Dx = Acc.DX, Classic = Acc.Classic },
                DxScore = DXScore,
                ComboState = (Sdk.ComboState)ComboState,
                Detail = ToOnlineDetail(),
                JudgeStyle = (Sdk.JudgeStyle?)JudgeStyle,
                PlaybackRecord = playbackRecord
            };
        }

        /// <summary>Copies the five result groups without folding individual grades into display totals.</summary>
        /// <returns>The counts for either submission route, or null when this score has no judgment data.</returns>
        private Sdk.JudgeDetail? ToOnlineDetail()
        {
            if (JudgeDetail is not { } detail)
            {
                return null;
            }
            return new Sdk.JudgeDetail
            {
                Tap = ToOnlineCounts(detail, ScoreNoteType.Tap),
                Hold = ToOnlineCounts(detail, ScoreNoteType.Hold),
                Slide = ToOnlineCounts(detail, ScoreNoteType.Slide),
                Break = ToOnlineCounts(detail, ScoreNoteType.Break),
                Touch = ToOnlineCounts(detail, ScoreNoteType.Touch)
            };
        }

        /// <summary>Maps each raw timing grade to its SDK field, keeping TOO FAST separate from MISS.</summary>
        /// <param name="detail">The play's judgments. HOLD already includes TOUCH HOLD.</param>
        /// <param name="type">The note group to copy.</param>
        /// <returns>The fifteen counts, all zero for an absent note group.</returns>
        private static Sdk.JudgeInfo ToOnlineCounts(JudgeDetail detail, ScoreNoteType type)
        {
            if (!detail.TryGetValue(type, out var counts))
            {
                return new Sdk.JudgeInfo();
            }
            return new Sdk.JudgeInfo
            {
                Miss = counts[JudgeGrade.Miss],
                LateGood = counts[JudgeGrade.LateGood],
                LateGreat3rd = counts[JudgeGrade.LateGreat3rd],
                LateGreat2nd = counts[JudgeGrade.LateGreat2nd],
                LateGreat = counts[JudgeGrade.LateGreat],
                LatePerfect3rd = counts[JudgeGrade.LatePerfect3rd],
                LatePerfect2nd = counts[JudgeGrade.LatePerfect2nd],
                Perfect = counts[JudgeGrade.Perfect],
                FastPerfect2nd = counts[JudgeGrade.FastPerfect2nd],
                FastPerfect3rd = counts[JudgeGrade.FastPerfect3rd],
                FastGreat = counts[JudgeGrade.FastGreat],
                FastGreat2nd = counts[JudgeGrade.FastGreat2nd],
                FastGreat3rd = counts[JudgeGrade.FastGreat3rd],
                FastGood = counts[JudgeGrade.FastGood],
                TooFast = counts[JudgeGrade.TooFast]
            };
        }
    }
}
