#nullable enable
using System;
using System.Collections.Concurrent;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;

namespace MajdataPlay
{
    /// <summary>Controls whether the fixture permits online refreshes.</summary>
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
        /// <summary>Gets or sets the persisted identity of the selected chart.</summary>
        public string SelectedSongId { get; set; } = string.Empty;
        /// <summary>Gets the runtime sort/filter settings.</summary>
        public SongOrder OrderBy { get; } = new SongOrder();
    }

    /// <summary>Tracks the lifetime and metadata of a chart returned by the offline provider.</summary>
    internal sealed class OnlineSongDetail : SongDetail
    {
        /// <summary>Gets constructed remote details so rollback tests can observe unpublished ownership cleanup.</summary>
        public static ConcurrentQueue<OnlineSongDetail> CreatedDetails { get; } = new ConcurrentQueue<OnlineSongDetail>();

        /// <summary>Gets the endpoint owning this fixture song.</summary>
        public ApiEndpoint ServerInfo { get; }

        /// <summary>Gets the cache record passed to the production constructor boundary.</summary>
        public OnlineChartRecord Record { get; }

        /// <summary>Gets the stable online chart identity independently of its content hash.</summary>
        public override string Id => Record.ChartId;

        /// <summary>Creates a remote detail with its endpoint and record.</summary>
        /// <param name="source">The owner of this chart.</param>
        /// <param name="metadata">The catalog metadata.</param>
        /// <param name="record">The synchronized cache record.</param>
        public OnlineSongDetail(ApiEndpoint source, MajnetSongDetail metadata, OnlineChartRecord record)
            : base(metadata.Fixture, null)
        {
            IsOnline = true;
            ServerInfo = source;
            Record = record;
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
    /// <summary>Supplies the unused storage import without substituting the production pooling code.</summary>
    internal static class NamespaceMarker
    {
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
        /// <summary>Allows reads and writes in production.</summary>
        ReadWrite = 1,
        /// <summary>Allows file creation in production.</summary>
        Create = 2,
        /// <summary>Requests serialized access in production.</summary>
        FullMutex = 4,
        /// <summary>Opens the optional legacy database for reading.</summary>
        ReadOnly = 8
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
}
