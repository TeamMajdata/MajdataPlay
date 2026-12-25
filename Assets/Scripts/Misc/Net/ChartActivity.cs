using Cysharp.Threading.Tasks;
using MajdataNet.Client;
using MajdataNet.Client.Models;
using MajdataPlay.Collections;
using MajdataPlay.Diagnostics;
using MajdataPlay.Scenes.Game;
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay.Net
{
    /// <summary>Applies the game's cache and submission rules to one chart in its endpoint session.</summary>
    internal readonly struct ChartActivity
    {
        /// <summary>The session that owns the responses, including the current player's votes.</summary>
        private readonly ApiEndpointContext _context;

        /// <summary>The chart identifier used by the SDK.</summary>
        private readonly Guid _id;

        /// <summary>The original chart hash needed by servers without level scores.</summary>
        private readonly string _hash;

        /// <summary>Resolves the current session when a song starts an operation.</summary>
        /// <param name="song">The selected chart.</param>
        /// <exception cref="FormatException">The chart identifier is invalid.</exception>
        public ChartActivity(OnlineSongDetail song)
        {
            _id = Guid.Parse(song.Id);
            _hash = song.Hash;
            _context = MajEnv.Online.GetContext(song.ServerInfo);
        }

        /// <summary>Gets the chart counts and the player's vote.</summary>
        /// <param name="token">Cancels the read.</param>
        /// <param name="forceRefresh">Replaces even a live entry when opening feedback.</param>
        /// <returns>The interaction summary or null on failure.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the operation.</exception>
        public ValueTask<InteractionSummary?> GetSummaryAsync(CancellationToken token = default, bool forceRefresh = false)
        {
            return ReadCachedAsync(_context.Summaries, _id, _context.Client.Interactions.GetSummaryAsync, token, forceRefresh);
        }

        /// <summary>Gets a page of comments and their replies.</summary>
        /// <param name="sort">The discussion order.</param>
        /// <param name="page">The one-based page number.</param>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The page or null on failure.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The order or page is invalid.</exception>
        /// <exception cref="OperationCanceledException">The caller canceled the operation.</exception>
        public ValueTask<CommentPage?> GetCommentsAsync(CommentSort sort = CommentSort.Best, int page = 1, CancellationToken token = default)
        {
            var interactions = _context.Client.Interactions;
            return ReadCachedAsync(_context.CommentPages, (ChartId: _id, Sort: sort, Page: page),
                (key, ct) => interactions.GetCommentsAsync(key.ChartId, key.Sort, key.Page, ct), token);
        }

        /// <summary>Gets the leaderboard shared by the difficulties of this chart.</summary>
        /// <param name="token">Cancels the read.</param>
        /// <returns>The leaderboard or null on failure.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the operation.</exception>
        public ValueTask<ChartLeaderboard?> GetLeaderboardAsync(CancellationToken token = default)
        {
            return ReadCachedAsync(_context.Leaderboards, _id, _context.Client.Scores.GetLeaderboardAsync, token);
        }

        /// <summary>Sets or withdraws the player's vote and invalidates the affected counts.</summary>
        /// <param name="vote">The requested vote, from -1 through 1.</param>
        /// <param name="token">Cancels the operation.</param>
        /// <returns>The SDK result for this attempt.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The vote is invalid.</exception>
        /// <exception cref="OperationCanceledException">The caller canceled the operation.</exception>
        public async ValueTask<ApiResult<VoteResult>> VoteAsync(int vote, CancellationToken token = default)
        {
            await UniTask.SwitchToThreadPool();
            var result = await _context.Client.Interactions.SetVoteAsync(_id, vote, token).ConfigureAwait(false);
            if (result.IsSuccess || result.Error?.OutcomeUnknown == true)
            {
                _context.Summaries.Remove(_id);
            }
            return result;
        }

        /// <summary>Posts one comment without replaying it after a lost response.</summary>
        /// <param name="body">The comment text.</param>
        /// <param name="token">Cancels the operation.</param>
        /// <returns>The new comment or the failure.</returns>
        /// <exception cref="ArgumentException">The comment is blank.</exception>
        /// <exception cref="OperationCanceledException">The caller canceled the operation.</exception>
        public async ValueTask<ApiResult<Comment>> PostCommentAsync(string body, CancellationToken token = default)
        {
            await UniTask.SwitchToThreadPool();
            var result = await _context.Client.Interactions.PostCommentAsync(_id, body, token).ConfigureAwait(false);
            if (result.IsSuccess || result.Error?.OutcomeUnknown == true)
            {
                var id = _id;
                _context.Summaries.Remove(id);
                _context.CommentPages.RemoveWhere(key => key.ChartId == id);
            }
            return result;
        }

        /// <summary>Submits a play once, and again without its IO events only if the server refuses the request as too large.</summary>
        /// <remarks>
        /// HTTP 413 rejects the body before the play is processed, so the smaller request cannot store the play twice. Any other
        /// failure is returned as it is.
        /// </remarks>
        /// <param name="score">The captured play, including its level hash if available.</param>
        /// <param name="level">The played difficulty for legacy servers.</param>
        /// <param name="records">The play's IO events sent on either route, or null when there is no complete recording.</param>
        /// <param name="token">Cancels the submission, any pending fallback and the submission without IO events.</param>
        /// <returns>The result of the last request sent.</returns>
        /// <exception cref="ArgumentException">The score, hash or difficulty is invalid.</exception>
        /// <exception cref="OperationCanceledException">The caller canceled the operation.</exception>
        public async ValueTask<ApiResult> SubmitScoreAsync(MaiScore score, ChartLevel level,
            ReadOnlyMemory<InputRecord>? records = null, CancellationToken token = default)
        {
            await UniTask.SwitchToThreadPool();
            token.ThrowIfCancellationRequested();
            var result = await SubmitOnceAsync(score, level, ToWireRecords(records), token).ConfigureAwait(false);
            if (records is not null && result.StatusCode == HttpStatusCode.RequestEntityTooLarge)
            {
                token.ThrowIfCancellationRequested();
                MajDebug.LogWarning("Network", "[Online] The server refused the score with its IO records as too large. Submitting it without them.");
                result = await SubmitOnceAsync(score, level, null, token).ConfigureAwait(false);
            }
            if (result.IsSuccess || result.Error?.OutcomeUnknown == true)
            {
                _context.Leaderboards.Remove(_id);
            }
            return result;
        }

        /// <summary>Sends one play and uses the old route only when level routing is unavailable.</summary>
        /// <param name="score">The captured play, including its level hash if available.</param>
        /// <param name="level">The played difficulty for legacy servers.</param>
        /// <param name="records">The IO events sent on either route, or null to omit them.</param>
        /// <param name="token">Cancels the submission and any pending fallback.</param>
        /// <returns>The result of the applicable score route.</returns>
        /// <exception cref="ArgumentException">The score, hash or difficulty is invalid.</exception>
        /// <exception cref="OperationCanceledException">The caller canceled the operation.</exception>
        private async ValueTask<ApiResult> SubmitOnceAsync(MaiScore score, ChartLevel level, GameIORecord[]? records, CancellationToken token)
        {
            var scores = _context.Client.Scores;
            if (!string.IsNullOrEmpty(score.LevelHash))
            {
                var result = await scores.SubmitAsync(score.LevelHash, score.ToOnlineScore(_id, records), token).ConfigureAwait(false);
                if (!ScoresApi.IsLevelRouteUnsupported(result))
                {
                    return result;
                }
                token.ThrowIfCancellationRequested();
            }
            MajDebug.LogWarning("Network", "[Online] Submitting score through the legacy API because level routing is unavailable.");
            return await scores.SubmitLegacyAsync(_id, score.ToLegacyScore(_hash, level, records), token).ConfigureAwait(false);
        }

        /// <summary>Expands the compact recording of a play into the SDK's event objects.</summary>
        /// <param name="records">The recorded events in occurrence order, or null when there is no complete recording.</param>
        /// <returns>The events in the same order, or null so that the request omits them.</returns>
        private static GameIORecord[]? ToWireRecords(ReadOnlyMemory<InputRecord>? records)
        {
            if (records is null)
            {
                return null;
            }
            var source = records.Value.Span;
            var wireRecords = new GameIORecord[source.Length];
            for (var i = 0; i < source.Length; i++)
            {
                var record = source[i];
                wireRecords[i] = new GameIORecord
                {
                    Version = IORecorder.FormatVersion,
                    InputId = record.InputId,
                    State = record.IsOn ? (byte)1 : (byte)0,
                    TimestampMs = record.TimestampMs
                };
            }
            return wireRecords;
        }

        /// <summary>Coalesces concurrent reads and caches only successfully decoded values.</summary>
        /// <typeparam name="TKey">The chart or page identity within this endpoint.</typeparam>
        /// <typeparam name="T">The SDK response type.</typeparam>
        /// <param name="cache">The session's cache for this operation.</param>
        /// <param name="key">The requested chart or page.</param>
        /// <param name="read">Starts one read for the requested key.</param>
        /// <param name="token">Cancels waiting for or issuing the request.</param>
        /// <param name="forceRefresh">Whether to bypass a live entry.</param>
        /// <returns>The cached or newly read value, or null on failure.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the operation.</exception>
        private async ValueTask<T?> ReadCachedAsync<TKey, T>(TtlCache<TKey, T> cache, TKey key,
            Func<TKey, CancellationToken, Task<ApiResult<T>>> read, CancellationToken token, bool forceRefresh = false)
            where TKey : notnull where T : class
        {
            var channel = _context.Foreground;
            token.ThrowIfCancellationRequested();
            try
            {
                if (forceRefresh)
                {
                    return await cache.RefreshAsync(key, LoadAsync, token).ConfigureAwait(false);
                }
                return await cache.GetOrAddAsync(key, LoadAsync, token).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                return null;
            }

            async ValueTask<T> LoadAsync(TKey requested, CancellationToken cancellation)
            {
                var result = await channel.ReadAsync(ct => read(requested, ct), cancellation, MajEnv.HttpRequestMaxRetry + 1);
                // A failing loader leaves the cache empty for the next caller.
                return result.Value ?? throw new HttpRequestException("The chart response was unavailable.");
            }
        }
    }
}
