#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using MajdataPlay.Collections;
using MajdataPlay.IO.Storage;
using MajdataPlay.Net;
using MajdataNet.Client.Models;
using SongCollection = MajdataPlay.Collections.SongCollection;

namespace MajdataPlay.Tests.ChartStorageValidation
{
    /// <summary>Checks offline online-collection control flow without issuing any network requests.</summary>
    internal static partial class Program
    {
        /// <summary>Checks the list, incremental and cached paths using one prepared record for each response.</summary>
        /// <param name="rootPath">The owned fixture root for the endpoint directory.</param>
        /// <returns>A task completing after all three refresh paths have been checked.</returns>
        private static async Task TestOnlineCacheRecords(string rootPath)
        {
            var originalCachePath = MajEnv.CacheDirectory;
            var originalHandler = Online.ChartListHandler;
            var path = CreateFixtureDirectory(rootPath, "OnlineCacheRecords");
            var endpoint = new ApiEndpoint { Name = "Fixture endpoint" };
            var chartId = Guid.NewGuid();
            var metadata = new ChartFixture { Id = chartId.ToString("D"), Hash = "revision", Title = "Remote metadata" };
            var record = new OnlineChartRecord(metadata.Id);
            var cache = OnlineChartCache.Shared;
            var method = typeof(SongStorage).GetMethod("GetOnlineCollection", BindingFlags.NonPublic | BindingFlags.Static)!;

            async Task<SongCollection> LoadAsync()
            {
                var task = (Task<SongCollection?>)method.Invoke(null, new object?[] { endpoint, null, CancellationToken.None })!;
                return await task ?? throw new InvalidOperationException("Expected a collection for the fixture endpoint.");
            }

            try
            {
                cache.Endpoint = endpoint;
                cache.Records.Add(metadata.Id, record);
                var opaque = new OpaqueFileSystem(CreateFixtureDirectory(path, "Opaque"));
                foreach (var directory in new[] { FileSystem.Directory.Open(path), opaque.Root })
                {
                    MajEnv.CacheDirectory = directory;
                    Online.ChartListHandler = (source, token) =>
                    {
                        token.ThrowIfCancellationRequested();
                        Require(ReferenceEquals(source, endpoint), "The list must be fetched from the requested endpoint.");
                        return Task.FromResult<ChartFixture[]?>(new[] { metadata });
                    };
                    var collection = await LoadAsync();
                    var detail = (OnlineSongDetail)collection.Single();
                    Require(collection.IsOnline && ReferenceEquals(detail.Record, record) && ReferenceEquals(detail.ServerInfo, endpoint),
                        "The collection must retain the endpoint and its synchronized record.");
                    Require(ChartRequests.RequestedIds.SequenceEqual(new[] { chartId }), "Only the populated ID slice may be sent.");
                    var expected = directory.FindDirectory("Net")!.FindDirectory(endpoint.Name)!;
                    Require(ReferenceEquals(collection.Directory!.FileSystem, directory.FileSystem)
                        && collection.Directory.Location == expected.Location, "The endpoint collection must retain the supplied backend.");
                }

                var now = DateTime.UtcNow;
                cache.SyncPoint = new OnlineChartSyncPoint(now, now);
                var changedId = Guid.NewGuid();
                var updated = new ChartFixture { Id = changedId.ToString("D"), Hash = "updated" };
                var changed = new OnlineChartRecord(updated.Id);
                cache.Incremental = new[] { (updated, changed) };
                ChartRequests.Changes = new ChartChanges
                {
                    To = now,
                    IsComplete = true,
                    Changes = new[]
                    {
                        new ChartChange { ChartId = chartId, Kind = ChartChangeKind.Deleted },
                        new ChartChange { ChartId = changedId, Kind = ChartChangeKind.Added },
                        new ChartChange { ChartId = changedId, Kind = ChartChangeKind.Modified }
                    }
                };
                Online.ChartListHandler = (source, token) => throw new InvalidOperationException("Unexpected full refresh.");
                var refreshed = (OnlineSongDetail)(await LoadAsync()).Single();
                Require(ReferenceEquals(refreshed.Record, changed) && refreshed.Hash == updated.Hash,
                    "A complete recent changes page must publish the cache result.");
                Require(ChartRequests.RequestedIds.SequenceEqual(new[] { changedId }),
                    "Deleted and duplicate IDs must be excluded from the incremental metadata request.");

                ChartRequests.Changes = null;
                cache.Cached = new[] { (metadata, record) };
                Online.ChartListHandler = (source, token) => Task.FromResult<ChartFixture[]?>(null);
                var cached = (OnlineSongDetail)(await LoadAsync()).Single();
                Require(cached.IsOnline && ReferenceEquals(cached.Record, record) && cached.Hash == metadata.Hash,
                    "An unavailable list must load the endpoint's cached metadata and record.");
            }
            finally
            {
                cache.Endpoint = null;
                cache.Records.Clear();
                cache.Cached = Array.Empty<(ChartFixture, OnlineChartRecord)>();
                cache.Incremental = null;
                cache.SyncPoint = null;
                ChartRequests.Changes = null;
                Online.ChartListHandler = originalHandler;
                MajEnv.CacheDirectory = originalCachePath;
            }
            Console.WriteLine("PASS online cache: full list, incremental metadata, endpoint backend and offline records");
        }

