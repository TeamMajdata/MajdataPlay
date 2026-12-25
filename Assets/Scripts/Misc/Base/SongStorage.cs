using MajdataNet.Client;
using ChartChangeKind = MajdataNet.Client.Models.ChartChangeKind;
using ChartChanges = MajdataNet.Client.Models.ChartChanges;
using ChartInfo = MajdataNet.Client.Models.ChartInfo;
using FavoriteCollection = MajdataNet.Client.Models.FavoriteCollection;
#if GODOT
using ZString = System.String;
#else
using Cysharp.Text;
#endif
using Cysharp.Threading.Tasks;
using MajdataPlay.Buffers;
using MajdataPlay.Collections;
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.IO.Storage;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
using SQLite;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#nullable enable
namespace MajdataPlay
{
    /// <summary>Owns the published song library and coordinates independent local and online collection refreshes.</summary>
    public static class SongStorage
    {
        /// <summary>Defines the metadata filename identifying a Simai chart directory.</summary>
        public const string ChartFileName = "maidata.txt";
        /// <summary>Lists the track filenames supported by the configured, dot-prefixed audio extensions.</summary>
        public static readonly string[] SupportedTrackFileNames = MajEnv.SupportedAudioFormats
            .Select(extension => "track" + extension)
            .ToArray();

        /// <summary>Lists supported bg, pv and legacy mv video filenames using dot-prefixed video extensions.</summary>
        public static readonly string[] SupportedVideoFileNames = MajEnv.SupportedVideoFormats
            .Select(extension => "bg" + extension)
            .Concat(MajEnv.SupportedVideoFormats.Select(extension => "pv" + extension))
            .Concat(MajEnv.SupportedVideoFormats.Select(extension => "mv" + extension))
            .ToArray();

        /// <summary>Lists the supported PNG and JPEG background-cover filenames.</summary>
        public static readonly string[] SupportedCoverFileNames = new string[]
        {
            "bg.png",
            "bg.jpg"
        };

        /// <summary>Gets whether the published library has no visible songs.</summary>
        public static bool IsEmpty
        {
            get => Collections.IsEmpty() || Collections.All(x => x.Count == 0);
        }
        /// <summary>
        /// Current song collection index
        /// </summary>
        public static int CollectionIndex
        {
            get => s_collectionIndex;
            set => s_collectionIndex = Collections.Length == 0 ? 0 : value.Clamp(0, Collections.Length - 1);
        }
        /// <summary>
        /// Current song collection
        /// </summary>
        public static SongCollection WorkingCollection
        {
            get
            {
                var collections = Collections;
                if (collections.IsEmpty())
                {
                    return s_emptyCollection;
                }
                var index = Volatile.Read(ref s_collectionIndex).Clamp(0, collections.Length - 1);
                return collections[index];
            }
        }
        /// <summary>
        /// Loaded song collections
        /// </summary>
        public static SongCollection[] Collections { get; private set; } = Array.Empty<SongCollection>();
        /// <summary>Gets the runtime song sorting and filtering settings.</summary>
        public static SongOrder OrderBy
        {
            get => MajEnv.RuntimeConfig.List.OrderBy;
        }
        /// <summary>Gets the number of base chart instances in the last successfully published library.</summary>
        public static long TotalChartCount
        {
            get
            {
                return Interlocked.Read(ref s_totalChartCount);
            }
        }

        /// <summary>Stores the selected collection index within the published library.</summary>
        private static int s_collectionIndex = 0;
        /// <summary>Stores the count of chart instances belonging to the committed library.</summary>
        private static long s_totalChartCount = 0;


        /// <summary>Stores the chart instances owned by the last successfully published library.</summary>
        private static ISongDetail[] s_allCharts = Array.Empty<ISongDetail>();

        /// <summary>Serializes initialization, collection refreshes, online favorite refreshes and recommendation refreshes.</summary>
        private static readonly SemaphoreSlim s_refreshLock = new(1, 1);
        /// <summary>Stores local playlist definitions independently of the charts currently available to resolve them.</summary>
        private static LocalPlaylistDefinition[] s_localPlaylistDefinitions = Array.Empty<LocalPlaylistDefinition>();

        /// <summary>Stores the mutable favorites view owned by the committed library.</summary>
        private static MyFavoriteSongCollection s_myFavorites = new();

        /// <summary>Records whether favorites storage and save handling have been initialized.</summary>
        private static bool s_isInitialized = false;
        /// <summary>Stores the runtime database once its favorites table is ready, or null before; favorites writes are ignored until then.</summary>
        private static volatile MajDatabaseHandle? s_favoritesDatabase;

        /// <summary>Supplies a harmless selection when the library contains no collections.</summary>
        private static readonly SongCollection s_emptyCollection = SongCollection.Empty("default");
        /// <summary>Defines the portable favorites export filename.</summary>
        private const string MyFavoriteFileName = "MyFavorites.json";
        /// <summary>The legacy SQLite favorites database file name inside <see cref="MajEnv.RuntimeDirectory"/>, merged into the runtime database.</summary>
        private const string LegacyFavoriteDatabaseFileName = "MajFavorites.db";

