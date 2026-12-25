using System;

#nullable enable
namespace SQLite
{
    /// <summary>Identifies failures caught by the chart-list cache fallback without loading native SQLite.</summary>
    internal sealed class SQLiteException : Exception
    {
    }
}
