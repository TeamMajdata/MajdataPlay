#nullable enable
global using MajnetSongDetail = MajdataPlay.ChartFixture;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MajdataPlay.IO.Storage;
using MajdataPlay.Net;
using MajdataNet.Client.Models;

namespace MajdataPlay
{
    /// <summary>Supplies the switch for online refresh cases.</summary>
    internal sealed class TestOnlineSettings
    {
        /// <summary>Gets or sets whether the stub online branch is enabled.</summary>
        public bool Enable { get; set; }
    }

    /// <summary>Supplies storage's runtime list settings.</summary>
    internal sealed class TestRuntimeConfig
    {
        /// <summary>Gets the list configuration used to retain selections.</summary>
        public TestListConfig List { get; } = new TestListConfig();
    }

    /// <summary>Supplies only list selections and sort/filter preferences.</summary>
    internal sealed class TestListConfig
    {
        /// <summary>Gets or sets the preferred difficulty.</summary>
        public int SelectedDiff { get; set; }
        /// <summary>Gets or sets the persisted identity of the selected collection.</summary>
        public Guid SelectedDirGuid { get; set; }
        /// <summary>Gets or sets the persisted hash of the selected chart.</summary>
        public string SelectedSongId { get; set; } = string.Empty;
        /// <summary>Gets the runtime sort/filter settings.</summary>
        public SongOrder OrderBy { get; } = new SongOrder();
    }

    /// <summary>Captures remote metadata and the record selected by production storage.</summary>
    internal sealed class OnlineSongDetail : SongDetail
    {
        /// <summary>Gets constructed remote details so rollback tests can observe unpublished ownership cleanup.</summary>
        public static ConcurrentQueue<OnlineSongDetail> CreatedDetails { get; } = new ConcurrentQueue<OnlineSongDetail>();

        /// <summary>Gets the endpoint owning this fixture song.</summary>
        public ApiEndpoint ServerInfo { get; }

        /// <summary>Gets the record supplied by the production online collection builder.</summary>
        public OnlineChartRecord? Record { get; }

        /// <summary>Captures a chart from a list or cached snapshot without downloading resources.</summary>
        /// <param name="source">The endpoint owning this chart.</param>
        /// <param name="metadata">The remote list entry.</param>
        /// <param name="record">The cache record selected by storage.</param>
        public OnlineSongDetail(ApiEndpoint source, ChartFixture metadata, OnlineChartRecord record) : base(metadata, null)
        {
            IsOnline = true;
            ServerInfo = source;
            Record = record;
            CreatedDetails.Enqueue(this);
        }

        /// <summary>Creates fixture metadata while retaining the caller's authoritative song-cache directory.</summary>
        /// <param name="directory">The already-created per-song cache directory and its backend.</param>
        /// <param name="source">The endpoint supplying the metadata.</param>
        /// <param name="metadata">The fake response metadata.</param>
        public OnlineSongDetail(StorageDirectory directory, ApiEndpoint source, ChartFixture metadata) : base(metadata, directory)
        {
            IsOnline = true;
            ServerInfo = source;
            CreatedDetails.Enqueue(this);
        }
    }
}

namespace Cysharp.Text
{
    /// <summary>Supplies formatting for production storage progress strings.</summary>
    internal static class ZString
    {
        /// <summary>Formats a progress message without the production pooling implementation.</summary>
        /// <param name="format">The format string.</param>
        /// <param name="arguments">The replacement values.</param>
        /// <returns>The formatted text.</returns>
        public static string Format(string format, params object?[] arguments)
        {
            return string.Format(format, arguments);
        }
    }
}

namespace Cysharp.Threading.Tasks.Linq
{
    /// <summary>Supplies the imported namespace without replacing any scanner implementation.</summary>
    internal static class NamespaceMarker
    {
    }
}