        /// <summary>The page size of the recommendation feed; the server snapshot holds at most 150 charts, so two pages fetch all of it.</summary>
        private const int RecommendPageSize = 100;
        /// <summary>The number of recommendation feed pages fetched at most.</summary>
        private const int RecommendMaxPageCount = 2;
        /// <summary>The age after which a feed is fetched again, well within the server's 30-minute impression window.</summary>
        private static readonly TimeSpan s_recommendRefreshInterval = TimeSpan.FromMinutes(10);
        /// <summary>
        /// How far before the recorded end of the last chart changes range the next query starts, which covers the 60-second
        /// public cache of the chart list and changes written just after the server read the clock; repeated changes are harmless.
        /// </summary>
        private static readonly TimeSpan s_onlineChangesOverlap = TimeSpan.FromMinutes(2);
        /// <summary>
        /// The age after which the whole chart list is read again instead of only its changes, because the server orders the
        /// list by recent activity, which the changes do not report.
        /// </summary>
        private static readonly TimeSpan s_onlineFullRefreshInterval = TimeSpan.FromDays(30);
        /// <summary>Stores the last successfully fetched feed of each endpoint, which rebuilds its folder whenever the library is republished.</summary>
        private static readonly ConcurrentDictionary<ApiEndpoint, RecommendFeedState> s_recommendStates = new();
        /// <summary>Stores the chart instances owned by recommendation folders because their endpoint's chart list lacks them.</summary>
        private static ISongDetail[] s_recommendCharts = Array.Empty<ISongDetail>();
        /// <summary>Stores the last feed generation handed out; every fetched feed takes the next one.</summary>
        private static int s_recommendGeneration = 0;
        /// <summary>Initializes favorites storage and save handling without loading or refreshing collections.</summary>
        /// <param name="cancellationToken">Cancels waiting or initialization before save handling is registered.</param>
        /// <returns>A task which completes when storage is ready for explicit collection refreshes.</returns>
        /// <exception cref="OperationCanceledException">Initialization was canceled.</exception>
        /// <exception cref="IOException">The root directory or favorite storage could not be accessed.</exception>
        /// <exception cref="SQLiteException">The favorites database could not be initialized.</exception>
        internal static async Task InitAsync(CancellationToken cancellationToken = default)
        {
            await s_refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (s_isInitialized)
                {
                    return;
                }
                var favoriteHashes = await Task.Run(async () =>
                {
                    var rootDirectory = MajEnv.ChartDirectory;
                    if (!rootDirectory.Exists)
                    {
                        FileSystem.Directory.Create(rootDirectory.Location);
                        rootDirectory.CreateDirectory("default");
                    }
                    return await LoadFavoriteHashesAsync().ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                s_myFavorites = new MyFavoriteSongCollection(new List<ISongDetail>(), favoriteHashes);
                s_isInitialized = true;
                GameManager.OnSave += OnSave;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                throw;
            }
            finally
            {
                s_refreshLock.Release();
            }
        }

        /// <summary>Refreshes local collections and playlists while retaining all published online base collections.</summary>
        /// <param name="progressReporter">Receives local loading and cleanup status messages.</param>
        /// <param name="cancellationToken">Cancels waiting or loading before publication; committed cleanup is not canceled.</param>
        /// <returns>A task which completes after publication and obsolete local-chart cleanup.</returns>
        /// <exception cref="OperationCanceledException">The refresh was canceled before publication.</exception>
        /// <exception cref="IOException">The root directory could not be accessed.</exception>
        internal static Task RefreshLocal(IProgress<string>? progressReporter = null, CancellationToken cancellationToken = default)
        {
            return RefreshCollectionsAsync(false, progressReporter, cancellationToken);
        }

        /// <summary>Refreshes online collections without reloading local charts or playlist files.</summary>
        /// <param name="progressReporter">Receives online loading and cleanup status messages.</param>
        /// <param name="cancellationToken">Cancels waiting or loading before publication; committed cleanup is not canceled.</param>
        /// <returns>A task which completes after publication and obsolete online-chart cleanup.</returns>
        /// <exception cref="OperationCanceledException">The refresh was canceled before publication.</exception>
        /// <exception cref="IOException">An endpoint cache directory could not be accessed.</exception>
        internal static Task RefreshOnline(IProgress<string>? progressReporter = null, CancellationToken cancellationToken = default)
        {
            return RefreshCollectionsAsync(true, progressReporter, cancellationToken);
        }

        /// <summary>Replaces one collection source and rebuilds shared views under the storage refresh lock.</summary>
        /// <param name="refreshOnline">Whether to replace online collections rather than local collections.</param>
        /// <param name="progressReporter">Receives loading and cleanup status messages.</param>
        /// <param name="cancellationToken">Cancels work before the replacement library is committed.</param>
        /// <returns>A task which completes after publication and obsolete-chart cleanup.</returns>
        /// <exception cref="OperationCanceledException">Waiting or loading was canceled.</exception>
        /// <exception cref="IOException">The selected source's storage could not be accessed.</exception>
        private static async Task RefreshCollectionsAsync(bool refreshOnline, IProgress<string>? progressReporter, CancellationToken cancellationToken)
        {
            await s_refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            StorageSnapshot? snapshot = null;
            var isPublished = false;
            try
            {
                if (!s_isInitialized)
                {
                    return;
                }
                var oldCollections = Collections;
                var oldCharts = s_allCharts;
                var oldRecommendCharts = s_recommendCharts;
                snapshot = await Task.Run(() =>
                {
                    if (refreshOnline)
                    {
                        return CreateOnlineSnapshotAsync(progressReporter, cancellationToken);
                    }
                    return CreateLocalSnapshotAsync(progressReporter, cancellationToken);
                }, cancellationToken).ConfigureAwait(false);
                progressReporter?.Report("MAJTEXT_CLEANING_UP".i18n());
                cancellationToken.ThrowIfCancellationRequested();
                snapshot = AddRecommendCollections(snapshot);
                PublishSnapshot(snapshot);
                isPublished = true;
                RestoreSelection();
                await DisposeReplacedChartsAsync(oldCharts, oldCollections, snapshot).ConfigureAwait(false);
                await DisposeReplacedChartsAsync(oldRecommendCharts, s_recommendCharts).ConfigureAwait(false);
                MajDebug.LogInfo(nameof(SongStorage), $"Loaded chart count: {TotalChartCount}");
                if (refreshOnline)
                {
                    MajEnv.Online.ClearResponseCache();
                }
            }
            catch (Exception e)
            {
                if (!isPublished && snapshot is not null)
                {
                    DisposeNewCharts(snapshot.AllCharts);
                }
                MajDebug.LogException(e);
                throw;
            }
            finally
            {
                s_refreshLock.Release();
            }
        }

        /// <summary>Loads local base collections and playlist definitions without fetching or replacing online charts.</summary>
        /// <param name="progressReporter">Receives local chart loading status messages.</param>
        /// <param name="cancellationToken">Cancels loading or rebuilding shared views.</param>
        /// <returns>An unpublished replacement retaining the online source's chart instances.</returns>
        /// <exception cref="OperationCanceledException">Loading was canceled.</exception>
        /// <exception cref="IOException">The chart root could not be accessed.</exception>
        private static async Task<StorageSnapshot> CreateLocalSnapshotAsync(IProgress<string>? progressReporter, CancellationToken cancellationToken)
        {
            var rootDirectory = MajEnv.ChartDirectory;
            var collections = await GetLocalCollections(rootDirectory, progressReporter, cancellationToken).ConfigureAwait(false);
            var localCharts = collections.SelectMany(collection => collection.GetOriginSnapshot()).ToArray();
            try
            {
                var localPlaylists = await LoadLocalPlaylistDefinitionsAsync(rootDirectory, cancellationToken).ConfigureAwait(false);
                collections.AddRange(Collections.Where(collection => collection.IsOnline && collection.Type == ChartStorageType.List));
                var onlinePlaylists = Collections.OfType<OnlineSongCollection>()
                    .Where(collection => collection.Type is ChartStorageType.PlayList or ChartStorageType.Dan)
                    .ToArray();
                var favoriteHashes = new HashSet<string>(s_myFavorites.ExportHashSet());
                var snapshot = await BuildSnapshotAsync(collections, localPlaylists, favoriteHashes, cancellationToken).ConfigureAwait(false);
                return await RebindOnlinePlaylistsAsync(snapshot, onlinePlaylists, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                DisposeUnpublishedCharts(localCharts);
                throw;
            }
        }

        /// <summary>Loads online base collections while reusing local charts and previously loaded local playlist definitions.</summary>
        /// <param name="progressReporter">Receives online chart loading status messages.</param>
        /// <param name="cancellationToken">Cancels loading or rebuilding shared views.</param>
        /// <returns>An unpublished replacement retaining the local source's chart instances.</returns>
        /// <exception cref="OperationCanceledException">Loading was canceled.</exception>
        /// <exception cref="IOException">An endpoint cache directory could not be accessed.</exception>
        private static async Task<StorageSnapshot> CreateOnlineSnapshotAsync(IProgress<string>? progressReporter, CancellationToken cancellationToken)
        {
            var onlineCollections = await GetOnlineCollections(progressReporter, cancellationToken).ConfigureAwait(false);
            try
            {
                var collections = Collections.Where(collection => !collection.IsOnline && !collection.IsVirtual
                        && collection.Type == ChartStorageType.List)
                    .ToList();
                collections.AddRange(onlineCollections);
                var onlinePlaylists = Array.Empty<OnlineSongCollection>();
                if (MajEnv.SystemSettings.Network.Online.Enable)
                {
                    onlinePlaylists = Collections.OfType<OnlineSongCollection>()
                        .Where(collection => collection.Type is ChartStorageType.PlayList or ChartStorageType.Dan)
                        .ToArray();
                }
                var favoriteHashes = new HashSet<string>(s_myFavorites.ExportHashSet());
                var snapshot = await BuildSnapshotAsync(collections, s_localPlaylistDefinitions, favoriteHashes, cancellationToken).ConfigureAwait(false);
                return await RebindOnlinePlaylistsAsync(snapshot, onlinePlaylists, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                DisposeNewCharts(onlineCollections.SelectMany(collection => collection.GetOriginSnapshot()));
                throw;
            }
        }

        /// <summary>Publishes the chart, favorite, collection and count snapshots after the selected source and all shared views are ready.</summary>
        /// <param name="snapshot">The completed replacement library.</param>
        private static void PublishSnapshot(StorageSnapshot snapshot)
        {
#if GODOT
            // Mount local media only when the original chart identity matches a catalog record.
            if (snapshot.AllCharts.Any(song => song.IsOnline))
            {
                var sources = new Dictionary<string, SongDetail>(StringComparer.Ordinal);
                foreach (var source in snapshot.AllCharts.OfType<SongDetail>())
                {
                    sources.TryAdd(source.Hash, source);
                }
                foreach (var entry in snapshot.AllCharts.OfType<OnlineSongDetail>())
                {
                    sources.TryGetValue(entry.Hash, out var source);
                    entry.MountedSong = source;
                }
            }
#endif
            s_allCharts = snapshot.AllCharts;
            s_myFavorites = snapshot.Favorites;
            s_localPlaylistDefinitions = snapshot.LocalPlaylists;
            Interlocked.Exchange(ref s_totalChartCount, snapshot.AllCharts.LongLength);
            Collections = snapshot.Collections;
            s_recommendCharts = GetRecommendOnlyCharts(snapshot.Collections, snapshot.AllCharts);
            s_collectionIndex = Collections.Length == 0 ? 0 : s_collectionIndex.Clamp(0, Collections.Length - 1);
        }

        /// <summary>Restores the saved collection GUID and song identity without changing the persisted selection.</summary>
        /// <remarks>Unavailable collections or songs keep their saved identities so later refreshes can restore them.</remarks>
        internal static void RestoreSelection()
        {
            var listConfig = MajEnv.RuntimeConfig.List;
            var index = Array.FindIndex(Collections, collection => collection.Id == listConfig.SelectedDirGuid);
            CollectionIndex = index < 0 ? CollectionIndex : index;
            if (index < 0)
            {
                return;
            }
            var collection = Collections[index];
            var song = FindSongById(collection, listConfig.SelectedSongId);
            if (song is not null)
            {
                collection.SetCursor(song);
            }
        }

        /// <summary>Finds the song saved as the list selection in the saved collection.</summary>
        /// <returns>The selected song, or null when the saved collection or song is unavailable.</returns>
        internal static ISongDetail? FindSelectedSong()
        {
            var listConfig = MajEnv.RuntimeConfig.List;
            var collection = Array.Find(Collections, collection => collection.Id == listConfig.SelectedDirGuid);
            return collection is null ? null : FindSongById(collection, listConfig.SelectedSongId);
        }

        /// <summary>Writes the identity markers of the saved list selection's collection and chart when they are not stored yet.</summary>
        /// <remarks>
        /// Identity markers are created lazily: scanning only reads them, and a collection or chart without one uses an
        /// identity derived from its location, which every scan derives again. The saved selection is the only place these
        /// identities are stored, so writing the markers of exactly the selected collection and chart keeps the selection
        /// valid after their folders are renamed or moved, without creating a marker in every chart. Each marker is written
        /// at most once; a failure is logged, and the location-derived identity keeps restoring the selection as long as the
        /// folder stays where it is.
        /// </remarks>
        internal static void PersistSelectionIds()
        {
            var listConfig = MajEnv.RuntimeConfig.List;
            var collection = Array.Find(Collections, collection => collection.Id == listConfig.SelectedDirGuid);
            if (collection is null)
            {
                return;
            }
#if GODOT
            // The checkout and bundled collections are read-only inputs to the host.
            if (collection.Directory is not null && !InWritableLibrary(collection.Directory.Location))
            {
                return;
            }
#endif
            try
            {
                collection.PersistId();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                MajDebug.LogWarning(nameof(SongStorage), $"Failed to persist the identity of collection '{collection.Path}': {exception.Message}");
            }
            if (FindSongById(collection, listConfig.SelectedSongId) is not SongDetail song)
            {
                return;
            }
#if GODOT
            if (!InWritableLibrary(song.TrackPath))
            {
                return;
            }
#endif
            try
            {
                song.PersistId();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                MajDebug.LogWarning(nameof(SongStorage), $"Failed to persist the identity of chart '{song.Title}': {exception.Message}");
            }
        }

#if GODOT
        /// <summary>Limits identity marker creation to the profile's writable song directory.</summary>
        /// <param name="path">Candidate collection or audio file location.</param>
        /// <returns>True for entries inside the profile library.</returns>
        private static bool InWritableLibrary(string path)
        {
            var relative = Path.GetRelativePath(MajEnv.ChartDirectory.Location, path);
            return !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }
#endif
        /// <summary>Finds a song of a collection by its <see cref="ISongDetail.Id"/>.</summary>
        /// <param name="collection">The collection to search.</param>
        /// <param name="songId">The song identity, or an empty string for no selection.</param>
        /// <returns>The first song with the identity, or null when the identity is empty or not found.</returns>
        internal static ISongDetail? FindSongById(SongCollection collection, string songId)
        {
            if (string.IsNullOrEmpty(songId))
            {
                return null;
            }
            foreach (var song in collection)
            {
                if (song.Id == songId)
                {
                    return song;
                }
            }
            return null;
        }

        /// <summary>Releases obsolete songs after publication, using verified online edits when available.</summary>
        /// <param name="oldCharts">The original base chart array, including songs hidden by filters.</param>
        /// <param name="oldCollections">The previously published collections.</param>
        /// <param name="snapshot">The committed replacement library.</param>
        /// <returns>A task that completes after all obsolete songs finish asynchronous cleanup.</returns>
        private static Task DisposeReplacedChartsAsync(ISongDetail[] oldCharts, SongCollection[] oldCollections, StorageSnapshot snapshot)
        {
            if (oldCharts.Length == 0)
            {
                return Task.CompletedTask;
            }

            // Both snapshot builders append online base lists after the local songs. Exclude this suffix from
            // the comparison only when we can account for every old endpoint, regardless of its display order.
            var previousLocalCount = oldCharts.Length;
            var currentLocalCount = snapshot.AllCharts.Length;
            var currentLists = new Dictionary<ApiEndpoint, OnlineSongCollection>();
            foreach (var collection in snapshot.Collections)
            {
                if (collection is OnlineSongCollection { Type: ChartStorageType.List } online)
                {
                    if (currentLocalCount < online.OriginCount || !currentLists.TryAdd(online.Source, online))
                    {
                        return DisposeReplacedChartsAsync(oldCharts, snapshot.AllCharts);
                    }
                    currentLocalCount -= online.OriginCount;
                }
            }
            var displaced = new HashSet<ISongDetail>(SongReferenceComparer.Instance);
            foreach (var collection in oldCollections)
            {
                if (collection is not OnlineSongCollection { Type: ChartStorageType.List } previous)
                {
                    continue;
                }
                if (previousLocalCount < previous.OriginCount || !currentLists.Remove(previous.Source, out var current)
                    || !current.TryCollectReplacedCharts(previous, displaced))
                {
                    // Removed, duplicated or fully reloaded endpoint. No cleanup has started yet.
                    return DisposeReplacedChartsAsync(oldCharts, snapshot.AllCharts);
                }
                previousLocalCount -= previous.OriginCount;
            }
            return DisposeUnretainedChartsAsync(oldCharts.AsSpan(0, previousLocalCount),
                snapshot.AllCharts.AsSpan(0, currentLocalCount), displaced);
        }

        /// <summary>Compares owner arrays by reference when there is no incremental list revision.</summary>
        /// <param name="oldCharts">The previous chart instances.</param>
        /// <param name="newCharts">The instances retained by the newly published owner.</param>
        /// <returns>A task that completes after all obsolete songs finish asynchronous cleanup.</returns>
        private static Task DisposeReplacedChartsAsync(ISongDetail[] oldCharts, ISongDetail[] newCharts)
        {
            if (oldCharts.Length == 0 || ReferenceEquals(oldCharts, newCharts))
            {
                return Task.CompletedTask;
            }

            // A full reload or a reordered endpoint can displace every slot. Size the fallback set once
            // without reserving the whole library for a sparse change.
            var capacity = oldCharts.Length;
            var overlap = Math.Min(oldCharts.Length, newCharts.Length);
            for (var i = 0; i < overlap; i++)
            {
                if (ReferenceEquals(oldCharts[i], newCharts[i]))
                {
                    capacity--;
                }
            }
            if (capacity == 0)
            {
                return Task.CompletedTask;
            }
            var displaced = new HashSet<ISongDetail>(capacity, SongReferenceComparer.Instance);
            return DisposeUnretainedChartsAsync(oldCharts, newCharts, displaced);
        }

        /// <summary>Excludes retained references and waits only for the cleanup operations that are still pending.</summary>
        /// <param name="previous">The previous owner range still needing a reference comparison.</param>
        /// <param name="current">The corresponding range in the replacement library.</param>
        /// <param name="displaced">The reference set of already identified removals, extended by this comparison.</param>
        /// <returns>A task that observes every asynchronous disposal, or a completed task when none are pending.</returns>
        private static Task DisposeUnretainedChartsAsync(ReadOnlySpan<ISongDetail> previous, ReadOnlySpan<ISongDetail> current,
            HashSet<ISongDetail> displaced)
        {
            for (var i = 0; i < previous.Length; i++)
            {
                if (i >= current.Length || !ReferenceEquals(previous[i], current[i]))
                {
                    displaced.Add(previous[i]);
                }
            }
            // A moved song or a repeated reference may still be owned at another position.
            for (var i = 0; i < current.Length && displaced.Count != 0; i++)
            {
                displaced.Remove(current[i]);
            }

            List<Task>? pending = null;
            foreach (var chart in displaced)
            {
                var cleanup = DisposeChartAsync(chart);
                if (!cleanup.IsCompletedSuccessfully)
                {
                    (pending ??= new List<Task>()).Add(cleanup);
                }
            }
            return pending is null ? Task.CompletedTask : Task.WhenAll(pending);
        }

        /// <summary>Observes native chart cleanup failures without invalidating an already committed library.</summary>
        /// <param name="chart">The obsolete chart instance to release.</param>
        /// <returns>A task which completes after cleanup or logging a cleanup failure.</returns>
        private static async Task DisposeChartAsync(ISongDetail chart)
        {
            try
            {
                switch (chart)
                {
                    case OnlineSongDetail online:
                        await online.DisposeAsync().ConfigureAwait(false);
                        break;
                    case SongDetail local:
#if GODOT
                        local.Dispose();
#else
                        await local.DisposeAsync().ConfigureAwait(false);
#endif
                        break;
                }
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
        }

        /// <summary>Rebuilds user online playlists without interleaving a collection refresh or publishing canceled work.</summary>
        /// <param name="progressReporter">Receives favorite-list fetch status messages.</param>
        /// <param name="cancellationToken">Cancels waiting or fetching before the playlist list is published.</param>
        /// <returns>True when every enabled, logged-in endpoint was fetched successfully.</returns>
        /// <exception cref="OperationCanceledException">Waiting or fetching was canceled.</exception>
        internal static async Task<bool> RefreshUserOnlineFavAsync(IProgress<string>? progressReporter = null, CancellationToken cancellationToken = default)
        {
            await s_refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!MajEnv.SystemSettings.Network.Online.Enable)
                {
                    return true;
                }
                var isSuccessful = true;
                var collections = new List<SongCollection>(Collections);
                foreach (var api in MajEnv.ApiEndpoints.OrderBy(endpoint => endpoint.Name))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (api is null || string.IsNullOrEmpty(api.Name) || MajEnv.Online.FindContext(api) is not { IsLoggedIn: true } context)
                    {
                        continue;
                    }
                    try
                    {
                        MajDebug.LogInfo(nameof(SongStorage), $"[Online]Fetching fav list from {api.Url.OriginalString}");
                        progressReporter?.Report(ZString.Format("MAJTEXT_SCANNING_FAVORITES_FROM_{0}".i18n(), api.Name));
                        var danInfos = await context.Account.GetFavoriteCollectionsAsync(cancellationToken).ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();
                        if (danInfos is null)
                        {
                            isSuccessful = false;
                            continue;
                        }
                        var replacement = new List<SongCollection>(danInfos.Length);
                        foreach (var dan in danInfos)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var collection = await GetOnlineDanCollectionAsync(s_allCharts, dan, api).ConfigureAwait(false);
                            if (collection is not null)
                            {
                                replacement.Add(collection);
                            }
                        }
                        cancellationToken.ThrowIfCancellationRequested();
                        collections.RemoveAll(collection => collection is OnlineSongCollection online
                            && ReferenceEquals(online.Source, api)
                            && online.Type is ChartStorageType.PlayList or ChartStorageType.Dan);
                        collections.AddRange(replacement);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception e)
                    {
                        isSuccessful = false;
                        MajDebug.LogError(nameof(SongStorage), $"[Online]Fetching fav list from {api.Url.OriginalString} failed because of {e.Message}");
                        MajDebug.LogException(e);
                    }
                }
                cancellationToken.ThrowIfCancellationRequested();
                Collections = collections.ToArray();
                s_collectionIndex = Collections.Length == 0 ? 0 : s_collectionIndex.Clamp(0, Collections.Length - 1);
                return isSuccessful;
            }
            finally
            {
                s_refreshLock.Release();
            }
        }

