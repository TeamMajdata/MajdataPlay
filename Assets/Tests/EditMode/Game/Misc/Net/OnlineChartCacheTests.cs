using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using ChartChangeKind = MajdataNet.Client.Models.ChartChangeKind;
using ChartChanges = MajdataNet.Client.Models.ChartChanges;
using ChartChange = MajdataNet.Client.Models.ChartChange;
using ChartInfo = MajdataNet.Client.Models.ChartInfo;
using ChartResource = MajdataNet.Client.Models.ChartResource;
using ChartResources = MajdataNet.Client.Models.ChartResources;
using ServerInfo = MajdataNet.Client.Models.ServerInfo;
using SdkChart = MajdataNet.Client.Models.Chart;
using MajdataPlay.Tests;
using MajdataPlay.Tests.Game.Misc.Support;
using NUnit.Framework;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Net
{
    /// <summary>
    /// Covers <see cref="OnlineChartCache"/> against a runtime database in temporary storage: the table and its unique
    /// index, synchronizing digests with the info API, recording downloaded digests, listing cached charts offline and
    /// keeping the referenced objects when the object store is pruned.
    /// </summary>
    public class OnlineChartCacheTests
    {
        /// <summary>The temporary storage.</summary>
        private TemporaryDirectory _temporary = null!;

        /// <summary>The scope restoring the application directories and closing the databases opened by a test.</summary>
        private MajEnvScope _environment = null!;

        /// <summary>The endpoint serving the charts.</summary>
        private ApiEndpoint _endpoint = null!;

        /// <summary>The cache under test, bound to the temporary layout.</summary>
        private OnlineChartCache _cache = null!;

        /// <summary>Points the runtime database and the object store at an empty temporary layout.</summary>
        [SetUp]
        public void SetUp()
        {
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(MajEnv).TypeHandle);
            _temporary = new TemporaryDirectory();
            _environment = new MajEnvScope();
            _environment.UseTemporaryLayout(_temporary);
            _endpoint = new ApiEndpoint { Name = "Server", Url = new Uri("https://api.invalid/api/") };
            _cache = OnlineChartCache.Shared;
        }

        /// <summary>Closes the databases and restores the environment.</summary>
        [TearDown]
        public void TearDown()
        {
            _environment.Dispose();
            _temporary.Dispose();
        }

        /// <summary>Creates chart metadata.</summary>
        /// <param name="id">The chart identity.</param>
        /// <param name="hash">The chart hash.</param>
        /// <returns>The metadata.</returns>
        private static MajnetSongDetail Chart(string id, string hash = "hash")
        {
            return new MajnetSongDetail
            {
                Id = id,
                Title = "Title " + id,
                Artist = "Artist",
                Designer = "Designer",
                Description = string.Empty,
                Levels = new[] { "1", "2" },
                Uploader = "Uploader",
                Hash = hash,
                Timestamp = new DateTime(2024, 1, 2),
            };
        }

        /// <summary>Creates the info API's description of a file with the given content.</summary>
        /// <param name="content">The file content.</param>
        /// <returns>The file description.</returns>
        private static ChartResource Resource(string content)
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            using var sha256 = SHA256.Create();
            using var md5 = MD5.Create();
            return new ChartResource
            {
                Url = new Uri("https://cdn.invalid/" + content),
                Sha256 = ObjectStore.ToHex(sha256.ComputeHash(bytes)),
                Md5 = ObjectStore.ToHex(md5.ComputeHash(bytes)),
                Length = bytes.Length,
            };
        }

        /// <summary>Creates the info of a chart.</summary>
        /// <param name="id">The chart identity.</param>
        /// <param name="maidata">The chart file, or null.</param>
        /// <param name="track">The track, or null.</param>
        /// <returns>The info keyed by chart identity.</returns>
        private static Dictionary<string, ChartInfo> Info(string id, ChartResource? maidata, ChartResource? track)
        {
            return new Dictionary<string, ChartInfo>
            {
                [id] = new ChartInfo
                {
                    Metadata = new SdkChart { Id = Guid.TryParse(id, out var value) ? value : Guid.Empty, Hash = "hash" },
                    Resources = new ChartResources { Maidata = maidata, Track = track },
                },
            };
        }

        /// <summary>Stores an object with the given digest in the shared object store.</summary>
        /// <param name="sha256">The digest.</param>
        private static void StoreObject(string sha256)
        {
            ObjectStore.Shared.Directory.CreateDirectory(sha256.Substring(0, 2)).CreateFile(sha256).WriteAllText("object");
        }

        /// <summary>Reads one column of a chart's row after the queued writes have finished.</summary>
        /// <param name="column">The column name.</param>
        /// <param name="chartId">The chart identity.</param>
        /// <returns>The column value.</returns>
        private static async UniTask<string?> ReadColumnAsync(string column, string chartId)
        {
            var database = MajDatabase.Runtime;
            await database.WaitForWritesAsync();
            return database.Read(connection => connection.ExecuteScalar<string?>($"SELECT {column} FROM OnlineChartCache WHERE ChartId = ?", chartId));
        }

        /// <summary>Counts the rows of the table.</summary>
        /// <returns>The number of rows.</returns>
        private static int CountRows()
        {
            return MajDatabase.Runtime.Read(connection => connection.ExecuteScalar<int>("SELECT COUNT(*) FROM OnlineChartCache"));
        }

        /// <summary>Checks that level hashes survive cached reloads and are replaced when the server reports an edited chart.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SyncAsync_PersistsAndInvalidatesLevelHashes()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var chart = Chart("level-hashes");
                var firstHash = new string('a', 64);
                var secondHash = new string('b', 64);
                var infos = new Dictionary<string, ChartInfo>
                {
                    [chart.Id] = new ChartInfo
                    {
                        LevelHashes = new string?[] { null, null, null, null, firstHash, null, null },
                    },
                };
                var records = await _cache.SyncAsync(_endpoint, new[] { chart }, infos);
                var record = records[chart.Id];
                Assert.That(record.LevelHashes[4], Is.EqualTo(firstHash));
                Assert.That(_cache.GetOrCreateRecord(_endpoint, chart).LevelHashes[4], Is.EqualTo(firstHash));

                // An older endpoint omitting levelHashes must retain hashes already learned for the same file revision.
                await _cache.SyncAsync(_endpoint, new[] { chart }, null);
                Assert.That(_cache.GetOrCreateRecord(_endpoint, chart).LevelHashes[4], Is.EqualTo(firstHash));

                var hashes = new string?[] { null, null, null, null, secondHash, null, null };
                record.SetLevelHashes(hashes);
                hashes[4] = firstHash;
                await MajDatabase.Runtime.WaitForWritesAsync();
                Assert.That(record.LevelHashes[4], Is.EqualTo(secondHash));
                Assert.That(_cache.GetOrCreateRecord(_endpoint, chart).LevelHashes[4], Is.EqualTo(secondHash));

                var edited = Chart(chart.Id, "edited-file-hash");
                var updated = await _cache.SyncAsync(_endpoint, new[] { edited }, null);
                Assert.That(updated[chart.Id].LevelHashes.IsEmpty, Is.True);
                Assert.That(_cache.GetOrCreateRecord(_endpoint, edited).LevelHashes.IsEmpty, Is.True);

                // A parse finishing on an old record after a chart refresh cannot write old hashes into the new revision.
                record.SetLevelHashes(new string?[] { null, null, null, null, new string('c', 64), null, null });
                await MajDatabase.Runtime.WaitForWritesAsync();
                Assert.That(_cache.GetOrCreateRecord(_endpoint, edited).LevelHashes.IsEmpty, Is.True);
            });
        }

        /// <summary>
        /// Checks that the table is unique on the chart identity and the server, and that endpoints whose servers report
        /// no identifier are keyed by their URLs.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Table_IsUniqueOnChartIdAndServer()
        {
            return UniTask.ToCoroutine(async () =>
            {
                await _cache.InitializeAsync();
                var indexSql = MajDatabase.Runtime.Read(connection => connection.ExecuteScalar<string>(
                    "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'IX_OnlineChartCache_ChartId_Server'"));

                Assert.That(indexSql, Does.Contain("unique").IgnoreCase);
                Assert.That(indexSql, Does.Contain("\"ChartId\", \"Server\""));
                var listIndex = MajDatabase.Runtime.Read(connection => connection.ExecuteScalar<string>(
                    "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = 'IX_OnlineChartCache_Server_IsListed_ListOrder_Id'"));
                Assert.That(listIndex, Does.Contain("\"Server\", \"IsListed\", \"ListOrder\", \"Id\""));

                var other = new ApiEndpoint { Name = "Other", Url = new Uri("https://other.invalid/api/") };
                await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, null);
                await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, null);
                await _cache.SyncAsync(other, new[] { Chart("1") }, null);

                Assert.That(CountRows(), Is.EqualTo(2));
                Assert.That(_cache.ResolveServer(other, new ServerInfo { Id = " " }), Is.EqualTo("https://other.invalid/api/"));
            });
        }

        /// <summary>Checks that the addresses of one server, such as reverse proxies, share one row per chart.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ResolveServer_ProxiesOfOneServerShareRows()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var removedId = Guid.NewGuid().ToString();
                var proxy = new ApiEndpoint { Name = "Proxy", Url = new Uri("https://proxy.invalid/majdata/api/") };
                var serverInfo = new ServerInfo { Id = "majnet", Name = "MajdataNET" };

                Assert.That(_cache.ResolveServer(_endpoint, serverInfo), Is.EqualTo("majnet"));
                Assert.That(_cache.ResolveServer(proxy, serverInfo), Is.EqualTo("majnet"));
                var direct = (await _cache.SyncAsync(_endpoint, new[] { Chart("1"), Chart(removedId) }, Info("1", Resource("maidata"), null)))["1"];
                var proxied = (await _cache.SyncAsync(proxy, new[] { Chart("1"), Chart(removedId) }, Info("1", Resource("maidata"), null)))["1"];

                Assert.That(CountRows(), Is.EqualTo(2));
                Assert.That(direct.Server, Is.EqualTo("majnet"));
                Assert.That(proxied.Server, Is.EqualTo("majnet"));
                Assert.That(proxied.TryGetDigest(OnlineChartResourceKind.Maidata, out _), Is.True);
                Assert.That(MajDatabase.Runtime.Read(connection => connection.ExecuteScalar<int>("SELECT COUNT(*) FROM OnlineServers WHERE Server = 'majnet'")), Is.EqualTo(2));

                var version = _cache.GetListVersion(_endpoint);
                var changes = Changes(DateTime.UtcNow, (ChartChangeKind.Deleted, removedId));
                var update = await _cache.ApplyChangesAsync(proxy, changes, new Dictionary<string, ChartInfo>());
                Assert.That(update!.PreviousVersion, Is.SameAs(version));
                Assert.That(_cache.GetListVersion(_endpoint), Is.SameAs(update.Version).And.Not.SameAs(version));
            });
        }

        /// <summary>
        /// Checks that rows recorded under an endpoint's URL move to the server's identifier once the server reports one,
        /// keeping the server's row of a chart both have.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ResolveServer_MovesUrlRowsToServerIdentifier()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var proxy = new ApiEndpoint { Name = "Proxy", Url = new Uri("https://proxy.invalid/majdata/api/") };
                var serverInfo = new ServerInfo { Id = "majnet" };
                var kept = Resource("kept track");
                await _cache.SyncAsync(_endpoint, new[] { Chart("1"), Chart("2") }, null);
                _cache.ResolveServer(proxy, serverInfo);
                await _cache.SyncAsync(proxy, new[] { Chart("2") }, Info("2", null, kept));

                _cache.ResolveServer(_endpoint, serverInfo);

                Assert.That(CountRows(), Is.EqualTo(2));
                Assert.That(MajDatabase.Runtime.Read(connection => connection.ExecuteScalar<int>("SELECT COUNT(*) FROM OnlineChartCache WHERE Server = 'majnet'")), Is.EqualTo(2));
                Assert.That(await ReadColumnAsync("TrackSha256", "2"), Is.EqualTo(kept.Sha256));
            });
        }

        /// <summary>
        /// Checks that the server of an endpoint is remembered across sessions and kept when its identity cannot be
        /// fetched, so cached charts are listed offline through any address that reached the server before.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetServerKey_RemembersServerAcrossSessions()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var proxy = new ApiEndpoint { Name = "Proxy", Url = new Uri("https://proxy.invalid/majdata/api/") };
                var unknown = new ApiEndpoint { Name = "Unknown", Url = new Uri("https://unknown.invalid/api/") };
                var infos = Info("1", Resource("maidata"), Resource("track"));
                _cache.ResolveServer(_endpoint, new ServerInfo { Id = "majnet" });
                _cache.ResolveServer(proxy, new ServerInfo { Id = "majnet" });
                await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, infos);
                StoreObject(infos["1"].Resources!.Maidata!.Sha256);
                StoreObject(infos["1"].Resources!.Track!.Sha256);

                var nextSession = new OnlineChartCache(ObjectStore.Shared, true);

                Assert.That(nextSession.GetServerKey(proxy), Is.EqualTo("majnet"));
                Assert.That(nextSession.ResolveServer(proxy, null), Is.EqualTo("majnet"));
                Assert.That(nextSession.GetServerKey(unknown), Is.EqualTo("https://unknown.invalid/api/"));
                Assert.That(nextSession.LoadCached(proxy).Select(chart => chart.Detail.Id), Is.EqualTo(new[] { "1" }));
            });
        }

        /// <summary>
        /// Checks that the sync point of a full sync is kept per server across sessions, follows the URL rows to the
        /// server's identifier, yields to the sync point the server already has, and is kept by a sync without a range.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SyncAsync_KeepsSyncPointPerServer()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var proxy = new ApiEndpoint { Name = "Proxy", Url = new Uri("https://proxy.invalid/majdata/api/") };
                var other = new ApiEndpoint { Name = "Other", Url = new Uri("https://other.invalid/api/") };
                var serverInfo = new ServerInfo { Id = "majnet" };
                var first = new DateTime(2026, 11, 1, 8, 0, 0, 123, DateTimeKind.Utc);
                var second = new DateTime(2026, 11, 2, 8, 0, 0, 456, DateTimeKind.Utc);
                Assert.That(_cache.GetSyncPoint(_endpoint), Is.Null);

                var beforeSync = DateTime.UtcNow;
                await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, null, first.ToLocalTime());
                var point = _cache.GetSyncPoint(_endpoint)!.Value;
                Assert.That(point.ChangesTo, Is.EqualTo(first));
                Assert.That(point.FullSyncAt, Is.InRange(beforeSync, DateTime.UtcNow));
                _cache.ResolveServer(_endpoint, serverInfo);

                var nextSession = new OnlineChartCache(ObjectStore.Shared, true);
                Assert.That(nextSession.GetSyncPoint(proxy), Is.Null);
                nextSession.ResolveServer(proxy, serverInfo);
                var restored = nextSession.GetSyncPoint(proxy)!.Value.ChangesTo;
                Assert.That(restored, Is.EqualTo(first));
                Assert.That(restored.Kind, Is.EqualTo(DateTimeKind.Utc));

                await nextSession.SyncAsync(proxy, new[] { Chart("1") }, null, second);
                await _cache.SyncAsync(other, new[] { Chart("1") }, null, first);
                nextSession.ResolveServer(other, serverInfo);

                Assert.That(nextSession.GetSyncPoint(_endpoint)!.Value.ChangesTo, Is.EqualTo(second));
                Assert.That(nextSession.GetSyncPoint(other)!.Value.ChangesTo, Is.EqualTo(second));
                Assert.That(MajDatabase.Runtime.Read(connection => connection.QueryScalars<string>("SELECT Server FROM OnlineChartChangeQueries").ToArray()), Is.EqualTo(new[] { "majnet" }));

                await nextSession.SyncAsync(proxy, new[] { Chart("1") }, null);
                Assert.That(nextSession.GetSyncPoint(proxy)!.Value.ChangesTo, Is.EqualTo(second));
            });
        }

        /// <summary>Checks that a cache which is not persistent records no sync point and applies no changes.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SyncPoint_IgnoredWhenNotPersistent()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var transient = new OnlineChartCache(
                    new ObjectStore(_temporary.Directory.CreateDirectory("TransientObjects"), _temporary.Directory.CreateDirectory("TransientPartials")),
                    false);

                await transient.SyncAsync(_endpoint, new[] { Chart("1") }, null, DateTime.UtcNow);

                Assert.That(transient.GetSyncPoint(_endpoint), Is.Null);
                Assert.That(_cache.GetSyncPoint(_endpoint), Is.Null);
                Assert.That(await transient.ApplyChangesAsync(_endpoint, Changes(DateTime.UtcNow), new Dictionary<string, ChartInfo>()), Is.Null);
            });
        }

        /// <summary>Creates a complete range of chart changes.</summary>
        /// <param name="to">The end of the range.</param>
        /// <param name="changes">The kind and chart identity of every change, in order.</param>
        /// <returns>The changes.</returns>
        private static ChartChanges Changes(DateTime to, params (ChartChangeKind Kind, string ChartId)[] changes)
        {
            return new ChartChanges
            {
                To = to,
                IsComplete = true,
                Changes = changes.Select(change => new ChartChange { ChartId = Guid.Parse(change.ChartId), Kind = change.Kind, ChangedAt = to }).ToArray(),
            };
        }

        /// <summary>Lists the listed charts of a server key in list order, as the table records them.</summary>
        /// <param name="server">The server key.</param>
        /// <returns>The chart identities.</returns>
        private static string[] ListedChartIds(string server)
        {
            return MajDatabase.Runtime.Read(connection => connection.QueryScalars<string>(
                "SELECT ChartId FROM OnlineChartCache WHERE Server = ? AND IsListed = 1 ORDER BY ListOrder, Id", server).ToArray());
        }

        /// <summary>
        /// Checks that a full sync lists the charts in list order and removes the row of a chart that left the list, which
        /// the server deleted.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SyncAsync_RecordsListOrderAndRemovesChartsThatLeftTheList()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var server = OnlineChartCache.GetEndpointKey(_endpoint);
                await _cache.SyncAsync(_endpoint, new[] { Chart("1"), Chart("2"), Chart("3") }, null);
                Assert.That(ListedChartIds(server), Is.EqualTo(new[] { "1", "2", "3" }));

                await _cache.SyncAsync(_endpoint, new[] { Chart("3"), Chart("1") }, null);

                Assert.That(ListedChartIds(server), Is.EqualTo(new[] { "3", "1" }));
                Assert.That(CountRows(), Is.EqualTo(2));
                Assert.That(CountOnlineChartRows("2"), Is.Zero);
            });
        }

        /// <summary>Checks that empty ranges advance the cursor without reading or rewriting any chart rows.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ApplyChangesAsync_EmptyRangeOnlyWritesCursor()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var start = DateTime.UtcNow;
                await _cache.SyncAsync(_endpoint, new[] { Chart("kept") }, null, start);
                var version = _cache.GetListVersion(_endpoint);
                Assert.That(version, Is.Not.Null);
                var queries = new List<string>();
                MajDatabase.Runtime.Write(connection =>
                {
                    connection.Tracer = queries.Add;
                    connection.Trace = true;
                });
                var updated = await _cache.ApplyChangesAsync(_endpoint, Changes(start.AddMinutes(1)), new Dictionary<string, ChartInfo>());
                MajDatabase.Runtime.Write(connection => connection.Trace = false);

                Assert.That(updated!.IsEmpty, Is.True);
                Assert.That(queries.Any(sql => sql.Contains("OnlineChartChangeQueries")), Is.True);
                Assert.That(queries.Any(sql => sql.Contains("OnlineChartCache")), Is.False);
                Assert.That(_cache.GetListVersion(_endpoint), Is.SameAs(version));
                Assert.That(_cache.GetSyncPoint(_endpoint)!.Value.ChangesTo, Is.EqualTo(start.AddMinutes(1)));
            });
        }

        /// <summary>Checks the edits returned when a chart is removed and added again in one range.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ApplyChangesAsync_ReturnsOnlyFinalRowsInListOrder()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var returningId = Guid.NewGuid().ToString();
                var newId = Guid.NewGuid().ToString();
                var removedId = Guid.NewGuid().ToString();
                var start = DateTime.UtcNow;
                await _cache.SyncAsync(_endpoint, new[] { Chart("kept"), Chart(returningId) }, null, start);
                var changes = Changes(start.AddMinutes(1),
                    (ChartChangeKind.Added, removedId),
                    (ChartChangeKind.Deleted, returningId),
                    (ChartChangeKind.Added, returningId),
                    (ChartChangeKind.Added, newId),
                    (ChartChangeKind.Modified, returningId),
                    (ChartChangeKind.Deleted, removedId));
                var infos = new[] { removedId, returningId, newId }.ToDictionary(id => id, id => new ChartInfo { Metadata = new SdkChart { Id = Guid.Parse(id) } });
                var update = await _cache.ApplyChangesAsync(_endpoint, changes, infos);

                Assert.That(update!.Added.Select(chart => chart.Detail.Id), Is.EqualTo(new[] { newId, returningId }));
                Assert.That(update.Replacements[returningId], Is.Null);
                Assert.That(ListedChartIds(OnlineChartCache.GetEndpointKey(_endpoint)), Is.EqualTo(new[] { newId, returningId, "kept" }));
            });
        }

        /// <summary>Checks ordering, record identity, download URLs and level hashes across uneven worker ranges.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoadListedAsync_LargeListKeepsOrderAndSkipsInvalidRows()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var charts = Enumerable.Range(0, 1025).Select(i => Chart($"id-{i}", $"hash-{i}")).ToArray();
                charts[1].Description = new string('音', 4096) + "\n\"end\"";
                charts[513].Description = new string('曲', 2048);
                var track = Resource("track");
                var infos = charts.ToDictionary(chart => chart.Id, chart => new ChartInfo
                {
                    LevelHashes = new string?[] { null, track.Sha256 },
                    Resources = new ChartResources { Track = track }
                });
                await _cache.SyncAsync(_endpoint, charts, infos);
                var version = _cache.GetListVersion(_endpoint);

                var complete = await _cache.LoadListedAsync(_endpoint, infos);

                Assert.That(complete.Select(pair => pair.Detail.Id), Is.EqualTo(charts.Select(chart => chart.Id)));
                Assert.That(complete.Select(pair => pair.Detail.Description), Is.EqualTo(charts.Select(chart => chart.Description)));
                Assert.That(complete.All(pair => pair.Record.ChartId == pair.Detail.Id && pair.Record.ChartHash == pair.Detail.Hash), Is.True);
                Assert.That(complete.All(pair => pair.Record.LevelHashes[1] == track.Sha256 && pair.Record.GetUrl(OnlineChartResourceKind.Track) == track.Url), Is.True);
                Assert.That(_cache.GetListVersion(_endpoint), Is.SameAs(version));

                MajDatabase.Runtime.Write(connection =>
                {
                    connection.Execute("UPDATE OnlineChartCache SET Detail = '{' WHERE ListOrder IN (0, 255, 512, 1024)");
                    connection.Execute("UPDATE OnlineChartCache SET Detail = '{}' WHERE ListOrder IN (256, 511, 768)");
                    connection.Execute("UPDATE OnlineChartCache SET Detail = Detail || '{}' WHERE ListOrder = 1023");
                    connection.Execute("UPDATE OnlineChartCache SET LevelHashes = 'invalid' WHERE ListOrder = 1");
                });

                var partial = await _cache.LoadListedAsync(_endpoint, infos);

                var invalid = new HashSet<int> { 0, 255, 256, 511, 512, 768, 1023, 1024 };
                Assert.That(partial.Select(pair => pair.Detail.Id), Is.EqualTo(charts.Where((_, index) => !invalid.Contains(index)).Select(chart => chart.Id)));
                Assert.That(partial[0].Record.LevelHashes.IsEmpty, Is.True);
                Assert.That(partial[1].Record.LevelHashes[1], Is.EqualTo(track.Sha256));
                Assert.That(_cache.GetListVersion(_endpoint), Is.Null);
            });
        }

        /// <summary>Requests cancellation as soon as a worker looks up the first decoded chart's file info.</summary>
        private sealed class CancelingInfos : Dictionary<string, ChartInfo>, IReadOnlyDictionary<string, ChartInfo>
        {
            /// <summary>Stores the token source shared with the list read.</summary>
            private readonly CancellationTokenSource _source;

            /// <summary>Creates an empty info map which cancels a read already in progress.</summary>
            /// <param name="source">The source to cancel during lookup.</param>
            public CancelingInfos(CancellationTokenSource source)
            {
                _source = source;
            }

            /// <summary>Signals cancellation during the first lookup, independently of worker scheduling.</summary>
            /// <param name="key">The decoded chart identity.</param>
            /// <param name="value">The info of the chart, if present.</param>
            /// <returns>False because this info map is empty.</returns>
            bool IReadOnlyDictionary<string, ChartInfo>.TryGetValue(string key, out ChartInfo value)
            {
                _source.Cancel();
                return TryGetValue(key, out value);
            }
        }

        /// <summary>Checks that canceling during deserialization propagates cancellation and leaves the list readable.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoadListedAsync_CanceledDuringDecodeDoesNotReturnPartialList()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var charts = Enumerable.Range(0, 513).Select(i => Chart(i.ToString())).ToArray();
                await _cache.SyncAsync(_endpoint, charts, null);
                var version = _cache.GetListVersion(_endpoint);
                using var source = new CancellationTokenSource();
                try
                {
                    await _cache.LoadListedAsync(_endpoint, new CancelingInfos(source), source.Token);
                    Assert.Fail("A canceled decode must not return a partial list.");
                }
                catch (OperationCanceledException e)
                {
                    Assert.That(e.CancellationToken, Is.EqualTo(source.Token));
                }

                var restored = await _cache.LoadListedAsync(_endpoint, new Dictionary<string, ChartInfo>());
                Assert.That(restored.Select(pair => pair.Detail.Id), Is.EqualTo(charts.Select(chart => chart.Id)));
                Assert.That(_cache.GetListVersion(_endpoint), Is.SameAs(version));
            });
        }

        /// <summary>Checks that a list with unreadable metadata is never used as the basis for a later repair.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoadListedAsync_InvalidMetadataInvalidatesReuse()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var damagedId = Guid.NewGuid().ToString();
                var start = DateTime.UtcNow;
                await _cache.SyncAsync(_endpoint, new[] { Chart("kept"), Chart(damagedId) }, null, start);
                var version = _cache.GetListVersion(_endpoint);
                MajDatabase.Runtime.Write(connection => connection.Execute("UPDATE OnlineChartCache SET Detail = '{' WHERE ChartId = ?", damagedId));
                var infos = Info(damagedId, null, null);

                var partial = await _cache.LoadListedAsync(_endpoint, new Dictionary<string, ChartInfo>());
                var update = await _cache.ApplyChangesAsync(_endpoint, Changes(start.AddMinutes(1), (ChartChangeKind.Modified, damagedId)), infos);
                var repaired = await _cache.LoadListedAsync(_endpoint, infos);

                Assert.That(partial.Single().Detail.Id, Is.EqualTo("kept"));
                Assert.That(update!.PreviousVersion, Is.Not.SameAs(version));
                Assert.That(repaired.Select(chart => chart.Detail.Id), Is.EqualTo(new[] { "kept", damagedId }));
            });
        }

        /// <summary>Checks batching, promotion of an unlisted chart and isolation of another server's records.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ApplyChangesAsync_BatchesLookupsAndPromotesUnlistedRows()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var promotedId = Guid.NewGuid().ToString();
                var other = new ApiEndpoint { Name = "Other", Url = new Uri("https://other.invalid/api/") };
                var charts = Enumerable.Range(0, 1001).Select(i => Chart(Guid.NewGuid().ToString())).ToArray();
                await _cache.SyncAsync(_endpoint, charts, null, DateTime.UtcNow);
                await _cache.SyncAsync(other, new[] { Chart(charts[0].Id) }, null);
                _cache.GetOrCreateRecord(_endpoint, Chart("unlisted"));
                _cache.GetOrCreateRecord(_endpoint, Chart(promotedId));
                var changes = charts.Take(1000).Select(chart => (ChartChangeKind.Deleted, chart.Id))
                    .Append((ChartChangeKind.Added, promotedId))
                    .Append((ChartChangeKind.Modified, charts[1000].Id))
                    .ToArray();
                var infos = Info(promotedId, null, null);
                infos[charts[1000].Id] = new ChartInfo { Metadata = new SdkChart { Id = Guid.Parse(charts[1000].Id), Hash = "revision" } };

                var records = await _cache.ApplyChangesAsync(_endpoint, Changes(DateTime.UtcNow, changes), infos);
                var listed = await _cache.LoadListedAsync(_endpoint, infos);

                Assert.That(records!.Added.Single().Detail.Id, Is.EqualTo(promotedId));
                Assert.That(records.Replacements[charts[1000].Id]!.Value.Record.ChartHash, Is.EqualTo("revision"));
                Assert.That(listed.Select(chart => chart.Detail.Id), Is.EqualTo(new[] { promotedId, charts[1000].Id }));
                Assert.That(listed[1].Record.ChartHash, Is.EqualTo("revision"));
                Assert.That(CountOnlineChartRows("unlisted"), Is.EqualTo(1));
                Assert.That(ListedChartIds(OnlineChartCache.GetEndpointKey(other)), Is.EqualTo(new[] { charts[0].Id }));
            });
        }

        /// <summary>Checks that a cancellation during an update rolls back both chart writes and the query cursor.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ApplyChangesAsync_CanceledDuringWriteRollsBackRange()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var firstId = Guid.NewGuid().ToString();
                var secondId = Guid.NewGuid().ToString();
                var start = DateTime.UtcNow;
                await _cache.SyncAsync(_endpoint, new[] { Chart(firstId), Chart(secondId) }, null, start);
                using var cancellation = new CancellationTokenSource();
                MajDatabase.Runtime.Write(connection =>
                {
                    connection.Trace = true;
                    connection.Tracer = sql =>
                    {
                        if (sql.Contains("delete", StringComparison.OrdinalIgnoreCase) && sql.Contains("OnlineChartCache"))
                        {
                            cancellation.Cancel();
                        }
                    };
                });
                var changes = Changes(start.AddMinutes(1), (ChartChangeKind.Deleted, firstId), (ChartChangeKind.Deleted, secondId));
                try
                {
                    await _cache.ApplyChangesAsync(_endpoint, changes, new Dictionary<string, ChartInfo>(), cancellation.Token);
                    Assert.Fail("A canceled write must not publish its cursor.");
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    // The first delete reached SQLite before the next cancellation check.
                }
                finally
                {
                    MajDatabase.Runtime.Write(connection => connection.Trace = false);
                }
                Assert.That(ListedChartIds(OnlineChartCache.GetEndpointKey(_endpoint)), Is.EqualTo(new[] { firstId, secondId }));
                Assert.That(_cache.GetSyncPoint(_endpoint)!.Value.ChangesTo, Is.EqualTo(start));
            });
        }

        /// <summary>
        /// Checks that applying changes puts added charts first, updates modified charts from their info, removes the rows
        /// of deleted charts and of charts the info no longer knows, records the end of the range and keeps the time of the
        /// full sync.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ApplyChangesAsync_UpdatesListedCharts()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var firstId = Guid.NewGuid().ToString();
                var modifiedId = Guid.NewGuid().ToString();
                var deletedId = Guid.NewGuid().ToString();
                var missingId = Guid.NewGuid().ToString();
                var addedA = Guid.NewGuid().ToString();
                var addedB = Guid.NewGuid().ToString();
                var unknownId = Guid.NewGuid().ToString();
                var server = OnlineChartCache.GetEndpointKey(_endpoint);
                var fullSyncTo = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
                var changesTo = new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc);
                await _cache.SyncAsync(_endpoint, new[] { Chart(firstId), Chart(modifiedId), Chart(deletedId), Chart(missingId) }, null, fullSyncTo);
                var fullSyncAt = _cache.GetSyncPoint(_endpoint)!.Value.FullSyncAt;
                var track = Resource("new track");
                var infos = Info(modifiedId, Resource("maidata"), track);
                infos[modifiedId].Metadata!.PublicTags = new[] { "爆发" };
                foreach (var added in Info(addedA, Resource("a maidata"), Resource("a track")).Concat(Info(addedB, null, null)))
                {
                    infos.Add(added.Key, added.Value);
                }
                var changes = Changes(
                    changesTo,
                    (ChartChangeKind.Added, addedA),
                    (ChartChangeKind.Modified, modifiedId),
                    (ChartChangeKind.Deleted, deletedId),
                    (ChartChangeKind.Modified, missingId),
                    (ChartChangeKind.Added, addedB),
                    (ChartChangeKind.Deleted, unknownId));

                var changed = await _cache.ApplyChangesAsync(_endpoint, changes, infos);
                var listed = await _cache.LoadListedAsync(_endpoint, infos);

                Assert.That(changed!.Added.Select(chart => chart.Detail.Id), Is.EqualTo(new[] { addedB, addedA }));
                Assert.That(changed.Replacements.Keys, Is.EquivalentTo(new[] { modifiedId, deletedId, missingId }));
                Assert.That(changed.Replacements[modifiedId]!.Value.Record.GetUrl(OnlineChartResourceKind.Track), Is.EqualTo(track.Url));
                Assert.That(listed.Select(chart => chart.Detail.Id), Is.EqualTo(new[] { addedB, addedA, firstId, modifiedId }));
                Assert.That(ListedChartIds(server), Is.EqualTo(new[] { addedB, addedA, firstId, modifiedId }));
                Assert.That(CountOnlineChartRows(deletedId), Is.Zero);
                // The info API no longer knows chart 4, which the server deleted after the range, so its row is gone too.
                Assert.That(CountOnlineChartRows(missingId), Is.Zero);
                var modified = listed.Single(chart => chart.Detail.Id == modifiedId);
                Assert.That(modified.Detail.PublicTags, Is.EqualTo(new[] { "爆发" }));
                Assert.That(modified.Record.TryGetDigest(OnlineChartResourceKind.Track, out var digest), Is.True);
                Assert.That(digest.Sha256, Is.EqualTo(track.Sha256));
                Assert.That(modified.Record.GetUrl(OnlineChartResourceKind.Track), Is.EqualTo(track.Url));
                var point = _cache.GetSyncPoint(_endpoint)!.Value;
                Assert.That(point.ChangesTo, Is.EqualTo(changesTo));
                Assert.That(point.FullSyncAt, Is.EqualTo(fullSyncAt));

                // A range overlapping the last one reports the same changes again, which leaves the list as it is.
                Assert.That(await _cache.ApplyChangesAsync(_endpoint, changes, infos), Is.Not.Null);
                var again = await _cache.LoadListedAsync(_endpoint, infos);
                Assert.That(again.Select(chart => chart.Detail.Id), Is.EqualTo(new[] { addedB, addedA, firstId, modifiedId }));
                Assert.Throws<ArgumentException>(() => _cache.ApplyChangesAsync(_endpoint, new ChartChanges { To = changesTo }, infos).GetAwaiter().GetResult());
            });
        }

        /// <summary>
        /// Checks that a chart the server deleted loses its row, both when a changes range deletes it and when the info
        /// API no longer knows it, even while its chart file and track are stored, so its files are released.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator DeletedCharts_LoseTheirRow()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var storedId = Guid.NewGuid().ToString();
                var missingId = Guid.NewGuid().ToString();
                var unlistedId = Guid.NewGuid().ToString();
                var server = OnlineChartCache.GetEndpointKey(_endpoint);
                var infos = new Dictionary<string, ChartInfo>();
                foreach (var id in new[] { storedId, missingId, unlistedId })
                {
                    infos[id] = Info(id, Resource(id + " maidata"), Resource(id + " track"))[id];
                }
                await _cache.SyncAsync(_endpoint, new[] { Chart(storedId), Chart(missingId), Chart(unlistedId) }, infos);
                foreach (var id in new[] { storedId, unlistedId })
                {
                    StoreObject(infos[id].Resources!.Maidata!.Sha256);
                    StoreObject(infos[id].Resources!.Track!.Sha256);
                }
                var to = new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc);

                // A deleted chart loses its row whether or not its files are stored, so the stored objects are released.
                var removed = await _cache.ApplyChangesAsync(_endpoint, Changes(to, (ChartChangeKind.Deleted, storedId), (ChartChangeKind.Deleted, missingId)), new Dictionary<string, ChartInfo>());

                Assert.That(removed!.Replacements.Keys, Is.EquivalentTo(new[] { storedId, missingId }));
                Assert.That(ListedChartIds(server), Is.EqualTo(new[] { unlistedId }));
                Assert.That(CountOnlineChartRows(storedId), Is.Zero);
                Assert.That(CountOnlineChartRows(missingId), Is.Zero);
                Assert.That(_cache.GetReferencedDigests(), Is.EquivalentTo(new[]
                {
                    infos[unlistedId].Resources!.Maidata!.Sha256,
                    infos[unlistedId].Resources!.Track!.Sha256,
                }));

                // The info API no longer knows a modified chart, so the server deleted it after the range; its row goes too.
                var afterDeletion = await _cache.ApplyChangesAsync(
                    _endpoint,
                    Changes(to.AddHours(1), (ChartChangeKind.Modified, unlistedId)),
                    new Dictionary<string, ChartInfo>());

                Assert.That(afterDeletion!.Replacements[unlistedId], Is.Null);
                Assert.That(CountOnlineChartRows(unlistedId), Is.Zero);
                Assert.That(ListedChartIds(server), Is.Empty);
                Assert.That(_cache.GetReferencedDigests(), Is.Empty);
            });
        }

        /// <summary>Counts the rows of a chart.</summary>
        /// <param name="chartId">The chart identity.</param>
        /// <returns>The number of rows.</returns>
        private static int CountOnlineChartRows(string chartId)
        {
            return MajDatabase.Runtime.Read(connection => connection.ExecuteScalar<int>("SELECT COUNT(*) FROM OnlineChartCache WHERE ChartId = ?", chartId));
        }

        /// <summary>A row of the chart table as it was written before charts were keyed by server.</summary>
        [SQLite.Table("OnlineChartCache")]
        private sealed class LegacyChartRow
        {
            /// <summary>Gets or sets the row identity.</summary>
            [SQLite.PrimaryKey]
            [SQLite.AutoIncrement]
            public long Id { get; set; }
            /// <summary>Gets or sets the chart identity.</summary>
            [SQLite.Indexed(Name = "IX_OnlineChartCache_ChartId_Endpoint", Order = 1, Unique = true)]
            public string ChartId { get; set; } = string.Empty;
            /// <summary>Gets or sets the endpoint URL.</summary>
            [SQLite.Indexed(Name = "IX_OnlineChartCache_ChartId_Endpoint", Order = 2, Unique = true)]
            public string Endpoint { get; set; } = string.Empty;
            /// <summary>Gets or sets the MD5 digest of the chart file.</summary>
            public string? MaidataMd5 { get; set; }
            /// <summary>Gets or sets the SHA-256 digest of the chart file.</summary>
            public string? MaidataSha256 { get; set; }
        }

        /// <summary>Checks that a chart table keyed by endpoint URL is upgraded in place, keeping its rows and their files.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator InitializeAsync_UpgradesEndpointColumn()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var maidata = Resource("maidata");
                MajDatabase.Runtime.Write(connection =>
                {
                    connection.CreateTable<LegacyChartRow>();
                    connection.Insert(new LegacyChartRow { ChartId = "1", Endpoint = "https://api.invalid/api/", MaidataMd5 = maidata.Md5, MaidataSha256 = maidata.Sha256 });
                });

                await _cache.InitializeAsync();

                var columns = MajDatabase.Runtime.Read(connection => connection.GetTableInfo("OnlineChartCache").Select(column => column.Name).ToArray());
                var indexes = MajDatabase.Runtime.Read(connection => connection.QueryScalars<string>("SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'OnlineChartCache'").ToArray());
                Assert.That(columns, Does.Contain("Server").And.Not.Contain("Endpoint"));
                Assert.That(indexes, Does.Contain("IX_OnlineChartCache_ChartId_Server").And.Not.Contain("IX_OnlineChartCache_ChartId_Endpoint"));
                Assert.That(await ReadColumnAsync("Server", "1"), Is.EqualTo("https://api.invalid/api/"));
                Assert.That(_cache.GetReferencedDigests(), Does.Contain(maidata.Sha256));

                _cache.ResolveServer(_endpoint, new ServerInfo { Id = "majnet" });
                Assert.That(await ReadColumnAsync("Server", "1"), Is.EqualTo("majnet"));
            });
        }

        /// <summary>Checks that adding level hash storage forces one full info refresh while preserving later sync points.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator InitializeAsync_LevelHashUpgradeInvalidatesSyncPointOnce()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var endpoint = OnlineChartCache.GetEndpointKey(_endpoint);
                var first = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
                MajDatabase.Runtime.Write(connection =>
                {
                    connection.CreateTable<LegacyChartRow>();
                    connection.Insert(new LegacyChartRow { ChartId = "old-chart", Endpoint = endpoint });
                    connection.Execute("CREATE TABLE OnlineChartChangeQueries (Server TEXT PRIMARY KEY, LastQueryToTicks INTEGER, LastFullSyncTicks INTEGER, UpdatedAtTicks INTEGER)");
                    connection.Execute("INSERT INTO OnlineChartChangeQueries VALUES (?, ?, ?, ?)", endpoint, first.Ticks, first.Ticks, first.Ticks);
                });

                await _cache.InitializeAsync();

                Assert.That(_cache.GetSyncPoint(_endpoint), Is.Null);
                Assert.That(CountRows(), Is.EqualTo(1));
                var second = first.AddDays(1);
                await _cache.SyncAsync(_endpoint, new[] { Chart("old-chart") }, null, second);
                var nextSession = new OnlineChartCache(ObjectStore.Shared, true);
                await nextSession.InitializeAsync();
                Assert.That(nextSession.GetSyncPoint(_endpoint)!.Value.ChangesTo, Is.EqualTo(second));
            });
        }

        /// <summary>
        /// Checks that a sync point of a version that cached no coauthor names is ignored until the next full read, even
        /// when changes are applied in between, and that later sessions keep the new sync point.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetSyncPoint_OldMetadataVersionRequiresOneFullSync()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var first = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
                await _cache.SyncAsync(_endpoint, new[] { Chart("chart") }, null, first);
                MajDatabase.Runtime.Write(connection => connection.Execute("ALTER TABLE OnlineChartChangeQueries DROP COLUMN MetadataVersion"));

                var upgraded = new OnlineChartCache(ObjectStore.Shared, true);
                Assert.That(upgraded.GetSyncPoint(_endpoint), Is.Null);
                await upgraded.ApplyChangesAsync(_endpoint, Changes(first.AddDays(1)), new Dictionary<string, ChartInfo>());
                Assert.That(upgraded.GetSyncPoint(_endpoint), Is.Null);

                await upgraded.SyncAsync(_endpoint, new[] { Chart("chart") }, null, first.AddDays(2));
                var nextSession = new OnlineChartCache(ObjectStore.Shared, true);
                Assert.That(nextSession.GetSyncPoint(_endpoint)!.Value.ChangesTo, Is.EqualTo(first.AddDays(2)));
            });
        }

        /// <summary>
        /// Checks that metadata without info, from a failed info request or a recommendation, keeps the recorded coauthor
        /// names, while info reporting no coauthors clears them.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator CoauthorNames_AreKeptUntilInfoReplacesThem()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var id = Guid.NewGuid().ToString();
                var infos = Info(id, null, null);
                var credited = Chart(id);
                credited.CoauthorNames = new[] { "xmmcg7" };
                await _cache.SyncAsync(_endpoint, new[] { credited }, infos);

                var withoutInfo = Chart(id);
                await _cache.SyncAsync(_endpoint, new[] { withoutInfo }, null);
                Assert.That(withoutInfo.CoauthorNames, Is.EqualTo(new[] { "xmmcg7" }));

                var recommended = Chart(id);
                recommended.Title = "Renamed";
                _cache.GetOrCreateRecord(_endpoint, recommended);
                var kept = (await _cache.LoadListedAsync(_endpoint, infos)).Single().Detail;
                Assert.That(kept.Title, Is.EqualTo("Renamed"));
                Assert.That(kept.CoauthorNames, Is.EqualTo(new[] { "xmmcg7" }));

                await _cache.SyncAsync(_endpoint, new[] { Chart(id) }, infos);
                Assert.That((await _cache.LoadListedAsync(_endpoint, infos)).Single().Detail.CoauthorNames, Is.Empty);
            });
        }

        /// <summary>
        /// Checks that the rows an earlier version kept after the server deleted a chart, marking them in the table, are
        /// removed when the table is scanned, so the objects of those charts are released, while the other rows are kept.
        /// </summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator InitializeAsync_RemovesRowsMarkedDeletedByEarlierVersion()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var server = OnlineChartCache.GetEndpointKey(_endpoint);
                var deleted = Resource("deleted maidata");
                var kept = Resource("kept maidata");
                await _cache.InitializeAsync();
                MajDatabase.Runtime.Write(connection =>
                {
                    // The column of the earlier version stays in the chart table of an existing cache.
                    connection.Execute("ALTER TABLE OnlineChartCache ADD COLUMN \"IsDeletedOnServer\" integer");
                    InsertLegacyRow(connection, "deleted", server, deleted, true);
                    InsertLegacyRow(connection, "kept", server, kept, false);
                });

                var nextSession = new OnlineChartCache(ObjectStore.Shared, true);
                await nextSession.InitializeAsync();

                Assert.That(CountOnlineChartRows("deleted"), Is.Zero);
                Assert.That(CountOnlineChartRows("kept"), Is.EqualTo(1));
                Assert.That(nextSession.GetReferencedDigests(), Is.EquivalentTo(new[] { kept.Sha256 }));
            });
        }

        /// <summary>Inserts a chart row of the earlier version, which marked a chart the server deleted instead of removing the row.</summary>
        /// <param name="connection">The runtime database connection.</param>
        /// <param name="chartId">The chart identity.</param>
        /// <param name="server">The server key.</param>
        /// <param name="maidata">The chart file the row records.</param>
        /// <param name="isDeletedOnServer">Whether the row marks the chart deleted on the server.</param>
        private static void InsertLegacyRow(SQLite.SQLiteConnection connection, string chartId, string server, ChartResource maidata, bool isDeletedOnServer)
        {
            connection.Execute(
                "INSERT INTO OnlineChartCache (ChartId, Server, ChartHash, Detail, LevelHashes, IsResolved, MaidataMd5, MaidataSha256, IsListed, ListOrder, IsDeletedOnServer, UpdatedAtTicks) " +
                "VALUES (?, ?, '', '{}', '', 1, ?, ?, 1, 1, ?, ?)",
                chartId,
                server,
                maidata.Md5,
                maidata.Sha256,
                isDeletedOnServer ? 1 : 0,
                DateTime.UtcNow.Ticks);
        }

        /// <summary>Checks that the info API's digests and direct URIs are recorded, and a missing file is known missing.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SyncAsync_RecordsInfoDigests()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var maidata = Resource("maidata");
                var track = Resource("track");

                var records = await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, Info("1", maidata, track));

                var record = records["1"];
                Assert.That(record.IsResolved, Is.True);
                Assert.That(record.Server, Is.EqualTo("https://api.invalid/api/"));
                Assert.That(record.TryGetDigest(OnlineChartResourceKind.Maidata, out var maidataDigest), Is.True);
                Assert.That(maidataDigest, Is.EqualTo(new ChartResourceDigest(maidata.Md5, maidata.Sha256)));
                Assert.That(record.GetUrl(OnlineChartResourceKind.Track), Is.EqualTo(track.Url));
                Assert.That(record.IsMissing(OnlineChartResourceKind.Video), Is.True);
                Assert.That(record.IsMissing(OnlineChartResourceKind.Track), Is.False);
                Assert.That(await ReadColumnAsync("MaidataSha256", "1"), Is.EqualTo(maidata.Sha256));
                Assert.That(await ReadColumnAsync("MaidataMd5", "1"), Is.EqualTo(maidata.Md5));
                Assert.That(await ReadColumnAsync("TrackSha256", "1"), Is.EqualTo(track.Sha256));
                Assert.That(await ReadColumnAsync("VideoSha256", "1"), Is.Null);
                Assert.That(await ReadColumnAsync("Detail", "1"), Does.Contain("Title 1"));
            });
        }

        /// <summary>Checks that a file the server replaced points to its new digest after the next synchronization.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SyncAsync_UpdatesChangedDigests()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var maidata = Resource("maidata");
                await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, Info("1", maidata, Resource("old track")));

                var replaced = Resource("new track");
                var records = await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, Info("1", maidata, replaced));

                Assert.That(records["1"].TryGetDigest(OnlineChartResourceKind.Track, out var digest), Is.True);
                Assert.That(digest.Sha256, Is.EqualTo(replaced.Sha256));
                Assert.That(await ReadColumnAsync("TrackSha256", "1"), Is.EqualTo(replaced.Sha256));
                Assert.That(await ReadColumnAsync("TrackMd5", "1"), Is.EqualTo(replaced.Md5));
                Assert.That(CountRows(), Is.EqualTo(1));
            });
        }

        /// <summary>Checks that, without the info, the digests of the same chart revision are kept and those of a new revision are cleared.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SyncAsync_WithoutInfo_KeepsOnlyDigestsOfSameRevision()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var track = Resource("track");
                await _cache.SyncAsync(_endpoint, new[] { Chart("1", "first") }, Info("1", Resource("maidata"), track));

                var same = (await _cache.SyncAsync(_endpoint, new[] { Chart("1", "first") }, null))["1"];
                Assert.That(same.IsResolved, Is.True);
                Assert.That(same.TryGetDigest(OnlineChartResourceKind.Track, out var kept), Is.True);
                Assert.That(kept.Sha256, Is.EqualTo(track.Sha256));
                Assert.That(same.GetUrl(OnlineChartResourceKind.Track), Is.Null);

                var revised = (await _cache.SyncAsync(_endpoint, new[] { Chart("1", "second") }, null))["1"];
                Assert.That(revised.IsResolved, Is.False);
                Assert.That(revised.TryGetDigest(OnlineChartResourceKind.Track, out _), Is.False);
                Assert.That(revised.IsMissing(OnlineChartResourceKind.Video), Is.False);
                Assert.That(await ReadColumnAsync("TrackSha256", "1"), Is.Null);
                Assert.That(await ReadColumnAsync("ChartHash", "1"), Is.EqualTo("second"));
            });
        }

        /// <summary>Checks that a malformed digest leaves the record unresolved, so the file is downloaded instead of treated as missing.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SyncAsync_MalformedDigestLeavesRecordUnresolved()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var malformed = new ChartResource { Sha256 = "not-a-digest", Md5 = "md5" };

                var record = (await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, Info("1", Resource("maidata"), malformed)))["1"];

                Assert.That(record.IsResolved, Is.False);
                Assert.That(record.TryGetDigest(OnlineChartResourceKind.Maidata, out _), Is.True);
                Assert.That(record.TryGetDigest(OnlineChartResourceKind.Track, out _), Is.False);
                Assert.That(record.IsMissing(OnlineChartResourceKind.Track), Is.False);
            });
        }

        /// <summary>Checks that a downloaded file's digest is written to the row and read back by later records.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator SetDigest_PersistsDownloadedDigest()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var record = (await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, null))["1"];
                var track = Resource("track");

                record.SetDigest(OnlineChartResourceKind.Track, new ChartResourceDigest(track.Md5, track.Sha256));

                Assert.That(await ReadColumnAsync("TrackSha256", "1"), Is.EqualTo(track.Sha256));
                Assert.That(await ReadColumnAsync("TrackMd5", "1"), Is.EqualTo(track.Md5));
                var reread = _cache.GetOrCreateRecord(_endpoint, Chart("1"));
                Assert.That(reread.TryGetDigest(OnlineChartResourceKind.Track, out var digest), Is.True);
                Assert.That(digest.Sha256, Is.EqualTo(track.Sha256));
            });
        }

        /// <summary>Checks that a chart outside the chart list gets a row once, and that transient records never reach the database.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator GetOrCreateRecord_CreatesRowAndTransientRecordsStayInMemory()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var first = _cache.GetOrCreateRecord(_endpoint, Chart("1"));
                var second = _cache.GetOrCreateRecord(_endpoint, Chart("1"));
                Assert.That(first.IsResolved, Is.False);
                Assert.That(second.ChartId, Is.EqualTo("1"));
                Assert.That(CountRows(), Is.EqualTo(1));

                var track = Resource("track");
                var transient = _cache.CreateTransientRecord(_endpoint, Chart("2"));
                transient.SetDigest(OnlineChartResourceKind.Track, new ChartResourceDigest(track.Md5, track.Sha256));
                await MajDatabase.Runtime.WaitForWritesAsync();
                Assert.That(CountRows(), Is.EqualTo(1));
                Assert.That(transient.TryGetDigest(OnlineChartResourceKind.Track, out _), Is.True);
            });
        }

        /// <summary>Checks that only charts whose chart file and track are stored are listed offline.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator LoadCached_ListsChartsWithStoredChartAndTrack()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var infos = new Dictionary<string, ChartInfo>();
                foreach (var id in new[] { "complete", "no-track", "missing-objects" })
                {
                    infos[id] = Info(id, Resource(id + " maidata"), Resource(id + " track"))[id];
                }
                await _cache.SyncAsync(_endpoint, infos.Keys.Select(id => Chart(id)).ToArray(), infos);
                StoreObject(infos["complete"].Resources!.Maidata!.Sha256);
                StoreObject(infos["complete"].Resources!.Track!.Sha256);
                StoreObject(infos["no-track"].Resources!.Maidata!.Sha256);

                var cached = _cache.LoadCached(_endpoint);

                Assert.That(cached.Select(chart => chart.Detail.Id), Is.EqualTo(new[] { "complete" }));
                Assert.That(cached[0].Detail.Title, Is.EqualTo("Title complete"));
                Assert.That(cached[0].Record.IsResolved, Is.True);
                Assert.That(_cache.LoadCached(new ApiEndpoint { Name = "Other", Url = new Uri("https://other.invalid/api/") }), Is.Empty);
            });
        }

        /// <summary>Checks that the startup scan keeps the objects rows reference and deletes the rest.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator ScanAsync_KeepsReferencedObjects()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var maidata = Resource("maidata");
                var orphan = Resource("orphan");
                await _cache.SyncAsync(_endpoint, new[] { Chart("1") }, Info("1", maidata, null));
                StoreObject(maidata.Sha256);
                StoreObject(orphan.Sha256);

                Assert.That(_cache.GetReferencedDigests(), Is.EquivalentTo(new[] { maidata.Sha256 }));
                await _cache.InitializeAsync();
                await ObjectStore.Shared.ScanAsync();

                Assert.That(ObjectStore.Shared.Contains(maidata.Sha256), Is.True);
                Assert.That(ObjectStore.Shared.Contains(orphan.Sha256), Is.False);
            });
        }
    }
}