namespace MajdataPlay.Buffers
{
    /// <summary>Uses the production lease with the framework array pool.</summary>
    /// <typeparam name="T">The type of the leased elements.</typeparam>
    internal static class Pool<T>
    {
        /// <summary>Rents a temporary buffer for chart IDs.</summary>
        /// <param name="length">The minimum buffer size.</param>
        /// <param name="clearArrayWhenReturn">Whether to clear the returned array.</param>
        /// <returns>The leased array.</returns>
        public static PooledArray<T> Rent(int length, bool clearArrayWhenReturn)
        {
            return new PooledArray<T>(length, clearArrayWhenReturn);
        }
    }
}

namespace MajdataPlay.Net
{
    /// <summary>Supplies the endpoint data inspected by production collections and storage.</summary>
    public sealed class ApiEndpoint
    {
        /// <summary>Gets the endpoint display name.</summary>
        public string Name { get; init; } = "fixture";
        /// <summary>Gets the endpoint URI, never contacted by this harness.</summary>
        public Uri Url { get; init; } = new Uri("https://chart-storage.invalid/");
    }

    /// <summary>Provides explicit in-process chart-list and playlist fixtures without any network execution.</summary>
    internal sealed class Online
    {
        /// <summary>Gets or sets deterministic offline playlist responses for endpoint refresh cases.</summary>
        public static Func<ApiEndpoint, CancellationToken, Task<FavoriteCollection[]?>>? FavoritesHandler { get; set; }
        /// <summary>Gets or sets an explicitly configured in-process chart-list response.</summary>
        public static Func<ApiEndpoint, CancellationToken, Task<ChartFixture[]?>>? ChartListHandler { get; set; }
        /// <summary>Gets the endpoints signed in by the active playlist fixture.</summary>
        internal static HashSet<ApiEndpoint> SignedInEndpoints { get; } = new();

        /// <summary>Leaves the nonexistent response cache unchanged.</summary>
        public void ClearResponseCache()
        {
        }

        /// <summary>Creates a catalog and account bound to an offline fixture.</summary>
        /// <param name="endpoint">The requested endpoint.</param>
        /// <returns>The session used to read fixture responses.</returns>
        public ApiEndpointContext GetContext(ApiEndpoint endpoint)
        {
            return new ApiEndpointContext(endpoint);
        }

        /// <summary>Looks up the session for a signed-in fixture endpoint.</summary>
        /// <param name="endpoint">The requested endpoint.</param>
        /// <returns>The session, or null if this endpoint has no account fixture.</returns>
        public ApiEndpointContext? FindContext(ApiEndpoint endpoint)
        {
            return IsLoggedIn(endpoint) ? GetContext(endpoint) : null;
        }

        /// <summary>Checks whether a fixture endpoint is signed in.</summary>
        /// <param name="endpoint">The endpoint to look up.</param>
        /// <returns>True for endpoints in the current signed-in set.</returns>
        public bool IsLoggedIn(ApiEndpoint endpoint)
        {
            return SignedInEndpoints.Contains(endpoint);
        }
    }
}

namespace MajdataPlay.Utils
{
    /// <summary>Compiles storage's unused remote identity conversion.</summary>
    internal static class ObjectIdHelper
    {
        /// <summary>Converts a fixture identity without claiming to validate MongoDB identities.</summary>
        /// <param name="id">The fixture identity.</param>
        /// <returns>The parsed GUID or an empty GUID.</returns>
        public static Guid ToGuid(string id)
        {
            return Guid.TryParse(id, out var result) ? result : Guid.Empty;
        }
    }
}

namespace SQLite
{
    /// <summary>Supplies flags used to construct the in-memory favorites boundary.</summary>
    [Flags]
    internal enum SQLiteOpenFlags
    {
        /// <summary>Opens an existing legacy database.</summary>
        ReadOnly = 1,
        /// <summary>Requests serialized access in production.</summary>
        FullMutex = 4
    }

    /// <summary>Supplies the table attribute on the private production favorites model.</summary>
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class TableAttribute : Attribute
    {
        /// <summary>Accepts the unused production table name.</summary>
        /// <param name="name">The production table name.</param>
        public TableAttribute(string name)
        {
        }
    }

