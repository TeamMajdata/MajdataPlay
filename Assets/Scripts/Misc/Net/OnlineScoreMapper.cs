using MajdataPlay.Net.Models;
using MajdataPlay.Scenes.Game;
using System;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Converts between the online score contracts and the game's result and storage types.</summary>
    internal static class OnlineScoreMapper
    {
        /// <summary>Creates a submission for the played level, including routing data for older servers.</summary>
        /// <param name="result">The finished game on an online chart.</param>
        /// <param name="level">The played difficulty.</param>
        /// <returns>The online submission with the level hash when available.</returns>
        /// <exception cref="ArgumentException">The result does not name an online chart.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The difficulty is outside the seven supported chart levels.</exception>
        public static OnlineMaiScore CreateFromResult(in GameResult result, ChartLevel level)
        {
            if (result.SongDetail is not OnlineSongDetail song)
            {
                throw new ArgumentException("An online score requires an online chart.", nameof(result));
            }
            return new OnlineMaiScore
            {
                ChartId = song.Id,
                LevelHash = song.GetLevelHash(level),
                ChartLevel = (MajNetChartLevel)level,
                Acc = new MajNetAccuracy { DX = result.Acc.DX, Classic = result.Acc.Classic },
                DXScore = result.DXScore,
                ComboState = (MajNetComboState)result.ComboState
            };
        }

        /// <summary>Converts an account best score into a local display record.</summary>
        /// <param name="score">The server score.</param>
        /// <param name="hash">The resolved level hash.</param>
        /// <returns>The score used by the endpoint's overlay.</returns>
        public static MaiScore ToLocalScore(MajNetAccountSongScore score, string hash)
        {
            return new MaiScore
            {
                LevelHash = hash,
                Acc = new Accurate { DX = score.Acc.DX, Classic = score.Acc.Classic },
                DXScore = score.DXScore,
                ComboState = (ComboState)score.ComboState,
                Timestamp = score.Timestamp,
                PlayCount = 1,
            };
        }
    }
}