        #region Recommendations
        /// <summary>
        /// Rebuilds the personal recommendation folders: one for each logged-in endpoint, placed after that
        /// endpoint's chart list. Folders of endpoints that are no longer logged in, or that have nothing to
        /// recommend, are removed. Recommendations are optional, so failures are only logged.
        /// </summary>
        /// <param name="progressReporter">Receives recommendation fetch status messages.</param>
        /// <returns>A task which completes after the folders are published and obsolete charts are released.</returns>
        internal static async Task RefreshRecommendAsync(IProgress<string>? progressReporter = null)
        {
            if (!MajEnv.SystemSettings.Network.Online.Enable)
            {
                return;
            }
            await s_refreshLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!s_isInitialized)
                {
                    return;
                }
                var recommendCollections = new List<OnlineSongCollection>();
                foreach (var api in MajEnv.ApiEndpoints.OrderBy(endpoint => endpoint.Name))
                {
                    if (api is null || string.IsNullOrEmpty(api.Name) || !MajEnv.Online.IsLoggedIn(api))
                    {
                        continue;
                    }
                    try
                    {
                        MajDebug.LogInfo(nameof(SongStorage), $"[Online]Fetching recommendations from {api.Url.OriginalString}");
                        progressReporter?.Report(ZString.Format("MAJTEXT_SCANNING_RECOMMENDATIONS_FROM_{0}".i18n(), api.Name));
                        var charts = await FetchRecommendFeedAsync(api).ConfigureAwait(false);
                        // An empty feed is the server saying there is nothing to recommend: no folder
                        if (charts is not null && charts.Length != 0)
                        {
                            recommendCollections.Add(CreateRecommendCollection(api, charts, s_allCharts));
                        }
                    }
                    catch (Exception e)
                    {
                        MajDebug.LogError(nameof(SongStorage), $"[Online]Fetching recommendations from {api.Url.OriginalString} failed because of {e.Message}");
                        MajDebug.LogException(e);
                    }
                }
                var collections = Collections.Where(collection => collection.Type != ChartStorageType.Recommend).ToList();
                InsertRecommendCollections(collections, recommendCollections);
                await PublishRecommendCollectionsAsync(collections.ToArray()).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
            finally
            {
                s_refreshLock.Release();
            }
        }