        /// <summary>Checks retained filtered origins, derived-list rebinding and endpoint-specific replacement semantics.</summary>
        /// <param name="rootPath">The owned fixture root containing the already initialized library.</param>
        /// <returns>A task completing after local-only and fake endpoint refresh assertions.</returns>
        private static async Task TestRetainedOnlineOrigins(string rootPath)
        {
            var baseChartCount = SongStorage.TotalChartCount;
            var expectedChartCount = baseChartCount + 2;
            var originalEndpoints = MajEnv.ApiEndpoints;
            var endpoint = new ApiEndpoint { Name = "Successful endpoint" };
            var failingEndpoint = new ApiEndpoint { Name = "Failed endpoint" };
            var cache = MajEnv.CacheDirectory.CreateDirectory("RetainedEndpoint");
            var remoteVisible = new OnlineSongDetail(cache.CreateDirectory("Visible"), endpoint, new ChartFixture { Hash = "remote-visible", Title = "Visible remote" });
            var remoteHidden = new OnlineSongDetail(cache.CreateDirectory("Hidden"), endpoint, new ChartFixture { Hash = "remote-hidden", Title = "Hidden remote" });
            var retained = new OnlineSongCollection(endpoint, cache, "Retained endpoint", new ISongDetail[] { remoteVisible, remoteHidden });
            retained.SortAndFilter(new SongOrder { Keyword = "no-match", SortBy = SortType.ByTitle });
            Require(retained.IsEmpty && retained.GetOriginSnapshot().Length == 2, "The retained-online fixture must expose an empty filtered view with two original charts.");
            var oldLocal = SongStorage.Collections.Single(collection => collection.Name == "All").Single(song => song.Hash == "other");
            var playlistId = Guid.NewGuid();
            var courseId = Guid.NewGuid();
            var failedId = Guid.NewGuid();
            var oldPlaylist = new OnlineSongCollection(endpoint, "Remote playlist", new ISongDetail[] { oldLocal, remoteVisible })
            {
                Id = playlistId,
                Type = ChartStorageType.PlayList,
                Definition = new DanInfo { Name = "Remote playlist", SongHashs = new[] { "other", "remote-visible" }, IsPlayList = true }
            };
            oldPlaylist.SortAndFilter(new SongOrder { Keyword = "no-match" });
            var courseInfo = new DanInfo { Name = "Remote course", SongHashs = new[] { "other", "remote-hidden" }, Description = "Preserve course metadata" };
            var oldCourse = new OnlineSongCollection(endpoint, courseInfo.Name, new ISongDetail[] { oldLocal, remoteHidden })
            {
                Id = courseId,
                Type = ChartStorageType.Dan,
                DanInfo = courseInfo,
                Definition = courseInfo
            };
            var failedCourse = new OnlineSongCollection(failingEndpoint, "Failed endpoint course", new ISongDetail[] { remoteHidden })
            {
                Id = failedId,
                Type = ChartStorageType.Dan,
                DanInfo = new DanInfo { Name = "Failed endpoint course", SongHashs = new[] { "remote-hidden" } }
            };
            var injected = SongStorage.Collections.Concat(new SongCollection[] { retained, oldPlaylist, oldCourse, failedCourse }).ToArray();
            var collectionsProperty = typeof(SongStorage).GetProperty(nameof(SongStorage.Collections), BindingFlags.Public | BindingFlags.Static)!;
            collectionsProperty.SetValue(null, injected);
            MajEnv.SystemSettings.Network.Online.Enable = true;
            MajEnv.ApiEndpoints = new[] { endpoint, failingEndpoint };
            try
            {
                Online.SignedInEndpoints.Add(endpoint);
                Online.SignedInEndpoints.Add(failingEndpoint);
                SongDetail.Probe = new ParseProbe();
                await SongStorage.RefreshLocal();
                var all = SongStorage.Collections.Single(collection => collection.Name == "All");
                var newLocal = all.Single(song => song.Hash == "other");
                var reboundPlaylist = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == playlistId);
                var reboundCourse = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == courseId);
                var currentFailedCourse = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == failedId);
                Require(SongStorage.TotalChartCount == expectedChartCount && all.Count == expectedChartCount, "A retained base list's filter must not remove original charts from the aggregate or committed count, and derived duplicates must not inflate it.");
                Require(ReferenceEquals(SongStorage.Collections.Single(collection => collection.Name == retained.Name), retained) && retained.IsEmpty, "Local-only refresh must retain the base online collection instance and its active empty filter.");
                Require(all.Any(song => ReferenceEquals(song, remoteVisible)) && all.Any(song => ReferenceEquals(song, remoteHidden)) && !remoteVisible.IsDisposed && !remoteHidden.IsDisposed, "Origin-only remote charts must remain reachable and undisposed even when their online list is filtered to zero.");
                Require(!ReferenceEquals(oldLocal, newLocal) && ((SongDetail)oldLocal).IsDisposed, "Local-only refresh must replace obsolete local chart instances.");
                Require(!ReferenceEquals(oldPlaylist, reboundPlaylist) && reboundPlaylist.GetOriginSnapshot().SequenceEqual(new ISongDetail[] { newLocal, remoteVisible }), "A filtered virtual online playlist must be rebound from its unfiltered origin to the replacement local and retained online charts.");
                Require(!ReferenceEquals(oldCourse, reboundCourse) && reboundCourse.GetOriginSnapshot().SequenceEqual(new ISongDetail[] { newLocal, remoteHidden }) && ReferenceEquals(reboundCourse.DanInfo, courseInfo), "Online courses must retain identity and course metadata while rebinding songs to the committed base snapshot.");
                Require(reboundPlaylist.IsVirtual && reboundPlaylist.IsOnline && reboundCourse.Type == ChartStorageType.Dan, "Retained derived online collections must keep virtual playlist/course semantics.");
                Require(SongStorage.IsInMyFavorites(newLocal) == false, "Deleting a favorite chart from the prior fixture must not invent membership for an unrelated chart.");

