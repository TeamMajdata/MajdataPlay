using MajdataPlay.IO.Storage;
using MajdataPlay.Net;
using System;
using System.Collections.Generic;
using System.Threading;
#nullable enable
namespace MajdataPlay.Collections
{
    /// <summary>Represents a remote song list whose refresh operations never scan its optional local cache.</summary>
    public class OnlineSongCollection : SongCollection
    {
        /// <summary>Gets the online endpoint supplying this collection's songs.</summary>
        public ApiEndpoint Source { get; init; }

        /// <summary>Gets the cache revision of a complete online chart list, or null for offline and derived collections.</summary>
        internal object? ListVersion { get; }

        /// <summary>Gets the positions in the unfiltered snapshot when this is a complete, versioned list.</summary>
        internal ChartIndex? Positions { get; }

        /// <summary>Gets the number of chart instances owned by the base list, independent of the visible filter.</summary>
        internal int OriginCount => Origin.Length;

        /// <summary>Gets the exact revision against which the displaced positions were recorded.</summary>
        internal object? PreviousListVersion { get; init; }

        /// <summary>Gets the displaced positions in the previous origin without keeping any old song alive.</summary>
        internal ReadOnlyMemory<int> ReplacedPositions { get; init; }

        /// <summary>Gets the complete requested course or playlist definition, including hashes not currently available.</summary>
        /// <remarks>Local-only refreshes use this definition to restore temporarily missing songs without a new network request.</remarks>
        internal DanInfo? Definition { get; init; }

        /// <summary>Creates an online collection without a backing cache directory.</summary>
        /// <param name="source">The endpoint supplying the remote song list.</param>
        /// <param name="name">The collection's display name.</param>
        /// <param name="pArray">The remote songs copied into the initial snapshot.</param>
        /// <exception cref="System.ArgumentNullException">The name or song array is null.</exception>
        public OnlineSongCollection(ApiEndpoint source, string name, ISongDetail[] pArray) : base(name, pArray)
        {
            IsOnline = true;
            Source = source;
        }

        /// <summary>Creates an online collection while retaining an optional cache directory's original backend.</summary>
        /// <param name="source">The endpoint supplying the remote song list.</param>
        /// <param name="directory">The backing cache directory, or null for a virtual remote collection.</param>
        /// <param name="name">The collection's display name.</param>
        /// <param name="pArray">The remote songs copied into the initial snapshot.</param>
        /// <remarks>Refresh and RefreshAsync leave this remote list unchanged, even when the cache directory is present.</remarks>
        /// <exception cref="System.ArgumentNullException">The name or song array is null.</exception>
        /// <exception cref="System.ArgumentException">The cache directory does not exist.</exception>
        /// <exception cref="System.IO.IOException">The collection identifier cannot be read or persisted.</exception>
        /// <exception cref="System.UnauthorizedAccessException">The backend denies access to the directory or identifier.</exception>
        /// <exception cref="System.NotSupportedException">The backend does not support identifier operations.</exception>
        public OnlineSongCollection(ApiEndpoint source, StorageDirectory? directory, string name, ISongDetail[] pArray)
            : base(directory, name, pArray)
        {
            IsOnline = true;
            Source = source;
        }

        /// <summary>Takes ownership of a freshly built list without copying the song array twice.</summary>
        /// <param name="source">The endpoint supplying the songs.</param>
        /// <param name="directory">The cache directory holding the collection identity.</param>
        /// <param name="name">The display name.</param>
        /// <param name="songs">The private unfiltered array. The caller must not mutate it after construction.</param>
        /// <param name="version">The committed revision, or null for a non-reusable list.</param>
        /// <param name="token">Cancels building the initial position index.</param>
        /// <param name="positions">The existing index for this order, or null to index a newly loaded list.</param>
        /// <exception cref="OperationCanceledException">Indexing was canceled.</exception>
        /// <exception cref="ArgumentNullException">The name is null.</exception>
        /// <exception cref="ArgumentException">The directory does not exist or a versioned snapshot contains duplicate IDs.</exception>
        /// <exception cref="System.IO.IOException">The collection identifier cannot be accessed.</exception>
        /// <exception cref="UnauthorizedAccessException">The directory or its marker cannot be accessed.</exception>
        /// <exception cref="NotSupportedException">The backend cannot access the marker.</exception>
        internal OnlineSongCollection(ApiEndpoint source, StorageDirectory directory, string name, ISongDetail[] songs,
            object? version, CancellationToken token, ChartIndex? positions = null)
            : this(source, directory, name, Array.Empty<ISongDetail>())
        {
            Origin = songs;
            Sorted = songs;
            ListVersion = version;
            if (version is not null)
            {
                Positions = positions ?? new ChartIndex(songs, token);
            }
        }