        /// <summary>
        /// Fetches again the recommendation feeds older than <see cref="s_recommendRefreshInterval"/>, before the
        /// server stops accepting their impressions. Existing folders are replaced in place, so folder indices stay
        /// valid while another scene is running; the List scene shows the new folders the next time it loads.
        /// An empty feed therefore empties its folder rather than removing it, and the next
        /// <see cref="RefreshRecommendAsync"/> drops it. A failed fetch keeps the old folder.
        /// Called periodically by the List scene and when a game starts. A refresh already running is waited for,
        /// so the returned task only completes once the stale feeds were served again.
        /// </summary>
        /// <returns>A task which completes after the refreshed folders are published.</returns>
        internal static async Task RefreshStaleRecommendAsync()
        {
            await s_refreshLock.WaitAsync().ConfigureAwait(false);
            try
            {
                var now = DateTime.UtcNow;
                var collections = Collections.ToArray();
                var isChanged = false;
                for (var i = 0; i < collections.Length; i++)
                {
                    if (collections[i] is not OnlineSongCollection { Type: ChartStorageType.Recommend } folder)
                    {
                        continue;
                    }
                    var api = folder.Source;
                    if (s_recommendStates.TryGetValue(api, out var state) && now - state.FetchedAt < s_recommendRefreshInterval)
                    {
                        continue;
                    }
                    try
                    {
                        MajDebug.LogInfo(nameof(SongStorage), $"[Online]Refreshing recommendations from {api.Url.OriginalString}");
                        var charts = await FetchRecommendFeedAsync(api).ConfigureAwait(false);
                        if (charts is null)
                        {
                            // Failed: keep showing the old folder; its fetch time is unchanged, so the next game retries
                            continue;
                        }
                        collections[i] = CreateRecommendCollection(api, charts, s_allCharts);
                        isChanged = true;
                    }
                    catch (Exception e)
                    {
                        MajDebug.LogError(nameof(SongStorage), $"[Online]Refreshing recommendations from {api.Url.OriginalString} failed because of {e.Message}");
                        MajDebug.LogException(e);
                    }
                }
                if (isChanged)
                {
                    ReplaceRecommendCollections(collections);
                }
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
            finally
            {
                s_refreshLock.Release();
            }
        }

        /// <summary>
        /// Changes every time the endpoint's feed is fetched; a new batch lets charts be reported as seen again.
        /// </summary>
        /// <param name="api">The endpoint whose feed generation is requested.</param>
        /// <returns>The generation of the endpoint's last fetched feed, or 0 before the first fetch.</returns>
        internal static int GetRecommendGeneration(ApiEndpoint api)
        {
            return s_recommendStates.TryGetValue(api, out var state) ? state.Generation : 0;
        }

        /// <summary>Fetches an endpoint's recommendation feed and records it as the endpoint's current feed.</summary>
        /// <param name="api">The endpoint whose feed is requested.</param>
        /// <returns>
        /// The recommended charts in server order, or null if the feed could not be fetched. The server answers
        /// 200 [] when it has nothing to recommend; nothing in the old folder is served then (so impressions for
        /// it stop counting), so callers must not keep the old folder.
        /// </returns>
        private static async Task<MajnetSongDetail[]?> FetchRecommendFeedAsync(ApiEndpoint api)
        {
            if (MajEnv.Online.FindContext(api) is not { IsLoggedIn: true } context)
            {
                return null;
            }
            var charts = new List<MajnetSongDetail>(RecommendPageSize);
            for (var page = 0; page < RecommendMaxPageCount; page++)
            {
                var feed = await context.Catalog.GetFeedAsync(page, RecommendPageSize, MajEnv.GlobalCT).ConfigureAwait(false);
                if (feed is null)
                {
                    if (page == 0)
                    {
                        return null;
                    }
                    break;
                }
                foreach (var chart in feed)
                {
                    charts.Add(ChartCatalog.ToDetail(chart));
                }
                if (feed.Length < RecommendPageSize)
                {
                    break;
                }
            }
            var result = charts.ToArray();
            s_recommendStates[api] = new RecommendFeedState
            {
                FetchedAt = DateTime.UtcNow,
                Generation = Interlocked.Increment(ref s_recommendGeneration),
                Charts = result
            };
            return result;
        }

        /// <summary>Builds an endpoint's recommendation folder from a fetched feed without network requests.</summary>
        /// <param name="api">The endpoint which served the feed.</param>
        /// <param name="charts">The recommended charts in server order.</param>
        /// <param name="baseCharts">The base chart instances of the library the folder is published with.</param>
        /// <returns>The folder, keeping the server order and dropping repeated charts.</returns>
        /// <remarks>
        /// The endpoint's songs from the chart list are reused, so loaded covers and tracks are shared and scores are
        /// uploaded to the same endpoint. Charts uploaded after the list was fetched get songs of their own, owned by
        /// the recommendation folders and reused until the chart list contains them; their file digests are recorded
        /// as they are downloaded.
        /// </remarks>
        /// <exception cref="IOException">The object store directory could not be created.</exception>
        private static OnlineSongCollection CreateRecommendCollection(ApiEndpoint api, MajnetSongDetail[] charts, ISongDetail[] baseCharts)
        {
            var knownSongs = new Dictionary<string, OnlineSongDetail>(StringComparer.Ordinal);
            foreach (var song in baseCharts.Concat(s_recommendCharts))
            {
                if (song is OnlineSongDetail online && ReferenceEquals(online.ServerInfo, api))
                {
                    knownSongs.TryAdd(online.Hash, online);
                }
            }
            var created = new List<ISongDetail>();
            try
            {
                var songs = new List<ISongDetail>(charts.Length);
                var addedHashes = new HashSet<string>(StringComparer.Ordinal);
                foreach (var chart in charts)
                {
                    if (!addedHashes.Add(chart.Hash))
                    {
                        continue;
                    }
                    if (!knownSongs.TryGetValue(chart.Hash, out var song))
                    {
                        song = new OnlineSongDetail(api, chart, OnlineChartCache.Shared.GetOrCreateRecord(api, chart));
                        created.Add(song);
                    }
                    songs.Add(song);
                }
                var name = ZString.Format("MAJTEXT_COLLECTION_RECOMMEND_{0}".i18n(), api.Name);
                return new OnlineSongCollection(api, name, songs.ToArray())
                {
                    Id = GetRecommendCollectionId(api),
                    Type = ChartStorageType.Recommend
                };
            }
            catch
            {
                DisposeUnpublishedCharts(created);
                throw;
            }
        }

        /// <summary>Carries the published recommendation folders into a replacement library, rebound to its chart instances.</summary>
        /// <param name="snapshot">The complete, unpublished replacement library.</param>
        /// <returns>The replacement library including the rebuilt folders, which are dropped while online functions are disabled.</returns>
        private static StorageSnapshot AddRecommendCollections(StorageSnapshot snapshot)
        {
            if (!MajEnv.SystemSettings.Network.Online.Enable)
            {
                return snapshot;
            }
            var recommendCollections = new List<OnlineSongCollection>();
            foreach (var collection in Collections)
            {
                if (collection is not OnlineSongCollection { Type: ChartStorageType.Recommend } folder ||
                    !s_recommendStates.TryGetValue(folder.Source, out var state))
                {
                    continue;
                }
                try
                {
                    recommendCollections.Add(CreateRecommendCollection(folder.Source, state.Charts, snapshot.AllCharts));
                }
                catch (Exception e)
                {
                    MajDebug.LogException(e);
                }
            }
            if (recommendCollections.Count == 0)
            {
                return snapshot;
            }
            var collections = new List<SongCollection>(snapshot.Collections);
            InsertRecommendCollections(collections, recommendCollections);
            return new StorageSnapshot(collections.ToArray(), snapshot.AllCharts, snapshot.Favorites, snapshot.LocalPlaylists);
        }

        /// <summary>Places each recommendation folder right after its endpoint's chart list, or last when the list is missing.</summary>
        /// <param name="collections">The collections in display order, without recommendation folders.</param>
        /// <param name="recommendCollections">The recommendation folders in endpoint-name order.</param>
        private static void InsertRecommendCollections(List<SongCollection> collections, IEnumerable<OnlineSongCollection> recommendCollections)
        {
            foreach (var recommend in recommendCollections)
            {
                var listIndex = collections.FindIndex(collection => collection is OnlineSongCollection online &&
                                                                    online.Type == ChartStorageType.List &&
                                                                    ReferenceEquals(online.Source, recommend.Source));
                if (listIndex == -1)
                {
                    collections.Add(recommend);
                }
                else
                {
                    collections.Insert(listIndex + 1, recommend);
                }
            }
        }

        /// <summary>
        /// Publishes collections whose recommendation folders were added, removed or replaced, restores the selection
        /// by collection identity, then releases the charts only the old folders owned.
        /// </summary>
        /// <param name="collections">The complete collections in display order.</param>
        /// <returns>A task which completes when the obsolete charts are released.</returns>
        private static async Task PublishRecommendCollectionsAsync(SongCollection[] collections)
        {
            var oldRecommendCharts = s_recommendCharts;
            Collections = collections;
            s_recommendCharts = GetRecommendOnlyCharts(collections, s_allCharts);
            RestoreSelection();
            await DisposeReplacedChartsAsync(oldRecommendCharts, s_recommendCharts).ConfigureAwait(false);
        }

        /// <summary>Publishes collections whose recommendation folders were replaced in place, so every index stays valid.</summary>
        /// <param name="collections">The complete collections in display order.</param>
        /// <remarks>
        /// The charts only the old folders owned are kept until the next full refresh releases them, since a game
        /// started from a folder may still be playing one of them.
        /// </remarks>
        private static void ReplaceRecommendCollections(SongCollection[] collections)
        {
            Collections = collections;
            s_recommendCharts = s_recommendCharts.Concat(GetRecommendOnlyCharts(collections, s_allCharts))
                                                 .Distinct(SongReferenceComparer.Instance)
                                                 .ToArray();
        }

        /// <summary>Finds the chart instances which recommendation folders reference but the base library does not own.</summary>
        /// <param name="collections">The collections to publish.</param>
        /// <param name="allCharts">The base chart instances published with them.</param>
        /// <returns>The distinct chart instances owned by the recommendation folders.</returns>
        private static ISongDetail[] GetRecommendOnlyCharts(SongCollection[] collections, ISongDetail[] allCharts)
        {
            // Recommendations are bounded by the feed size. Track only their references, in display order.
            var candidates = new HashSet<ISongDetail>(SongReferenceComparer.Instance);
            var ordered = new List<ISongDetail>();
            foreach (var collection in collections)
            {
                if (collection.Type != ChartStorageType.Recommend)
                {
                    continue;
                }
                foreach (var chart in collection.GetOriginSnapshot())
                {
                    if (candidates.Add(chart))
                    {
                        ordered.Add(chart);
                    }
                }
            }
            if (candidates.Count == 0)
            {
                return Array.Empty<ISongDetail>();
            }
            foreach (var chart in allCharts)
            {
                if (candidates.Remove(chart) && candidates.Count == 0)
                {
                    return Array.Empty<ISongDetail>();
                }
            }
            return ordered.Where(candidates.Contains).ToArray();
        }

        /// <summary>Derives an endpoint's folder identity, stable across fetches so the List scene can return to the folder it had selected.</summary>
        /// <param name="api">The endpoint owning the folder.</param>
        /// <returns>The folder identity.</returns>
        private static Guid GetRecommendCollectionId(ApiEndpoint api)
        {
            using var md5 = MD5.Create();
            return new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes($"recommend:{api.Url.OriginalString}")));
        }
        #endregion

        /// <summary>Loads enabled online base collections independently of the local chart root.</summary>
        /// <param name="progressReporter">Receives online loading status messages.</param>
        /// <param name="cancellationToken">Cancels fetching or cache loading.</param>
        /// <returns>The completed online base collections in endpoint-name order.</returns>
        /// <exception cref="OperationCanceledException">Loading was canceled.</exception>
        /// <exception cref="IOException">An endpoint cache directory could not be accessed.</exception>
        private static async Task<List<SongCollection>> GetOnlineCollections(IProgress<string>? progressReporter, CancellationToken cancellationToken)
        {
            var collections = new List<SongCollection>();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!MajEnv.SystemSettings.Network.Online.Enable)
                {
                    MajDebug.LogInfo(nameof(SongStorage), "[MaiChart Refresh]Online function was disabled, skipping.");
                    return collections;
                }
                foreach (var api in MajEnv.ApiEndpoints.OrderBy(endpoint => endpoint.Name))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (api is null || string.IsNullOrEmpty(api.Name))
                    {
                        continue;
                    }
                    MajDebug.LogInfo(nameof(SongStorage), $"[MaiChart Refresh]Fetching chart list from {api.Url.OriginalString}");
                    progressReporter?.Report(ZString.Format("MAJTEXT_SCANNING_CHARTS_FROM_{0}".i18n(), api.Name));
                    var collection = await GetOnlineCollection(api, progressReporter, cancellationToken).ConfigureAwait(false);
                    if (collection is not null)
                    {
                        collections.Add(collection);
                    }
                }
                cancellationToken.ThrowIfCancellationRequested();
                return collections;
            }
            catch
            {
                DisposeNewCharts(collections.SelectMany(collection => collection.GetOriginSnapshot()));
                throw;
            }
        }

        /// <summary>Scans every local collection with one scanner, whose worker threads are shared by all collections.</summary>
        /// <param name="rootDirectory">The chart root and its authoritative storage backend.</param>
        /// <param name="progressReporter">Receives the share of scanned chart directories, including directories without a chart.</param>
        /// <param name="cancellationToken">Cancels enumeration or parsing.</param>
        /// <returns>Every root collection, including empty directories, ordered by name after the entire scan succeeds.</returns>
        /// <remarks>
        /// Collection-level access and identity failures fault the scan rather than publishing a library with missing folders.
        /// Progress is pushed by the scanner's workers rather than polled from the thread pool, so the reported text keeps
        /// moving even when blocking storage calls elsewhere occupy every thread-pool thread.
        /// </remarks>
        /// <exception cref="OperationCanceledException">Scanning was canceled.</exception>
        /// <exception cref="IOException">The chart root could not be enumerated.</exception>
        private static Task<List<SongCollection>> GetLocalCollections(StorageDirectory rootDirectory, IProgress<string>? progressReporter, CancellationToken cancellationToken = default)
        {
            return Task.Run(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var directories = rootDirectory.EnumerateEntries()
#if GODOT
                    .Concat(MajEnv.MountedLibraries.SelectMany(library => library.EnumerateEntries()))
#endif
                    .Where(entry => entry.IsDirectory)
                    .ToArray();
                var scanningText = "MAJTEXT_SCANNING_CHARTS".i18n();
                progressReporter?.Report(FormatScanProgress(scanningText, 0d));
                Action<double>? reportProgress = null;
                if (progressReporter is not null)
                {
                    reportProgress = progress =>
                    {
                        var percent = Math.Min(99.99d, progress * 100d);
                        progressReporter.Report(FormatScanProgress(scanningText, percent));
                    };
                }
                using var scanner = new SongCollectionScanner(cancellationToken, reportProgress);
                var scans = new Task<SongCollection>[directories.Length];
                for (var i = 0; i < directories.Length; i++)
                {
                    scans[i] = GetCollection(new StorageDirectory(rootDirectory.FileSystem, directories[i].Location), scanner);
                }
                try
                {
                    await Task.WhenAll(scans).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                }
                catch
                {
                    // WhenAll has observed every scan, so the charts of the collections that succeeded are no longer shared.
                    DisposeUnpublishedCharts(scans.Where(scan => scan.Status == TaskStatus.RanToCompletion)
                                                  .SelectMany(scan => scan.Result.GetOriginSnapshot()));
                    throw;
                }
                progressReporter?.Report(FormatScanProgress(scanningText, 100d));
                return scans.Select(scan => scan.Result)
                            .OrderBy(collection => collection.Name)
                            .ToList();
            }, cancellationToken);
        }

        /// <summary>Formats the chart scanning status shown while local collections are scanned.</summary>
        /// <param name="scanningText">The localized scanning message.</param>
        /// <param name="percent">The completed percentage, between 0 and 100.</param>
        /// <returns>The status text with the percentage rounded to two decimals.</returns>
        private static string FormatScanProgress(string scanningText, double percent)
        {
            return $"{scanningText}...({percent:F2}%)";
        }

        /// <summary>Loads local playlist definitions without requiring their requested charts to be available yet.</summary>
        /// <param name="rootDirectory">The chart root containing local playlist JSON files.</param>
        /// <param name="cancellationToken">Cancels playlist loading.</param>
        /// <returns>The successfully loaded definitions in storage enumeration order.</returns>
        /// <exception cref="OperationCanceledException">Playlist loading was canceled.</exception>
        /// <exception cref="IOException">The chart root could not be enumerated.</exception>
        private static async Task<LocalPlaylistDefinition[]> LoadLocalPlaylistDefinitionsAsync(StorageDirectory rootDirectory, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fileNameComparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var danFiles = rootDirectory.EnumerateEntries()
#if GODOT
                .Concat(MajEnv.MountedLibraries.SelectMany(library => library.EnumerateEntries()))
#endif
                .Where(entry => !entry.IsDirectory && entry.Name.EndsWith(".json", fileNameComparison) && entry.Name != MyFavoriteFileName)
                .ToArray();
            var loadDanTasks = new Task<LocalPlaylistDefinition?>[danFiles.Length];
            for (var i = 0; i < danFiles.Length; i++)
            {
                var file = new StorageFile(rootDirectory.FileSystem, danFiles[i].Location);
                loadDanTasks[i] = LoadDanFileAsync(file, cancellationToken);
            }
            var definitions = await Task.WhenAll(loadDanTasks).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return definitions.Where(definition => definition is not null)
                .Select(definition => definition!)
                .ToArray();
        }

        /// <summary>Rebuilds aggregate, favorite and local playlist views from both sources' completed base collections.</summary>
        /// <param name="collections">The local and online base collections in display order.</param>
        /// <param name="localPlaylists">The loaded local playlist definitions to resolve without further storage access.</param>
        /// <param name="favoriteHashes">The committed favorite identities to retain in the replacement library.</param>
        /// <param name="cancellationToken">Cancels playlist rebinding before publication.</param>
        /// <returns>A complete, unpublished library snapshot with local derived views.</returns>
        /// <exception cref="OperationCanceledException">Playlist rebinding was canceled.</exception>
        private static async Task<StorageSnapshot> BuildSnapshotAsync(List<SongCollection> collections, LocalPlaylistDefinition[] localPlaylists, HashSet<string> favoriteHashes, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var allCharts = collections.SelectMany(collection => collection.GetOriginSnapshot()).ToArray();
            collections.Add(new SongCollection("All", allCharts));
            favoriteHashes = new HashSet<string>(favoriteHashes);
            var favoriteOrder = new Dictionary<string, int>(favoriteHashes.Count);
            foreach (var hash in favoriteHashes)
            {
                favoriteOrder.Add(hash, favoriteOrder.Count);
            }
            var favoriteSongs = allCharts.Where(chart => favoriteHashes.Contains(chart.Hash))
                .GroupBy(chart => chart.Hash)
                .Select(group => group.First())
                .OrderBy(chart => favoriteOrder[chart.Hash])
                .ToList();
            var favorites = new MyFavoriteSongCollection(favoriteSongs, favoriteHashes);
            collections.Add(favorites);
            foreach (var playlist in localPlaylists)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var collection = await GetLocalDanCollectionAsync(allCharts, playlist.Id, playlist.Info).ConfigureAwait(false);
                if (collection is null)
                {
                    continue;
                }
                collections.Add(collection);
                MajDebug.LogInfo(nameof(SongStorage), $"Loaded Dan: {playlist.Info.Name}");
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new StorageSnapshot(collections.ToArray(), allCharts, favorites, localPlaylists);
        }

        /// <summary>Rebinds retained online playlists and courses to the replacement library's current chart instances.</summary>
        /// <param name="snapshot">The replacement base library with local derived collections.</param>
        /// <param name="playlists">The online derived collections to retain without network requests.</param>
        /// <param name="cancellationToken">Cancels rebinding before publication.</param>
        /// <returns>The complete replacement library including rebound online derived collections.</returns>
        /// <exception cref="OperationCanceledException">Rebinding was canceled.</exception>
        private static async Task<StorageSnapshot> RebindOnlinePlaylistsAsync(StorageSnapshot snapshot, OnlineSongCollection[] playlists, CancellationToken cancellationToken)
        {
            var collections = new List<SongCollection>(snapshot.Collections);
            foreach (var playlist in playlists)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = playlist.Definition ?? playlist.DanInfo ?? new DanInfo
                {
                    Name = playlist.Name,
                    IsPlayList = playlist.Type == ChartStorageType.PlayList,
                    SongHashs = playlist.GetOriginSnapshot().Select(chart => chart.Hash).ToArray()
                };
                var rebound = await GetDanCollectionAsync(snapshot.AllCharts, playlist.Id, info, playlist.Source).ConfigureAwait(false);
                // Keep the complete definition even when every requested chart is temporarily unavailable.
                rebound ??= new OnlineSongCollection(playlist.Source, playlist.Name, Array.Empty<ISongDetail>())
                {
                    Id = playlist.Id,
                    Type = playlist.Type,
                    DanInfo = playlist.Type == ChartStorageType.Dan ? info : null,
                    Definition = info
                };
                collections.Add(rebound);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new StorageSnapshot(collections.ToArray(), snapshot.AllCharts, snapshot.Favorites, snapshot.LocalPlaylists);
        }

        /// <summary>Loads one local playlist definition while isolating malformed or unreadable files from neighboring playlists.</summary>
        /// <param name="file">The playlist JSON file and its storage backend.</param>
        /// <param name="cancellationToken">Cancels playlist loading.</param>
        /// <returns>The complete playlist definition, or null when the file is invalid.</returns>
        /// <exception cref="OperationCanceledException">Playlist loading was canceled.</exception>
        private static async Task<LocalPlaylistDefinition?> LoadDanFileAsync(StorageFile file, CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                Guid id;
                using (var idStream = file.OpenRead())
                {
                    id = GetGuidFromStream(idStream);
                }
                using var jsonStream = file.OpenRead();
                var (success, dan, exception) = await Serializer.Json.TryDeserializeAsync<DanInfo>(jsonStream).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (!success || dan is null)
                {
                    MajDebug.LogError(nameof(SongStorage), $"Failed to load dan from {file.Location}\nException: {exception}");
                    return null;
                }
                if (dan.Name is null || dan.SongHashs is null)
                {
                    MajDebug.LogError(nameof(SongStorage), $"Failed to load dan from {file.Location}: the name or song hashes are missing.");
                    return null;
                }
                return new LocalPlaylistDefinition(id, dan);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(SongStorage), $"Failed to load dan from {file.Location}\nException: {e}");
                return null;
            }
        }

        /// <summary>Builds one directory-backed collection on the scanner shared by every collection of the refresh.</summary>
        /// <param name="directory">The collection directory and its authoritative storage backend.</param>
        /// <param name="scanner">The scanner shared by all collections in this scan.</param>
        /// <returns>The scanned collection, including an empty collection when no charts are present.</returns>
        /// <remarks>Failures other than cancellation are logged with the collection's location before they fault the refresh.</remarks>
        /// <exception cref="DirectoryNotFoundException">The collection directory no longer exists.</exception>
        /// <exception cref="OperationCanceledException">The scanner's cancellation token was canceled.</exception>
        /// <exception cref="IOException">The directory or its identity marker could not be accessed.</exception>
        private static async Task<SongCollection> GetCollection(StorageDirectory directory, SongCollectionScanner scanner)
        {
            try
            {
                var entry = directory.Entry;
                if (entry is null || !entry.IsDirectory)
                {
                    throw new DirectoryNotFoundException($"Collection directory '{directory.Location}' does not exist.");
                }
                var charts = await scanner.ScanAsync(directory).ConfigureAwait(false);
                try
                {
                    return new SongCollection(directory, entry.Name, charts);
                }
                catch
                {
                    DisposeUnpublishedCharts(charts);
                    throw;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                MajDebug.LogError(nameof(SongStorage), $"[MaiChart Scanner][{directory.Location}]Failed to scan collection: {e}");
                throw;
            }
        }

        /// <summary>Releases only newly constructed charts when a refresh reusing published songs fails.</summary>
        /// <param name="charts">The replacement charts, possibly including songs still owned by the library.</param>
        private static void DisposeNewCharts(IEnumerable<ISongDetail> charts)
        {
            var retained = new HashSet<ISongDetail>(s_allCharts, SongReferenceComparer.Instance);
            DisposeUnpublishedCharts(charts.Where(chart => !retained.Contains(chart)));
        }

        /// <summary>Releases never-published chart instances without waiting for Unity's main-thread cleanup.</summary>
        /// <param name="charts">The newly parsed instances which no published view owns.</param>
        private static void DisposeUnpublishedCharts(IEnumerable<ISongDetail> charts)
        {
            foreach (var chart in charts)
            {
                try
                {
                    if (chart is IDisposable disposable)
                    {
                        disposable.Dispose();
                    }
                }
                catch (Exception e)
                {
                    MajDebug.LogException(e);
                }
            }
        }

        /// <summary>Compares chart ownership by object identity rather than a chart implementation's value equality.</summary>
        private sealed class SongReferenceComparer : IEqualityComparer<ISongDetail>
        {
            /// <summary>Gets the reusable ownership comparer.</summary>
            public static SongReferenceComparer Instance { get; } = new();

            /// <summary>Checks whether two chart references denote the same owned instance.</summary>
            /// <param name="left">The first chart instance.</param>
            /// <param name="right">The second chart instance.</param>
            /// <returns>True only for identical object references.</returns>
            public bool Equals(ISongDetail? left, ISongDetail? right)
            {
                return ReferenceEquals(left, right);
            }

            /// <summary>Gets a hash code which is unaffected by a chart implementation's equality overrides.</summary>
            /// <param name="chart">The chart instance whose ownership identity is hashed.</param>
            /// <returns>The runtime identity hash code of the chart instance.</returns>
            public int GetHashCode(ISongDetail chart)
            {
                return RuntimeHelpers.GetHashCode(chart);
            }
        }

        /// <summary>Retains the complete local playlist definition so either source can resolve newly available charts.</summary>
        private sealed class LocalPlaylistDefinition
        {
            /// <summary>Gets the stable identity derived from the playlist file contents.</summary>
            public Guid Id { get; }

            /// <summary>Gets the requested chart hashes and course rules, including currently unresolved hashes.</summary>
            public DanInfo Info { get; }

            /// <summary>Stores a successfully loaded local playlist without resolving chart ownership yet.</summary>
            /// <param name="id">The identity derived from the playlist file contents.</param>
            /// <param name="info">The complete requested chart hashes and course rules.</param>
            public LocalPlaylistDefinition(Guid id, DanInfo info)
            {
                Id = id;
                Info = info;
            }
        }

        /// <summary>Owns the collections and chart instances of a complete, unpublished library.</summary>
        private sealed class StorageSnapshot
        {
            /// <summary>Gets all base and derived collections to publish together.</summary>
            public SongCollection[] Collections { get; }

            /// <summary>Gets the base chart instances owned by the snapshot.</summary>
            public ISongDetail[] AllCharts { get; }

            /// <summary>Gets the mutable favorites view belonging to the snapshot.</summary>
            public MyFavoriteSongCollection Favorites { get; }

            /// <summary>Gets the complete local playlist definitions retained for subsequent source refreshes.</summary>
            public LocalPlaylistDefinition[] LocalPlaylists { get; }

            /// <summary>Stores the results of a completed refresh without mutating the published library.</summary>
            /// <param name="collections">All collections in display order.</param>
            /// <param name="allCharts">All chart instances owned by the base collections.</param>
            /// <param name="favorites">The favorites view sharing the snapshot's chart instances.</param>
            /// <param name="localPlaylists">The complete local playlist definitions retained for later refreshes.</param>
            public StorageSnapshot(SongCollection[] collections, ISongDetail[] allCharts, MyFavoriteSongCollection favorites, LocalPlaylistDefinition[] localPlaylists)
            {
                Collections = collections;
                AllCharts = allCharts;
                Favorites = favorites;
                LocalPlaylists = localPlaylists;
            }
        }

        /// <summary>
        /// Fetches one online collection, refreshing the cached chart list from its changes when possible, and falling back
        /// to cached local charts after a fetch timeout or unavailable list.
        /// </summary>
        /// <param name="api">The online endpoint whose chart list is requested.</param>
        /// <param name="progressReporter">Receives fetch failure status messages.</param>
        /// <param name="cancellationToken">Cancels fetching or cached-chart scanning.</param>
        /// <returns>The online collection, cached charts, or an empty collection when loading fails.</returns>
        /// <remarks>
        /// The changes since the server's sync point are queried first. A complete range is applied to the cached list
        /// while the last full read is younger than <see cref="s_onlineFullRefreshInterval"/>; otherwise the whole list
        /// is read and the end of the range becomes the new sync point. A server without the changes API is always read
        /// in full, and an unreachable server lists the cached charts without trying the list.
        /// </remarks>
        /// <exception cref="OperationCanceledException">The caller canceled loading.</exception>
        /// <exception cref="IOException">The endpoint's cache directory could not be created.</exception>
        private static async Task<SongCollection?> GetOnlineCollection(ApiEndpoint api, IProgress<string>? progressReporter, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = api.Name;
            var cacheDirectory = MajEnv.CacheDirectory.CreateDirectory("Net").CreateDirectory(name);
            var collection = new OnlineSongCollection(api, cacheDirectory, name, Array.Empty<ISongDetail>());
            if (api.Url is null)
            {
                return collection;
            }
            MajDebug.LogInfo(nameof(SongStorage), "Loading online charts from:" + api.Url);
            try
            {
                var chartCache = OnlineChartCache.Shared;
                var syncPoint = await Task.Run(() => chartCache.GetSyncPoint(api), cancellationToken).ConfigureAwait(false);
                var queriedServer = chartCache.GetServerKey(api);
                var catalog = MajEnv.Online.GetContext(api).Catalog;
                var changesResponse = await catalog.GetChangesAsync(GetChangesQueryStart(syncPoint), token: cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (IsUnreachable(changesResponse))
                {
                    return await GetUnreachableOnlineCollectionAsync(api, cacheDirectory, progressReporter, cancellationToken).ConfigureAwait(false);
                }
                var changes = ReadChanges(api, changesResponse);
                var resolvedServer = await ResolveOnlineServerAsync(api, cancellationToken).ConfigureAwait(false);

                if (changes is { IsComplete: true } && syncPoint is { } point && queriedServer == resolvedServer
                    && DateTime.UtcNow - point.FullSyncAt < s_onlineFullRefreshInterval)
                {
                    var refreshed = await ApplyOnlineChartChangesAsync(api, cacheDirectory, changes, cancellationToken).ConfigureAwait(false);
                    if (refreshed is not null)
                    {
                        MajDebug.LogInfo(nameof(SongStorage), $"Loaded online charts list from {changes.Changes.Length} changes:" + refreshed.Count);
                        return refreshed;
                    }
                }

                var chartList = await catalog.GetListAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (chartList is null)
                {
                    return await GetUnreachableOnlineCollectionAsync(api, cacheDirectory, progressReporter, cancellationToken).ConfigureAwait(false);
                }
                var metadata = new MajnetSongDetail[chartList.Length];
                var ids = new Guid[chartList.Length];
                for (var i = 0; i < chartList.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    metadata[i] = ChartCatalog.ToDetail(chartList[i]);
                    ids[i] = chartList[i].Id;
                }
                var records = await SyncOnlineChartRecordsAsync(api, metadata, ids, changes?.To.UtcDateTime, cancellationToken).ConfigureAwait(false);
                var charts = new (MajnetSongDetail Detail, OnlineChartRecord Record)[chartList.Length];
                for (var i = 0; i < chartList.Length; i++)
                {
                    var chart = metadata[i];
                    var record = records.TryGetValue(chart.Id, out var synced)
                        ? synced
                        : chartCache.CreateTransientRecord(api, chart);
                    charts[i] = (chart, record);
                }
                // A full response with duplicate or missing identities cannot be matched to the unique cached rows.
                var version = records.Count == chartList.Length ? chartCache.GetListVersion(api) : null;
                var loaded = CreateOnlineSongCollection(api, cacheDirectory, charts, cancellationToken, version);
                MajDebug.LogInfo(nameof(SongStorage), "Loaded online charts list:" + loaded.Count);
                return loaded;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return await GetCachedOnlineCollectionAsync(api, cacheDirectory, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
                return collection;
            }
        }

        /// <summary>Fetches the identity of the server an endpoint reaches and resolves the key its charts are cached under.</summary>
        /// <param name="api">The endpoint.</param>
        /// <param name="cancellationToken">Cancels fetching the identity.</param>
        /// <returns>The server key to which this endpoint currently resolves.</returns>
        /// <remarks>
        /// The records are keyed by the server, so every address of one server, such as a reverse proxy, shares them;
        /// without a reported identity, the key remembered for the endpoint is kept.
        /// </remarks>
        /// <exception cref="OperationCanceledException">The caller canceled fetching.</exception>
        private static async Task<string> ResolveOnlineServerAsync(ApiEndpoint api, CancellationToken cancellationToken)
        {
            var serverInfo = await MajEnv.Online.GetContext(api).Catalog.GetServerInfoAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var server = OnlineChartCache.Shared.ResolveServer(api, serverInfo);
            MajDebug.LogInfo(nameof(SongStorage), $"[Online]{api.Url.OriginalString} records its charts as server {server}");
            return server;
        }

        /// <summary>Gets where the next chart changes query of a server starts.</summary>
        /// <param name="syncPoint">The sync point of the server, or null when none is recorded.</param>
        /// <returns>
        /// <see cref="s_onlineChangesOverlap"/> before the recorded end of the last range; without one, the Unix epoch, which
        /// the server reports as an incomplete range ending at its current time, the sync point of the following full read.
        /// </returns>
        private static DateTime GetChangesQueryStart(OnlineChartSyncPoint? syncPoint)
        {
            var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            if (syncPoint is not { } point || point.ChangesTo - epoch <= s_onlineChangesOverlap)
            {
                return epoch;
            }
            return point.ChangesTo - s_onlineChangesOverlap;
        }

        /// <summary>Gets whether a failed request means the server cannot be reached at all, so reading the chart list would only wait again.</summary>
        /// <param name="response">The response of the last attempt.</param>
        /// <returns>True when the request got no status code and was not canceled; otherwise false.</returns>
        private static bool IsUnreachable(ApiResult<ChartChanges> response)
        {
            return response.StatusCode is null && response.Error?.Kind is ApiErrorKind.Transport or ApiErrorKind.Timeout;
        }

        /// <summary>Reads the changes of a chart changes query.</summary>
        /// <param name="api">The endpoint which answered the query.</param>
        /// <param name="response">The response of the last attempt.</param>
        /// <returns>The changes, or null when the query failed or the response has no range end, as from a server without the API.</returns>
        private static ChartChanges? ReadChanges(ApiEndpoint api, ApiResult<ChartChanges> response)
        {
            if (!response.TryGetValue(out var changes) || changes.To == default)
            {
                MajDebug.LogInfo(nameof(SongStorage), $"[Online]{api.Url.OriginalString} provides no chart changes, reading the whole list");
                return null;
            }
            return changes;
        }

        /// <summary>Applies a complete range of chart changes to the cached chart list of an endpoint's server.</summary>
        /// <param name="api">The endpoint which answered the query.</param>
        /// <param name="cacheDirectory">The directory holding the collection identity.</param>
        /// <param name="changes">The complete range of changes.</param>
        /// <param name="cancellationToken">Cancels the info request, cache update and list construction.</param>
        /// <returns>
        /// The updated collection, or null when unavailable chart info or a database error requires a full refresh.
        /// </returns>
        /// <exception cref="OperationCanceledException">The caller canceled the refresh.</exception>
        /// <exception cref="IOException">The collection identity could not be accessed.</exception>
        private static async Task<OnlineSongCollection?> ApplyOnlineChartChangesAsync(ApiEndpoint api, StorageDirectory cacheDirectory, ChartChanges changes, CancellationToken cancellationToken)
        {
            var chartIds = changes.Changes.Where(change => change.Kind != ChartChangeKind.Deleted)
                                          .Select(change => change.ChartId)
                                          .ToArray();
            var infos = new Dictionary<string, ChartInfo>(StringComparer.Ordinal);
            if (chartIds.Length > 0)
            {
                var infoList = await MajEnv.Online.GetContext(api).Catalog.GetInfosAsync(chartIds, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (infoList is null)
                {
                    MajDebug.LogWarning(nameof(SongStorage), $"[Online]Failed to fetch the changed charts from {api.Url.OriginalString}, reading the whole list");
                    return null;
                }
                AddInfos(infos, infoList);
            }
            var cache = OnlineChartCache.Shared;
            var update = await cache.ApplyChangesAsync(api, changes, infos, cancellationToken).ConfigureAwait(false);
            if (update is null)
            {
                return null;
            }
            cancellationToken.ThrowIfCancellationRequested();
            // Offline lists and stale snapshots (for example, after cancellation) cannot receive a delta.
            var previous = Collections.OfType<OnlineSongCollection>().FirstOrDefault(collection =>
                collection.Type == ChartStorageType.List && ReferenceEquals(collection.Source, api)
                && ReferenceEquals(collection.ListVersion, update.PreviousVersion));
            if (previous is not null)
            {
                return update.IsEmpty ? previous : MergeOnlineCharts(previous, cacheDirectory, update, cancellationToken);
            }
            try
            {
                var listed = await cache.LoadListedAsync(api, infos, cancellationToken).ConfigureAwait(false);
                // A skipped corrupt row invalidates the revision while the cache is being decoded.
                var version = ReferenceEquals(cache.GetListVersion(api), update.Version) ? update.Version : null;
                return CreateOnlineSongCollection(api, cacheDirectory, listed, cancellationToken, version);
            }
            catch (SQLiteException e)
            {
                MajDebug.LogWarning(nameof(SongStorage), $"Failed to read the updated chart list of {api.Name}: {e.Message}");
                return null;
            }
        }

        /// <summary>Prepends new songs and replaces or drops only the affected songs of the unfiltered list.</summary>
        /// <param name="previous">The published base list for this endpoint and revision.</param>
        /// <param name="cacheDirectory">The directory holding the collection identity.</param>
        /// <param name="update">The edits committed by the cache.</param>
        /// <param name="cancellationToken">Cancels constructing the replacement.</param>
        /// <returns>The updated collection, retaining unchanged song instances.</returns>
        /// <exception cref="OperationCanceledException">The caller canceled the refresh.</exception>
        /// <exception cref="IOException">The collection identity could not be accessed.</exception>
        private static OnlineSongCollection MergeOnlineCharts(OnlineSongCollection previous, StorageDirectory cacheDirectory,
            OnlineChartCache.ListUpdate update, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Only a matching, versioned base list can reach this method. Its index is independent of visible filters.
            var positions = previous.Positions!;
            var removed = new List<int>();
            var displaced = update.Replacements.Count == 0 ? Array.Empty<int>() : new int[update.Replacements.Count];
            var displacedCount = 0;
            foreach (var edit in update.Replacements)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var position = positions.IndexOf(edit.Key);
                // A song added and deleted in this range was never in the published list.
                if (position < 0)
                {
                    continue;
                }
                displaced[displacedCount++] = position;
                if (edit.Value is null)
                {
                    removed.Add(position);
                }
            }
            removed.Sort();
            var added = update.Added.Count;
            var songs = previous.CopyForMerge(added, removed, cancellationToken);
            var created = new List<ISongDetail>(added + update.Replacements.Count);
            try
            {
                for (var i = 0; i < added; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var chart = update.Added[i];
                    var song = new OnlineSongDetail(previous.Source, chart.Detail, chart.Record);
                    created.Add(song);
                    songs[i] = song;
                }
                if (added != 0 || removed.Count != 0)
                {
                    positions = positions.WithChanges(previous, songs, added, removed, cancellationToken);
                }
                foreach (var edit in update.Replacements)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (edit.Value is not { } chart)
                    {
                        continue;
                    }
                    var position = positions.IndexOf(edit.Key);
                    if (position >= 0)
                    {
                        var song = new OnlineSongDetail(previous.Source, chart.Detail, chart.Record);
                        created.Add(song);
                        songs[position] = song;
                    }
                }
                cancellationToken.ThrowIfCancellationRequested();
                return new OnlineSongCollection(previous.Source, cacheDirectory, previous.Name, songs, update.Version, cancellationToken, positions)
                {
                    PreviousListVersion = update.PreviousVersion,
                    ReplacedPositions = displaced.AsMemory(0, displacedCount)
                };
            }
            catch
            {
                DisposeUnpublishedCharts(created);
                throw;
            }
        }

        /// <summary>Indexes verified SDK responses by the persistent chart identifier.</summary>
        /// <param name="infos">The dictionary receiving the info.</param>
        /// <param name="infoList">The info returned by the info API.</param>
        private static void AddInfos(Dictionary<string, ChartInfo> infos, ChartInfo[] infoList)
        {
            foreach (var info in infoList)
            {
                infos[info.Metadata.Id.ToString("D")] = info;
            }
        }

        /// <summary>Fetches the file digests of an endpoint's charts and synchronizes them into the online chart cache.</summary>
        /// <param name="api">The endpoint which served the chart list.</param>
        /// <param name="chartList">The charts of the list.</param>
        /// <param name="chartIds">The original SDK identifiers for the batch request.</param>
        /// <param name="changesTo">
        /// The end of the chart changes range queried before the list was read, which becomes the server's sync point
        /// once the digests are synchronized; null when the server provides no changes.
        /// </param>
        /// <param name="cancellationToken">Cancels fetching the digests.</param>
        /// <returns>The record of every chart with an identity, keyed by chart identity.</returns>
        /// <remarks>
        /// When the endpoint cannot provide the digests, the charts keep the digests recorded for their current revision
        /// and download their other files from the chart endpoints, and the sync point is left unchanged, because files
        /// replaced before it would not be reported again.
        /// </remarks>
        /// <exception cref="OperationCanceledException">The caller canceled fetching.</exception>
        private static async Task<Dictionary<string, OnlineChartRecord>> SyncOnlineChartRecordsAsync(ApiEndpoint api, ReadOnlyMemory<MajnetSongDetail> chartList,
            Guid[] chartIds, DateTime? changesTo, CancellationToken cancellationToken)
        {
            var infoList = await MajEnv.Online.GetContext(api).Catalog.GetInfosAsync(chartIds, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var infos = default(Dictionary<string, ChartInfo>);
            if (infoList is null)
            {
                MajDebug.LogWarning(nameof(SongStorage), $"[Online]Failed to fetch chart file digests from {api.Url.OriginalString}, using the recorded digests");
            }
            else
            {
                infos = new Dictionary<string, ChartInfo>(StringComparer.Ordinal);
                AddInfos(infos, infoList);
            }
            return await OnlineChartCache.Shared.SyncAsync(api, chartList, infos, infos is null ? null : changesTo).ConfigureAwait(false);
        }

        /// <summary>Lists an endpoint's charts whose chart and track are stored, without losing the online collection identity.</summary>
        /// <param name="api">The endpoint which owns the charts.</param>
        /// <param name="cacheDirectory">The endpoint's cache directory, which holds the collection identity.</param>
        /// <param name="cancellationToken">Cancels loading the cached charts.</param>
        /// <returns>An online collection of the cached charts, which load their files from the object store.</returns>
        /// <exception cref="OperationCanceledException">Loading was canceled.</exception>
        /// <exception cref="IOException">The collection identity could not be accessed.</exception>
        /// <exception cref="SQLiteException">The online chart cache could not be read.</exception>
        private static async Task<SongCollection> GetCachedOnlineCollectionAsync(ApiEndpoint api, StorageDirectory cacheDirectory, CancellationToken cancellationToken)
        {
            var cached = await Task.Run(() => OnlineChartCache.Shared.LoadCached(api), cancellationToken).ConfigureAwait(false);
            var collection = CreateOnlineSongCollection(api, cacheDirectory, cached, cancellationToken);
            MajDebug.LogInfo(nameof(SongStorage), "Loaded cached online charts list:" + collection.Count);
            return collection;
        }

        /// <summary>Reports that an endpoint's chart list could not be fetched and lists its cached charts instead.</summary>
        /// <param name="api">The endpoint which owns the charts.</param>
        /// <param name="cacheDirectory">The endpoint's cache directory, which holds the collection identity.</param>
        /// <param name="progressReporter">Receives the failure status message.</param>
        /// <param name="cancellationToken">Cancels loading the cached charts.</param>
        /// <returns>An online collection of the cached charts, completed no sooner than three seconds later so the message can be read.</returns>
        /// <exception cref="OperationCanceledException">Loading was canceled.</exception>
        /// <exception cref="IOException">The collection identity could not be accessed.</exception>
        /// <exception cref="SQLiteException">The online chart cache could not be read.</exception>
        private static async Task<SongCollection> GetUnreachableOnlineCollectionAsync(ApiEndpoint api, StorageDirectory cacheDirectory, IProgress<string>? progressReporter, CancellationToken cancellationToken)
        {
            progressReporter?.Report(ZString.Format("MAJTEXT_FAILED_TO_FETCH_ONLINE_LIST_{0}".i18n(), api.Name));
            var fetchTask = GetCachedOnlineCollectionAsync(api, cacheDirectory, cancellationToken);
            await Task.WhenAll(Task.Delay(3000), fetchTask).ConfigureAwait(false);
            return fetchTask.Result;
        }

        /// <summary>Creates the online collection of an endpoint from chart metadata and records, disposing the created songs on failure.</summary>
        /// <param name="api">The endpoint which owns the charts.</param>
        /// <param name="cacheDirectory">The endpoint's cache directory, which holds the collection identity.</param>
        /// <param name="charts">The metadata and record of every chart, in list order.</param>
        /// <param name="cancellationToken">Cancels creating the songs.</param>
        /// <param name="version">The complete chart list revision, or null when these songs cannot be reused.</param>
        /// <returns>The online collection.</returns>
        /// <exception cref="OperationCanceledException">Creating the songs was canceled.</exception>
        /// <exception cref="IOException">The collection identity could not be accessed.</exception>
        private static OnlineSongCollection CreateOnlineSongCollection(ApiEndpoint api, StorageDirectory cacheDirectory, IReadOnlyList<(MajnetSongDetail Detail, OnlineChartRecord Record)> charts, CancellationToken cancellationToken, object? version = null)
        {
            var songs = new ISongDetail[charts.Count];
            try
            {
                for (var i = 0; i < songs.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    songs[i] = new OnlineSongDetail(api, charts[i].Detail, charts[i].Record);
                }
                return new OnlineSongCollection(api, cacheDirectory, api.Name, songs, version, cancellationToken);
            }
            catch
            {
                DisposeUnpublishedCharts(songs.Where(chart => chart is not null));
                throw;
            }
        }

        //import one dan file
        #region Course and playlist resolution
        /// <summary>Resolves a local course or playlist against the scanned base chart instances.</summary>
        /// <param name="allCharts">The base charts to search.</param>
        /// <param name="id">The identity derived from the playlist file contents.</param>
        /// <param name="danInfo">The requested chart hashes and course rules.</param>
        /// <returns>The resolved collection, or null when no charts match.</returns>
        private static Task<SongCollection?> GetLocalDanCollectionAsync(IEnumerable<ISongDetail> allCharts, Guid id, DanInfo danInfo)
        {
            return GetDanCollectionAsync(allCharts, id, danInfo, null);
        }
        /// <summary>Converts and resolves an online course or playlist against the scanned chart instances.</summary>
        /// <param name="allCharts">The base charts to search.</param>
        /// <param name="onlineDanInfo">The endpoint-provided playlist metadata.</param>
        /// <param name="source">The endpoint which owns the playlist.</param>
        /// <returns>The resolved online collection, or null when no charts match.</returns>
        private static Task<SongCollection?> GetOnlineDanCollectionAsync(IEnumerable<ISongDetail> allCharts, FavoriteCollection onlineDanInfo, ApiEndpoint source)
        {
            var danInfo = new DanInfo()
            {
                Name = onlineDanInfo.Name,
                Description = onlineDanInfo.Description,
                SongHashs = onlineDanInfo.SongHashes.ToArray(),
                IsPlayList = onlineDanInfo.IsPlayList,
                IsForceGameover = onlineDanInfo.IsForceGameover
            };
            var id = ObjectIdHelper.ToGuid(onlineDanInfo.Id);
            return GetDanCollectionAsync(allCharts, id, danInfo, source);
        }
        /// <summary>Resolves playlist hashes in their requested order, preferring online charts with matching identities.</summary>
        /// <param name="allCharts">The base charts to search.</param>
        /// <param name="id">The stable collection identity.</param>
        /// <param name="danInfo">The requested chart hashes and course rules.</param>
        /// <param name="source">The owning endpoint, or null for a local playlist.</param>
        /// <returns>The resolved collection, or null when no charts match.</returns>
        private static async Task<SongCollection?> GetDanCollectionAsync(IEnumerable<ISongDetail> allCharts, Guid id, DanInfo danInfo, ApiEndpoint? source)
        {
            return await Task.Run(() =>
            {
                var songHashs = danInfo.SongHashs.ToList();
                var targetCharts = allCharts.Where(x => songHashs.Any(y => y == x.Hash))
                                            .OrderByDescending(x => x.IsOnline)
                                            .GroupBy(x => x.Hash)
                                            .Select(group => group.First())
                                            .OrderBy(x => songHashs.IndexOf(x.Hash))
                                            .ToArray();
                if (targetCharts.Length == 0)
                {
                    MajDebug.LogError(nameof(SongStorage), "Failed to load dan, songs are empty or unable to find:" + danInfo.Name);
                    return default;
                }
                var collectionType = danInfo.IsPlayList ? ChartStorageType.PlayList : ChartStorageType.Dan;
                var course = danInfo.IsPlayList ? null : danInfo;
                if (source is not null)
                {
                    return new OnlineSongCollection(source, danInfo.Name, targetCharts)
                    {
                        Definition = danInfo,
                        Id = id,
                        Type = collectionType,
                        DanInfo = course
                    };
                }
                else
                {
                    return new SongCollection(danInfo.Name, targetCharts)
                    {
                        Id = id,
                        Type = collectionType,
                        DanInfo = course
                    };
                }
            });
        }
        #endregion
        /// <summary>
        /// Exports the committed favorites view and writes the identity markers of the saved list selection when the game
        /// saves its state, which is also when the selection itself is written to the runtime database.
        /// </summary>
        /// <param name="sender">The source of the save event.</param>
        /// <param name="args">The save event arguments.</param>
        private static void OnSave(object? sender, EventArgs? args)
        {
            if (!s_isInitialized)
            {
                return;
            }
            try
            {
                PersistSelectionIds();
            }
            catch (Exception e)
            {
                MajDebug.LogException(nameof(SongStorage), e);
            }
            try
            {
                var hashSet = s_myFavorites.ExportHashSet();
                var exportDirectory = MajEnv.ChartDirectory;
                var exportFile = exportDirectory.FindFile(MyFavoriteFileName)
                    ?? exportDirectory.CreateFile(MyFavoriteFileName, "application/json");
                exportFile.WriteAllText(
                                  Serializer.Json.Serialize(new DanInfo()
                                  {
                                      Name = "My Favorites",
                                      SongHashs = hashSet.ToArray(),
                                      IsPlayList = true
                                  }
                    ));
            }
            catch (Exception e)
            {
                MajDebug.LogException(e);
            }
        }
        /// <summary>Derives a repeatable collection identity from the complete playlist file contents.</summary>
        /// <param name="stream">The readable stream containing the playlist file.</param>
        /// <returns>A GUID containing the MD5 digest of the file contents.</returns>
        /// <exception cref="IOException">The stream could not be read.</exception>
        private static Guid GetGuidFromStream(Stream stream)
        {
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(stream);
            var idBytes = (stackalloc byte[16]);
            hash.AsSpan(0, 16).CopyTo(idBytes);
            var id = new Guid(idBytes);

            return id;
        }
        /// <summary>Adds a chart to the committed favorites view and schedules persistence of its hash.</summary>
        /// <param name="songDetail">The chart to mark as a favorite.</param>
        public static void AddToMyFavorites(ISongDetail songDetail)
        {
            s_myFavorites.Add(songDetail);
            var hash = songDetail.Hash;
            if (!string.IsNullOrEmpty(hash))
            {
                QueueFavoriteWrite(conn => conn.InsertOrReplace(new FavoriteHashDB { Hash = hash }));
            }
        }
        /// <summary>Checks whether a chart belongs to the committed favorites view.</summary>
        /// <param name="songDetail">The chart whose identity is checked.</param>
        /// <returns>True when a favorite chart has the same hash.</returns>
        public static bool IsInMyFavorites(ISongDetail songDetail)
        {
            return s_myFavorites.Any(o => o.Hash == songDetail.Hash);
        }
        /// <summary>Removes a chart from the committed favorites view and schedules removal of its stored hash.</summary>
        /// <param name="songDetail">The chart to remove from favorites.</param>
        public static void RemoveFromMyFavorites(ISongDetail songDetail)
        {
            s_myFavorites.Remove(songDetail);
            var hash = songDetail.Hash;
            if (!string.IsNullOrEmpty(hash))
            {
                QueueFavoriteWrite(conn => conn.Delete<FavoriteHashDB>(hash));
            }
        }
        /// <summary>Removes a chart identity from the committed favorites view and persistent storage.</summary>
        /// <param name="hashBase64Str">The chart identity to remove from favorites.</param>
        public static void RemoveFromMyFavorites(string hashBase64Str)
        {
            s_myFavorites.Remove(hashBase64Str);
            if (!string.IsNullOrEmpty(hashBase64Str))
            {
                QueueFavoriteWrite(conn => conn.Delete<FavoriteHashDB>(hashBase64Str));
            }
        }
        /// <summary>Queues a favorites database write after every write queued before it and logs its failure.</summary>
        /// <param name="write">The write, run inside a transaction on the thread pool.</param>
        /// <remarks>
        /// Does nothing before the favorites table is ready or after the runtime database has been closed for shutdown,
        /// because the in-memory favorites view stays authoritative for the rest of the session.
        /// </remarks>
        private static void QueueFavoriteWrite(Action<SQLiteConnection> write)
        {
            var database = s_favoritesDatabase;
            if (database is null || database.IsClosed)
            {
                return;
            }
            ObserveFavoriteWriteAsync(database.WriteAsync(write)).Forget();
        }
        /// <summary>Logs the failure of a queued favorites write instead of leaving it unobserved.</summary>
        /// <param name="write">The queued write.</param>
        /// <returns>A task that completes, without faulting, when the write has finished or failed.</returns>
        private static async UniTask ObserveFavoriteWriteAsync(Task write)
        {
            try
            {
                await write.ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // The database closed for shutdown between the check and the queueing; the write is dropped like any later one.
            }
            catch (Exception e)
            {
                MajDebug.LogException(nameof(SongStorage), e);
            }
        }
        /// <summary>Gets a task that completes when every favorites write queued so far has finished.</summary>
        /// <returns>The completion of the last queued write, or a completed task before the favorites table is ready; it never faults.</returns>
        internal static Task WaitForFavoriteWritesAsync()
        {
            return s_favoritesDatabase?.WaitForWritesAsync() ?? Task.CompletedTask;
        }
        /// <summary>Loads favorite hashes from the database and the optional portable JSON export.</summary>
        /// <returns>The loaded favorite hashes without changing the committed favorites view.</returns>
        /// <exception cref="IOException">Favorite import or backup storage could not be accessed.</exception>
        /// <exception cref="SQLiteException">The favorite database could not be opened or queried.</exception>
        private static async Task<HashSet<string>> LoadFavoriteHashesAsync()
        {
            // Prepare the favorites table (once)
            var database = s_favoritesDatabase;
            if (database is null)
            {
                database = MajDatabase.Runtime;
                var runtimeDirectory = MajEnv.RuntimeDirectory;
                // The runtime database is shared with the runtime configuration, so only the favorites table tells whether favorites were stored before.
                var hasFavoriteTable = database.Read(HasFavoriteTable);
                database.Write(static connection => connection.CreateTable<FavoriteHashDB>());
                if (!hasFavoriteTable)
                {
                    var legacyFile = runtimeDirectory.FindFile(MyFavoriteFileName);
                    if (legacyFile is not null)
                    {
                        await MigrateFavFromJsonAsync(database, runtimeDirectory, legacyFile).ConfigureAwait(false);
                    }
                }
                var legacyDatabaseFile = runtimeDirectory.FindFile(LegacyFavoriteDatabaseFileName);
                if (legacyDatabaseFile is not null)
                {
                    await MergeLegacyFavoriteDatabaseAsync(database, runtimeDirectory, legacyDatabaseFile).ConfigureAwait(false);
                }
                s_favoritesDatabase = database;
            }

            // Load export JSON (user-facing, stays as JSON for portability).
            DanInfo? exportedFavorites = null;
            var exportFile = MajEnv.ChartDirectory.FindFile(MyFavoriteFileName);
            if (exportFile is not null)
            {
                bool result;
                Exception? exception;
                using var exportStream = exportFile.OpenRead();
                (result, exportedFavorites, exception) = await Serializer.Json.TryDeserializeAsync<DanInfo>(exportStream);
                if (!result)
                {
                    var exportDirectory = MajEnv.ChartDirectory;
                    var backupName = $"{MyFavoriteFileName}.bak";
                    while (exportDirectory.FindFile(backupName) is not null)
                    {
                        backupName = $"{backupName}.bak";
                    }
                    exportFile.CopyTo(exportDirectory, backupName);
                    MajDebug.LogError(nameof(SongStorage), $"Failed to load favorites\nPath: {exportFile.Location}\nException: {exception}");
                }
            }

            // Load from SQLite
            var favoriteHashes = new HashSet<string>();
            var rows = await database.ReadAsync(static connection => connection.Table<FavoriteHashDB>().ToList());
            foreach (var row in rows)
            {
                if (!string.IsNullOrEmpty(row.Hash))
                {
                    favoriteHashes.Add(row.Hash);
                }
            }
            if (exportedFavorites is not null)
            {
                favoriteHashes.UnionWith(exportedFavorites.SongHashs);
            }
            return favoriteHashes;
        }
        /// <summary>Imports the legacy JSON favorites cache into SQLite and retains a backup.</summary>
        /// <param name="database">The runtime database whose favorites table is ready but not yet published.</param>
        /// <param name="storageDirectory">The original backend directory containing the legacy cache and backup.</param>
        /// <param name="storageFile">The existing legacy favorites file to import.</param>
        /// <returns>A task which completes after migration or logging a recoverable migration failure.</returns>
        private static async Task MigrateFavFromJsonAsync(MajDatabaseHandle database, StorageDirectory storageDirectory, StorageFile storageFile)
        {
            try
            {
                using var storageStream = storageFile.OpenRead();
                var (result, storageFav, exception) = await Serializer.Json.TryDeserializeAsync<HashSet<string>>(storageStream);
                if (result && storageFav is not null)
                {
                    await database.WriteAsync(conn =>
                    {
                        foreach (var hash in storageFav)
                        {
                            if (!string.IsNullOrEmpty(hash))
                            {
                                conn.Insert(new FavoriteHashDB { Hash = hash });
                            }
                        }
                    });
                }
                try
                {
                    var backupName = MyFavoriteFileName + ".bak";
                    storageDirectory.FindFile(backupName)?.Delete();
                    storageFile.Rename(backupName);
                    MajDebug.LogInfo(nameof(SongStorage), "Migrated favorites from legacy JSON to SQLite, old file backed up.");
                }
                catch (Exception ex)
                {
                    MajDebug.LogError(nameof(SongStorage), $"Failed to backup legacy favorite file: {ex.Message}");
                }
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(SongStorage), $"Failed to migrate favorites from JSON: {e.Message}");
            }
        }
        /// <summary>Checks whether a database already contains the favorites table.</summary>
        /// <param name="connection">The open database connection to query.</param>
        /// <returns>True when the favorites table exists; otherwise false.</returns>
        /// <exception cref="SQLiteException">The schema could not be queried.</exception>
        private static bool HasFavoriteTable(SQLiteConnection connection)
        {
            var tableCount = connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'FavoriteHashes'");
            return tableCount > 0;
        }
        /// <summary>Merges the favorites of the legacy favorites database into the runtime database and retains a backup.</summary>
        /// <param name="database">The runtime database whose favorites table is ready but not yet published.</param>
        /// <param name="storageDirectory">The runtime directory containing the legacy database and its backup.</param>
        /// <param name="storageFile">The existing legacy favorites database to merge.</param>
        /// <returns>A task which completes after merging or logging a recoverable merge failure.</returns>
        /// <remarks>
        /// Favorites already in the runtime database are kept, so a merge interrupted before the backup is taken can be
        /// repeated by the next startup without duplicates. The legacy file is read through a short-lived read-only
        /// connection, because it is not one of the databases <see cref="MajDatabase"/> keeps open.
        /// </remarks>
        private static async Task MergeLegacyFavoriteDatabaseAsync(MajDatabaseHandle database, StorageDirectory storageDirectory, StorageFile storageFile)
        {
            try
            {
                List<FavoriteHashDB> rows;
                using (var legacyDatabase = new SQLiteConnection(storageFile.Location, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex))
                {
                    // An empty legacy file was created but never received the table.
                    rows = HasFavoriteTable(legacyDatabase)
                        ? legacyDatabase.Table<FavoriteHashDB>().ToList()
                        : new List<FavoriteHashDB>();
                }

                await database.WriteAsync(conn =>
                {
                    foreach (var row in rows)
                    {
                        if (!string.IsNullOrEmpty(row.Hash))
                        {
                            conn.Execute("INSERT OR IGNORE INTO FavoriteHashes (Hash) VALUES (?)", row.Hash);
                        }
                    }
                }).ConfigureAwait(false);

                var backupName = LegacyFavoriteDatabaseFileName + ".bak";
                storageDirectory.FindFile(backupName)?.Delete();
                storageFile.Rename(backupName);
                MajDebug.LogInfo(nameof(SongStorage), $"Merged {rows.Count} favorites from the legacy favorites database into the runtime database, old file backed up.");
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(SongStorage), $"Failed to merge the legacy favorites database: {e.Message}");
            }
        }

        /// <summary>Represents a persistent favorite chart identity.</summary>
        [Table("FavoriteHashes")]
        private class FavoriteHashDB
        {
            /// <summary>Gets or sets the Base64 chart identity used as the database primary key.</summary>
            [PrimaryKey]
            public string Hash { get; set; } = string.Empty;
        }

        /// <summary>Records an endpoint's last successfully fetched recommendation feed.</summary>
        private readonly struct RecommendFeedState
        {
            /// <summary>Gets when the feed was served; the server accepts impressions for 30 minutes after that.</summary>
            public DateTime FetchedAt { get; init; }

            /// <summary>Gets the generation of the feed, which starts a new impression batch.</summary>
            public int Generation { get; init; }

            /// <summary>Gets the recommended charts in server order.</summary>
            public MajnetSongDetail[] Charts { get; init; }
        }
    }
}