                var localDirectory = ((SongDetail)newLocal).Directory!;
                var metadataFile = localDirectory.FindFile("maidata.txt")!;
                var savedMetadata = metadataFile.ReadAllText();
                metadataFile.Delete();
                SongDetail.Probe = new ParseProbe();
                await SongStorage.RefreshLocal();
                var partialPlaylist = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == playlistId);
                Require(partialPlaylist.GetOriginSnapshot().Select(song => song.Hash).SequenceEqual(new[] { "remote-visible" })
                    && partialPlaylist.Definition!.SongHashs.SequenceEqual(new[] { "other", "remote-visible" }) && partialPlaylist.DanInfo is null,
                    "Partial missing songs must not shrink the full online playlist definition or expose playlist DanInfo.");
                localDirectory.CreateFile("maidata.txt", "text/plain").WriteAllText(savedMetadata);
                await SongStorage.RefreshLocal();
                var restoredPlaylist = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == playlistId);
                Require(restoredPlaylist.GetOriginSnapshot().Select(song => song.Hash).SequenceEqual(new[] { "other", "remote-visible" }),
                    "Reimporting a previously missing local chart must restore all requested online playlist hashes.");

                localDirectory.FindFile("maidata.txt")!.Delete();
                var emptyBase = new OnlineSongCollection(endpoint, cache, retained.Name, Array.Empty<ISongDetail>()) { Id = retained.Id };
                collectionsProperty.SetValue(null, SongStorage.Collections.Select(collection => ReferenceEquals(collection, retained) ? emptyBase : collection).ToArray());
                await SongStorage.RefreshLocal();
                var emptyPlaylist = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == playlistId);
                var emptyCourse = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == courseId);
                Require(emptyPlaylist.IsEmpty && emptyPlaylist.Definition!.SongHashs.SequenceEqual(new[] { "other", "remote-visible" }) && emptyPlaylist.DanInfo is null,
                    "When all requested songs are missing, keep the empty virtual playlist and its original definition for later restoration.");
                Require(emptyCourse.IsEmpty && emptyCourse.Definition!.SongHashs.SequenceEqual(new[] { "other", "remote-hidden" }) && ReferenceEquals(emptyCourse.DanInfo, courseInfo),
                    "An all-missing online course must retain its full definition and public course metadata.");
                Require(remoteVisible.IsDisposed && remoteHidden.IsDisposed, "Removing the remote base origin permits the owning storage snapshot to release its obsolete remote instances.");

                localDirectory.CreateFile("maidata.txt", "text/plain").WriteAllText(savedMetadata);
                remoteVisible = new OnlineSongDetail(cache.CreateDirectory("Visible"), endpoint, new ChartFixture { Hash = "remote-visible", Title = "Visible remote restored" });
                remoteHidden = new OnlineSongDetail(cache.CreateDirectory("Hidden"), endpoint, new ChartFixture { Hash = "remote-hidden", Title = "Hidden remote restored" });
                retained = new OnlineSongCollection(endpoint, cache, retained.Name, new ISongDetail[] { remoteVisible, remoteHidden }) { Id = retained.Id };
                retained.SortAndFilter(new SongOrder { Keyword = "no-match" });
                collectionsProperty.SetValue(null, SongStorage.Collections.Select(collection => ReferenceEquals(collection, emptyBase) ? retained : collection).ToArray());
                await SongStorage.RefreshLocal();
                all = SongStorage.Collections.Single(collection => collection.Name == "All");
                newLocal = all.Single(song => song.Hash == "other");
                var fullyRestoredPlaylist = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == playlistId);
                var fullyRestoredCourse = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == courseId);
                currentFailedCourse = SongStorage.Collections.OfType<OnlineSongCollection>().Single(collection => collection.Id == failedId);
                Require(fullyRestoredPlaylist.GetOriginSnapshot().SequenceEqual(new ISongDetail[] { newLocal, remoteVisible })
                    && fullyRestoredCourse.GetOriginSnapshot().SequenceEqual(new ISongDetail[] { newLocal, remoteHidden }) && SongStorage.TotalChartCount == expectedChartCount,
                    "Restoring an all-missing definition must rebind playlist and course hashes to the new base chart instances without duplicate counts.");
                var responses = new FavoriteCollection[]
                {
                    new FavoriteCollection { Id = playlistId.ToString(), Name = "Remote playlist", SongHashes = new[] { "other", "remote-visible" }, IsPlayList = true },
                    new FavoriteCollection { Id = courseId.ToString(), Name = "Remote course", SongHashes = new[] { "other", "remote-hidden" }, IsPlayList = false }
                };
                Online.FavoritesHandler = (source, token) => ReferenceEquals(source, endpoint)
                    ? Task.FromResult<FavoriteCollection[]?>(responses)
                    : Task.FromException<FavoriteCollection[]?>(new IOException("Injected endpoint favorites failure."));
                for (var repetition = 0; repetition < 3; repetition++)
                {
                    Require(!await SongStorage.RefreshUserOnlineFavAsync(), "One failed endpoint must make the result unsuccessful without discarding its existing derived collections.");
                    var derived = SongStorage.Collections.OfType<OnlineSongCollection>().Where(collection => collection.Type is ChartStorageType.PlayList or ChartStorageType.Dan).ToArray();
                    Require(derived.Count(collection => ReferenceEquals(collection.Source, endpoint)) == 2 && derived.Count(collection => collection.Id == courseId) == 1, "Successful endpoint refreshes must replace playlists and courses rather than accumulate duplicate courses.");
                    Require(ReferenceEquals(derived.Single(collection => collection.Id == failedId), currentFailedCourse), "A failed endpoint must retain its exact previous course object.");
                    Require(SongStorage.TotalChartCount == expectedChartCount && derived.Where(collection => ReferenceEquals(collection.Source, endpoint)).SelectMany(collection => collection.GetOriginSnapshot()).All(song => all.Any(chart => ReferenceEquals(chart, song))), "Endpoint-derived replacements must use the committed base charts and never alter the base chart total.");
                }
                Online.FavoritesHandler = (source, token) => Task.FromResult<FavoriteCollection[]?>(ReferenceEquals(source, endpoint)
                    ? Array.Empty<FavoriteCollection>()
                    : new[] { new FavoriteCollection { Id = failedId.ToString(), Name = "Failed endpoint course", SongHashes = new[] { "remote-hidden" } } });
                Require(await SongStorage.RefreshUserOnlineFavAsync(), "All fake endpoint successes must produce a successful favorites refresh.");
                Require(!SongStorage.Collections.OfType<OnlineSongCollection>().Any(collection => ReferenceEquals(collection.Source, endpoint) && collection.Type is ChartStorageType.PlayList or ChartStorageType.Dan), "An empty successful endpoint response must remove only that endpoint's obsolete derived collections.");
                Require(ReferenceEquals(SongStorage.Collections.Single(collection => collection.Name == retained.Name), retained) && !remoteHidden.IsDisposed && SongStorage.TotalChartCount == expectedChartCount, "Endpoint refresh must not replace base online lists or dispose shared chart objects.");

                var beforeCancellation = SongStorage.Collections;
                var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var requestGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Online.FavoritesHandler = async (source, token) =>
                {
                    requestStarted.TrySetResult();
                    await requestGate.Task.WaitAsync(token).ConfigureAwait(false);
                    return responses;
                };
                using var cancellation = new CancellationTokenSource();
                var refresh = SongStorage.RefreshUserOnlineFavAsync(cancellationToken: cancellation.Token);
                await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                cancellation.Cancel();
                await ExpectExceptionAsync<OperationCanceledException>(() => refresh);
                Require(ReferenceEquals(SongStorage.Collections, beforeCancellation) && SongStorage.TotalChartCount == expectedChartCount && !remoteVisible.IsDisposed, "Canceled endpoint refresh must leave the entire committed collection array and shared chart instances unchanged.");
                Console.WriteLine("PASS storage online: filtered origins/counts, playlist/course rebinding and endpoint replace/fail/cancel");
            }
            finally
            {
                Online.FavoritesHandler = null;
                Online.SignedInEndpoints.Clear();
                MajEnv.ApiEndpoints = originalEndpoints;
                MajEnv.SystemSettings.Network.Online.Enable = false;
            }
        }
    }
}
