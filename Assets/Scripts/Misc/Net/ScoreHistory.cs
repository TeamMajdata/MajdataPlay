using MajdataNet.Client.Models;
using System;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Reads plays and their input recordings from the server that issued their identifiers.</summary>
    internal sealed class ScoreHistory
    {
        /// <summary>The session whose foreground requests are canceled when leaving the scene.</summary>
        private readonly ApiEndpointContext _context;

        /// <summary>Connects history reads to one server and player session.</summary>
        /// <param name="context">The endpoint that owns the SDK client.</param>
        public ScoreHistory(ApiEndpointContext context)
        {
            _context = context;
        }

        /// <summary>Reads a player's recent plays, including recording availability when reported.</summary>
        /// <param name="username">The account name on this server.</param>
        /// <param name="token">Cancels the read and any retries.</param>
        /// <returns>The plays in server order, or null if the history is unavailable.</returns>
        /// <exception cref="ArgumentException">The username is blank.</exception>
        /// <exception cref="OperationCanceledException">The caller or scene canceled the read.</exception>
        public async ValueTask<RecentPlay[]?> GetRecentAsync(string username, CancellationToken token = default)
        {
            var result = await _context.Foreground.ReadAsync(ct => _context.Client.Account.GetRecentAsync(username, ct), token);
            return result.Value;
        }

        /// <summary>Reads a personal best or a single play without downloading any input events.</summary>
        /// <param name="scoreId">The score or play identifier returned by this server.</param>
        /// <param name="token">Cancels the read and any retries.</param>
        /// <returns>The best's modifications or the play's reported judgments, or null when unavailable.</returns>
        /// <exception cref="ArgumentException">The ID is not a 24-character hexadecimal identifier.</exception>
        /// <exception cref="OperationCanceledException">The caller or scene canceled the read.</exception>
        public async ValueTask<ScoreDetails?> GetDetailsAsync(string scoreId, CancellationToken token = default)
        {
            var result = await _context.Foreground.ReadAsync(ct => _context.Client.Scores.GetDetailsAsync(scoreId, ct), token);
            return result.Value;
        }

        /// <summary>Reads the recording advertised by a recent play.</summary>
        /// <param name="play">The selected history entry.</param>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The recording, or null when absent or unavailable.</returns>
        /// <exception cref="ArgumentException">The advertised play ID is malformed.</exception>
        /// <exception cref="OperationCanceledException">The caller or scene canceled the read.</exception>
        public ValueTask<PlayRecord?> GetRecordAsync(RecentPlay play, CancellationToken token = default)
        {
            return GetRecordAsync(play.HasRecord ? play.Id : null, token);
        }

        /// <summary>Reads only the selected improvement's play, even when other plays also improved the best.</summary>
        /// <param name="change">The selected modification from a best score or leaderboard entry.</param>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The recording, or null when absent or unavailable.</returns>
        /// <exception cref="ArgumentException">The advertised play ID is malformed.</exception>
        /// <exception cref="OperationCanceledException">The caller or scene canceled the read.</exception>
        public ValueTask<PlayRecord?> GetRecordAsync(ScoreModification change, CancellationToken token = default)
        {
            return GetRecordAsync(change.HasRecord ? change.PlayRecordId : null, token);
        }

        /// <summary>Reads an individual play's recording. A best score requires choosing a modification first.</summary>
        /// <param name="score">Details returned by <see cref="GetDetailsAsync"/>.</param>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The recording, or null for a best score or an unavailable recording.</returns>
        /// <exception cref="ArgumentException">The advertised play ID is malformed.</exception>
        /// <exception cref="OperationCanceledException">The caller or scene canceled the read.</exception>
        public ValueTask<PlayRecord?> GetRecordAsync(ScoreDetails score, CancellationToken token = default)
        {
            var hasRecord = score.Modifications is null && score.HasRecord == true;
            return GetRecordAsync(hasRecord ? score.Id : null, token);
        }

        /// <summary>Reads a single recording on demand without caching its potentially large event array.</summary>
        /// <param name="playRecordId">The individual play ID, or null or empty if no recording was advertised.</param>
        /// <param name="token">Cancels the read and any retries.</param>
        /// <returns>Events in submission order with original millisecond or legacy tick timestamps, or null if unavailable.</returns>
        /// <exception cref="ArgumentException">A supplied ID is not a 24-character hexadecimal identifier.</exception>
        /// <exception cref="OperationCanceledException">The caller or scene canceled the read.</exception>
        public async ValueTask<PlayRecord?> GetRecordAsync(string? playRecordId, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            if (playRecordId is not { Length: > 0 })
            {
                return null;
            }
            var result = await _context.Foreground.ReadAsync(ct => _context.Client.Scores.GetRecordAsync(playRecordId, ct), token);
            return result.Value;
        }
    }
}
