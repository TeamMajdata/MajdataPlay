#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace SQLite
{
    /// <summary>Stores typed favorites rows for the production database handle without opening SQLite.</summary>
    internal sealed class SQLiteConnection : IDisposable
    {
        /// <summary>Gets or sets the injected failure for a favorites read.</summary>
        public static Exception? QueryException { get; set; }

        /// <summary>Stores each favorite under the production row's hash key.</summary>
        private readonly Dictionary<string, object> _rows = new();

        /// <summary>Tracks the schema check used before migrating favorites.</summary>
        private bool _hasTable;

        /// <summary>Creates an isolated table for the supplied database.</summary>
        /// <param name="path">The fixture file location.</param>
        /// <param name="flags">The requested SQLite access mode.</param>
        public SQLiteConnection(string path, SQLiteOpenFlags flags)
        {
        }

        /// <summary>Runs a write while the production handle owns the connection lock.</summary>
        /// <param name="action">The requested write.</param>
        public void RunInTransaction(Action action)
        {
            action();
        }

        /// <summary>Records creation of the favorites table.</summary>
        /// <typeparam name="T">The production row type.</typeparam>
        public void CreateTable<T>()
        {
            _hasTable = true;
        }

        /// <summary>Answers the favorites table existence query.</summary>
        /// <typeparam name="T">The requested scalar type.</typeparam>
        /// <param name="query">The schema query.</param>
        /// <returns>The number of matching tables.</returns>
        /// <exception cref="NotSupportedException">The query does not count favorites tables.</exception>
        public T ExecuteScalar<T>(string query)
        {
            if (typeof(T) != typeof(int) || !query.Contains("sqlite_master") || !query.Contains("FavoriteHashes"))
            {
                throw new NotSupportedException(query);
            }
            return (T)(object)(_hasTable ? 1 : 0);
        }

        /// <summary>Rejects raw SQL from the legacy database migration, which has no fixture here.</summary>
        /// <param name="query">The SQL statement.</param>
        /// <param name="hash">The favorite to migrate.</param>
        /// <exception cref="NotSupportedException">Raw SQL is outside the managed fixture.</exception>
        public void Execute(string query, string hash)
        {
            throw new NotSupportedException(query);
        }

        /// <summary>Reads favorites or propagates the configured query failure.</summary>
        /// <typeparam name="T">The type of the stored rows.</typeparam>
        /// <returns>The rows of the requested type.</returns>
        /// <exception cref="Exception">A test has injected a query failure.</exception>
        public IEnumerable<T> Table<T>()
        {
            if (QueryException is not null)
            {
                throw QueryException;
            }
            return _rows.Values.OfType<T>();
        }

        /// <summary>Inserts the row produced by the legacy JSON importer.</summary>
        /// <param name="row">The favorite hash row.</param>
        public void Insert(object row)
        {
            _rows.Add(HashOf(row), row);
        }

        /// <summary>Replaces a favorite by hash.</summary>
        /// <param name="row">The new favorite.</param>
        public void InsertOrReplace(object row)
        {
            _rows[HashOf(row)] = row;
        }

        /// <summary>Removes the favorite with the given hash.</summary>
        /// <typeparam name="T">The production row type.</typeparam>
        /// <param name="hash">The hash to delete.</param>
        public void Delete<T>(string hash)
        {
            _rows.Remove(hash);
        }

        /// <summary>Reads the primary key of the private production favorites row.</summary>
        /// <param name="row">A favorites row.</param>
        /// <returns>Its chart hash.</returns>
        private static string HashOf(object row)
        {
            return (string)row.GetType().GetProperty("Hash")!.GetValue(row)!;
        }

        /// <summary>Releases the in-memory rows at shutdown.</summary>
        public void Dispose()
        {
            _rows.Clear();
        }
    }
}