    /// <summary>Supplies the favorites key attribute without loading native SQLite.</summary>
    [AttributeUsage(AttributeTargets.Property)]
    internal sealed class PrimaryKeyAttribute : Attribute
    {
    }

    /// <summary>Holds favorite rows under the production database handle's connection lock.</summary>
    internal sealed class SQLiteConnection : IDisposable
    {
        /// <summary>Gets or sets an injected table-query failure.</summary>
        public static Exception? QueryException { get; set; }

        /// <summary>Tracks creation of the only table accessed by the fixture.</summary>
        private bool _hasTable;

        /// <summary>Creates a new in-memory connection.</summary>
        public SQLiteConnection()
        {
        }

        /// <summary>Rejects legacy files so a migration cannot silently succeed with empty rows.</summary>
        /// <param name="path">The requested file path.</param>
        /// <param name="flags">The access mode.</param>
        /// <exception cref="NotSupportedException">Legacy migration requires native SQLite.</exception>
        public SQLiteConnection(string path, SQLiteOpenFlags flags)
        {
            throw new NotSupportedException("Legacy database migration requires SQLite.");
        }

        /// <summary>Executes a write under the production handle's connection lock.</summary>
        /// <param name="write">The production write operation.</param>
        public void RunInTransaction(Action write)
        {
            write();
        }

        /// <summary>Records creation of the favorites table.</summary>
        /// <typeparam name="T">The production row type.</typeparam>
        public void CreateTable<T>()
        {
            _hasTable = true;
        }

        /// <summary>Reports whether the favorites table exists.</summary>
        /// <typeparam name="T">The result type of the table count.</typeparam>
        /// <param name="query">The table existence query.</param>
        /// <returns>One for an existing table, otherwise zero.</returns>
        /// <exception cref="NotSupportedException">The query is outside this fixture.</exception>
        public T ExecuteScalar<T>(string query)
        {
            if (!query.Contains("sqlite_master") || !query.Contains("FavoriteHashes"))
            {
                throw new NotSupportedException(query);
            }
            return (T)(object)(_hasTable ? 1 : 0);
        }

        /// <summary>Rejects direct SQL for legacy migration.</summary>
        /// <param name="query">The unsupported statement.</param>
        /// <param name="hash">The row to migrate.</param>
        /// <exception cref="NotSupportedException">Legacy migration requires native SQLite.</exception>
        public void Execute(string query, string hash)
        {
            throw new NotSupportedException(query);
        }

        /// <summary>Reads the favorites rows or raises an injected failure.</summary>
        /// <typeparam name="T">The production row type.</typeparam>
        /// <returns>The fixture rows of the requested type.</returns>
        /// <exception cref="Exception">The exception supplied through QueryException.</exception>
        public IEnumerable<T> Table<T>()
        {
            if (QueryException is { } failure)
            {
                throw failure;
            }
            return Rows.OfType<T>();
        }

        /// <summary>Releases the fixture rows.</summary>
        public void Dispose()
        {
            Rows.Clear();
        }

        /// <summary>Gets the in-memory rows.</summary>
        public List<object> Rows { get; } = new List<object>();

        /// <summary>Appends a favorite row.</summary>
        /// <param name="row">The favorite row.</param>
        public void Insert(object row)
        {
            Rows.Add(row);
        }

        /// <summary>Replaces the favorite having the same chart hash.</summary>
        /// <param name="row">The replacement row.</param>
        public void InsertOrReplace(object row)
        {
            var hash = row.GetType().GetProperty("Hash")!.GetValue(row);
            Rows.RemoveAll(existing => Equals(existing.GetType().GetProperty("Hash")!.GetValue(existing), hash));
            Rows.Add(row);
        }

        /// <summary>Removes the favorite having the specified chart hash.</summary>
        /// <typeparam name="T">The production row type.</typeparam>
        /// <param name="hash">The chart hash to remove.</param>
        public void Delete<T>(string hash)
        {
            Rows.RemoveAll(existing => Equals(existing.GetType().GetProperty("Hash")!.GetValue(existing), hash));
        }
    }
}
