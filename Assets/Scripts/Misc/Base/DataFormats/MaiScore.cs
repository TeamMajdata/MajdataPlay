using AccountScore = MajdataNet.Client.Models.AccountScore;
using MajdataPlay.Collections;
using Sdk = MajdataNet.Client.Models;
using MajdataPlay.Scenes.Game;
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
        /// <param name="records">The play's IO events in occurrence order, or null to omit the recording.</param>
        /// <returns>The SDK score body. The level hash travels in the route.</returns>
        public Sdk.ScoreRequest ToOnlineScore(Guid chartId, Sdk.GameIORecord[]? records = null)
        {
            return new Sdk.ScoreRequest
            {
                ChartId = chartId,
                Acc = new Sdk.Accuracy { Dx = Acc.DX, Classic = Acc.Classic },
                DxScore = DXScore,
                ComboState = (Sdk.ComboState)ComboState,
                Records = records
            };
        }

        /// <summary>Creates the score body used by servers without level-hash routing.</summary>
        /// <param name="hash">The whole-chart hash.</param>
        /// <param name="level">The difficulty played.</param>
        /// <param name="records">The play's IO events in occurrence order, or null to omit the recording.</param>
        /// <returns>The legacy SDK score body.</returns>
        /// <exception cref="ArgumentException">The chart hash is missing.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The difficulty is invalid.</exception>
        public Sdk.LegacyScoreRequest ToLegacyScore(string hash, ChartLevel level, Sdk.GameIORecord[]? records = null)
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
                Records = records
            };
        }
    }
}