        /// <summary>Collects the old objects displaced by a verified merge, before starting any disposal.</summary>
        /// <param name="previous">The published list that preceded this one.</param>
        /// <param name="replaced">Receives only songs that were replaced or removed.</param>
        /// <returns>True for the same list or an immediate successor, false for an unrelated or reloaded list.</returns>
        internal bool TryCollectReplacedCharts(OnlineSongCollection previous, HashSet<ISongDetail> replaced)
        {
            if (ReferenceEquals(previous, this))
            {
                return true;
            }
            if (PreviousListVersion is null || !ReferenceEquals(PreviousListVersion, previous.ListVersion)
                || !ReferenceEquals(Source, previous.Source))
            {
                return false;
            }
            foreach (var position in ReplacedPositions.Span)
            {
                replaced.Add(previous.Origin[position]);
            }
            return true;
        }

        /// <summary>Copies surviving runs of the immutable online origin, reserving the front for new songs.</summary>
        /// <param name="added">The number of new songs to prepend.</param>
        /// <param name="removed">The sorted positions to skip in this unfiltered snapshot.</param>
        /// <param name="token">Cancels copying between runs.</param>
        /// <returns>A private song array with space for the additions and without the removed songs.</returns>
        /// <exception cref="OperationCanceledException">Copying was canceled.</exception>
        internal ISongDetail[] CopyForMerge(int added, List<int> removed, CancellationToken token)
        {
            if (added == 0 && removed.Count == 0)
            {
                return GetOriginSnapshot();
            }
            var songs = new ISongDetail[Origin.Length - removed.Count + added];
            var source = 0;
            var target = added;
            foreach (var position in removed)
            {
                token.ThrowIfCancellationRequested();
                var length = position - source;
                Array.Copy(Origin, source, songs, target, length);
                source = position + 1;
                target += length;
            }
            Array.Copy(Origin, source, songs, target, Origin.Length - source);
            return songs;
        }

        /// <summary>Maps chart IDs to positions independently of the visible sort and filter.</summary>
        /// <remarks>
        /// New songs are always prepended. Share the last full index across revisions and track only the prefix
        /// and the sorted positions removed from that index. No revision holds a reference to a previous song.
        /// </remarks>
        internal sealed class ChartIndex
        {
            /// <summary>Positions in the last fully indexed list, before any removals.</summary>
            private readonly Dictionary<string, int> _original;

            /// <summary>Current positions of songs prepended since the full index was built.</summary>
            private readonly Dictionary<string, int>? _prefix;

            /// <summary>Original positions of removed songs, in ascending order.</summary>
            private readonly int[] _removed;

            /// <summary>Indexes a complete snapshot of unique chart IDs.</summary>
            /// <param name="songs">The new unfiltered snapshot.</param>
            /// <param name="token">Cancels indexing between songs.</param>
            /// <exception cref="OperationCanceledException">Indexing was canceled.</exception>
            /// <exception cref="ArgumentException">An ID occurs more than once.</exception>
            internal ChartIndex(ISongDetail[] songs, CancellationToken token)
            {
                _original = IndexSongs(songs, songs.Length, token);
                _removed = Array.Empty<int>();
            }

            /// <summary>Shares the original positions while replacing the changes in membership.</summary>
            /// <param name="original">The immutable full index.</param>
            /// <param name="prefix">Positions of the surviving additions.</param>
            /// <param name="removed">Sorted original positions to skip.</param>
            private ChartIndex(Dictionary<string, int> original, Dictionary<string, int>? prefix, int[] removed)
            {
                _original = original;
                _prefix = prefix;
                _removed = removed;
            }

            /// <summary>Finds a chart in the current unfiltered snapshot.</summary>
            /// <param name="id">The case-sensitive server ID.</param>
            /// <returns>The zero-based position, or -1 when the chart is absent.</returns>
            internal int IndexOf(string id)
            {
                if (_prefix is not null && _prefix.TryGetValue(id, out var position))
                {
                    return position;
                }
                if (!_original.TryGetValue(id, out var original))
                {
                    return -1;
                }
                var offset = _prefix?.Count ?? 0;
                if (_removed.Length == 0)
                {
                    return offset + original;
                }
                var match = Array.BinarySearch(_removed, original);
                if (match >= 0)
                {
                    return -1;
                }
                // The insertion point counts the original songs removed before this one.
                var removedBefore = ~match;
                return offset + original - removedBefore;
            }

            /// <summary>Adjusts positions after prepending songs and removing entries from the previous snapshot.</summary>
            /// <param name="previous">The original song order before the edits.</param>
            /// <param name="songs">The new unfiltered array.</param>
            /// <param name="added">The number of newly prepended songs.</param>
            /// <param name="removed">Distinct removed positions in ascending order in the previous snapshot.</param>
            /// <param name="token">Cancels indexing between songs.</param>
            /// <returns>An independent index sharing unchanged positions with this revision.</returns>
            /// <exception cref="OperationCanceledException">Indexing was canceled.</exception>
            /// <exception cref="ArgumentException">An ID occurs more than once in the indexed range.</exception>
            internal ChartIndex WithChanges(OnlineSongCollection previous, ISongDetail[] songs, int added, List<int> removed, CancellationToken token)
            {
                var prefixCount = _prefix?.Count ?? 0;
                var removedFromPrefix = 0;
                while (removedFromPrefix < removed.Count && removed[removedFromPrefix] < prefixCount)
                {
                    removedFromPrefix++;
                }
                var nextPrefixCount = prefixCount - removedFromPrefix + added;
                var removedCount = _removed.Length + removed.Count - removedFromPrefix;
                // Bound the space held by obsolete IDs and the cost of maintaining the prefix.
                if (nextPrefixCount + removedCount > _original.Count / 2)
                {
                    return new ChartIndex(songs, token);
                }

                var nextRemoved = _removed;
                if (removedCount != _removed.Length)
                {
                    nextRemoved = new int[removedCount];
                    _removed.CopyTo(nextRemoved, 0);
                    var offset = _removed.Length;
                    for (var i = removedFromPrefix; i < removed.Count; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        nextRemoved[offset++] = _original[previous.Origin[removed[i]].Id];
                    }
                    Array.Sort(nextRemoved);
                }
                var prefix = _prefix;
                if (added != 0 || removedFromPrefix != 0)
                {
                    prefix = nextPrefixCount == 0 ? null : IndexSongs(songs, nextPrefixCount, token);
                }
                return new ChartIndex(_original, prefix, nextRemoved);
            }

            /// <summary>Builds an ordinal index of the first songs in a snapshot.</summary>
            /// <param name="songs">The unfiltered song array.</param>
            /// <param name="count">The number of positions to index.</param>
            /// <param name="token">Cancels indexing between songs.</param>
            /// <returns>The ID-to-position mapping.</returns>
            /// <exception cref="OperationCanceledException">Indexing was canceled.</exception>
            /// <exception cref="ArgumentException">An ID occurs more than once in the indexed range.</exception>
            private static Dictionary<string, int> IndexSongs(ISongDetail[] songs, int count, CancellationToken token)
            {
                var positions = new Dictionary<string, int>(count, StringComparer.Ordinal);
                for (var i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    positions.Add(songs[i].Id, i);
                }
                return positions;
            }
        }
    }
}
