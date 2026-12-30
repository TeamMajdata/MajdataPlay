#if UNITY_ANDROID && !UNITY_EDITOR
#define ANDROID_RUNTIME
#elif UNITY_OPENHARMONY && !UNITY_EDITOR
#define OPENHARMONY_RUNTIME
#endif
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;
using MajdataPlay.Utils;
#if UNITY_ANDROID
using MajdataPlay.Platform.Android;
using MajdataPlay.Platform.Android.Runtime;
using MajdataPlay.Platform.Android.Runtime.Bindings.Android.Content;
using JavaUri = MajdataPlay.Platform.Android.Runtime.Bindings.Android.Net.Uri;
using MajdataPlay.Platform.Android.Storage;
#elif OPENHARMONY_RUNTIME
using MajdataPlay.Import.OpenHarmony;
#endif
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Import
{
    internal static class ChartImporter
    {
        /// <summary>Retains the collection handle receiving charts without an explicit collection.</summary>
        private static StorageDirectory s_importRoot = null!;
        private static ValueTask s_importTask = UniTask.CompletedTask;
        private static readonly ConcurrentQueue<PendingImport> s_pendingImportTasks = new ConcurrentQueue<PendingImport>();

        /// <summary>Describes one queued import source and whether consuming it may delete the source.</summary>
        /// <remarks>
        /// Only private staging copies may be deleted. Shared or picked documents and folders belong to their providers.
        /// </remarks>
        private readonly struct PendingImport
        {
            /// <summary>Gets the queued storage entry.</summary>
            public FileSystemEntry Entry { get; }

            /// <summary>Gets whether the source is a temporary copy that is deleted after the import.</summary>
            public bool DeleteSourceAfterImport { get; }

            /// <summary>Initializes one queued import source.</summary>
            /// <param name="entry">The storage entry to import.</param>
            /// <param name="deleteSourceAfterImport">Whether the source is a temporary copy consumed by the import.</param>
            public PendingImport(FileSystemEntry entry, bool deleteSourceAfterImport)
            {
                Entry = entry;
                DeleteSourceAfterImport = deleteSourceAfterImport;
            }
        }

#if ANDROID_RUNTIME
        /// <summary>Identifies the launcher shortcut that requested an import.</summary>
        private enum ShortcutImportKind
        {
            /// <summary>No shortcut import is pending.</summary>
            None,

            /// <summary>The user asked to import a chart archive.</summary>
            Archive,

            /// <summary>The user asked to import a chart folder.</summary>
            Folder,
        }

        /// <summary>Matches the archive shortcut action declared in the shortcuts Android Library plug-in manifest.</summary>
        private const string ImportArchiveAction = "net.majdata.majdataplay.action.IMPORT_ARCHIVE";

        /// <summary>Matches the folder shortcut action declared in the shortcuts Android Library plug-in manifest.</summary>
        private const string ImportFolderAction = "net.majdata.majdataplay.action.IMPORT_FOLDER";

        /// <summary>Stores the shortcut import whose picker has not been shown yet.</summary>
        private static ShortcutImportKind s_pendingShortcut = ShortcutImportKind.None;

        /// <summary>Tracks the running shortcut picker so a second picker is never shown concurrently.</summary>
        private static ValueTask s_pickerTask = UniTask.CompletedTask;

        /// <summary>Stores the locations of archives that other apps asked this app to open.</summary>
        private static readonly ConcurrentQueue<string> s_pendingOpenedArchives = new ConcurrentQueue<string>();
#elif OPENHARMONY_RUNTIME
        /// <summary>Stores whether the player ability announced a file or shortcut that has not been received yet.</summary>
        private static bool s_hasImportRequest = false;

        /// <summary>Tracks the running reception so that a second picker is never shown concurrently.</summary>
        private static Task s_receiveTask = Task.CompletedTask;
#endif

        /// <summary>Gets whether any source is waiting to be imported.</summary>
        private static bool HasPendingImports
        {
            get
            {
#if ANDROID_RUNTIME
                if (!s_pendingOpenedArchives.IsEmpty)
                {
                    return true;
                }
#endif
                return !s_pendingImportTasks.IsEmpty;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Init()
        {
#if ANDROID_RUNTIME
            AndroidRuntime.OnNewIntent += OnNewIntent;
#endif
        }

        /// <summary>Processes queued imports and any pending startup shortcut.</summary>
        /// <returns>An operation that completes after the startup import flow.</returns>
        public static async ValueTask OnStartAsync()
        {
#if ANDROID_RUNTIME
            var intent = AndroidRuntime.CurrentActivity.GetIntent();
            if (intent != null)
            {
                OnNewIntent(null, intent);
            }
            if (s_pendingShortcut != ShortcutImportKind.None)
            {
                // A launcher shortcut must pick its source before the import can start.
                s_pickerTask = ShowShortcutPickerAsync();
                await s_pickerTask;
            }
#elif OPENHARMONY_RUNTIME
            // The ability keeps the files and shortcuts of a cold start until this first call.
            s_receiveTask = ReceiveImportsAsync();
            await s_receiveTask;
#endif
            if (HasPendingImports)
            {
                s_importTask = Import();
                await s_importTask;
            }
        }
        /// <summary>Queues a local archive or directory for import and ignores a missing path.</summary>
        /// <param name="tempFilePath">The full path of the archive or directory.</param>
        /// <param name="deleteSourceAfterImport">Whether the source is a temporary copy consumed by the import.</param>
        public static void AddImportTask(string tempFilePath, bool deleteSourceAfterImport = false)
        {
            var entry = FileSystem.GetEntry(tempFilePath);
            if (entry != null)
            {
                s_pendingImportTasks.Enqueue(new PendingImport(entry, deleteSourceAfterImport));
            }
        }
#if OPENHARMONY_RUNTIME
        /// <summary>Announces that the player ability holds a file or shortcut, which the next update receives.</summary>
        public static void OnImportRequested()
        {
            s_hasImportRequest = true;
        }
#endif
        public static void OnUpdate()
        {
#if ANDROID_RUNTIME
            if (s_pendingShortcut != ShortcutImportKind.None && s_pickerTask.IsCompleted)
            {
                // A shortcut arrived while the player was already running; reuse this instance instead of a new activity.
                s_pickerTask = ShowShortcutPickerAsync();
                return;
            }
#elif OPENHARMONY_RUNTIME
            if (s_hasImportRequest && s_receiveTask.IsCompleted)
            {
                s_hasImportRequest = false;
                s_receiveTask = ReceiveImportsAsync();
                return;
            }
#endif
            if (SceneSwitcher.CurrentScene == MajScenes.Empty ||
                !HasPendingImports ||
                !s_importTask.IsCompleted)
            {
                return;
            }
            s_importTask = Import();
        }
        /// <summary>Imports queued local chart archives and chart directories with traversal protection and storage-backed extraction.</summary>
        /// <remarks>
        /// A queued <c>.zip</c> or <c>.adx</c> archive is extracted as a ZIP archive, and a queued directory is walked directly.
        /// Both then follow the same layout rules: <c>&lt;chart&gt;/maidata.txt</c> becomes a chart of the <c>Import</c> collection,
        /// while <c>&lt;collection&gt;/&lt;chart&gt;/maidata.txt</c> becomes a chart of the named collection below <see cref="MajEnv.ChartDirectory"/>.
        /// </remarks>
        /// <returns>An operation that completes after importing the queued entries and refreshing the local chart list.</returns>
        private static async ValueTask Import()
        {
            var nextScene = (MajScenes?)MajScenes.List;
            if (SceneSwitcher.CurrentScene == MajScenes.Init)
            {
                await MajInstances.SceneSwitcher.FadeInAsync();
                nextScene = null;
            }
            else
            {
                while (SceneSwitcher.CurrentScene == MajScenes.Title)
                {
                    nextScene = MajScenes.Login;
                    await UniTask.Yield();
                }
                await MajInstances.SceneSwitcher.SwitchSceneAsync("Empty", false);
                await UniTask.Delay(300);
            }
            s_importRoot = MajEnv.ChartDirectory.CreateDirectory("Import");
#if ANDROID_RUNTIME
            while (s_pendingOpenedArchives.TryDequeue(out var location))
            {
                await ImportOpenedArchiveAsync(location);
            }
#endif
            while (s_pendingImportTasks.TryDequeue(out var pending))
            {
                var entry = pending.Entry;
                MajDebug.LogDebug("[ChartImporter] Got entry: " + entry.Location);

                try
                {
                    if (entry.IsDirectory)
                    {
                        await ImportDirectoryAsync(entry, pending.DeleteSourceAfterImport);
                    }
                    else
                    {
                        await ImportArchiveAsync(entry, pending.DeleteSourceAfterImport);
                    }
                }
                catch (Exception e)
                {
                    // A single unreadable package must not discard the remaining queued entries.
                    MajDebug.LogError($"[ChartImporter] Import FAILED: {entry.Location}\n{e}");
                }
            }
            var progress = new Progress<string>();
            progress.ProgressChanged += (o, e) =>
            {
                MajInstances.SceneSwitcher.SetLoadingText(e);
            };
            var task = SongStorage.RefreshLocal(progress);
            while (!task.IsCompleted)
            {
                await UniTask.Yield();
            }
            if (!task.IsCompletedSuccessfully)
            {
                MajInstances.SceneSwitcher.SetLoadingText("MAJTEXT_ERR_SCAN_CHARTS_FAILED".i18n(), Color.red);
            }
            else
            {
                MajInstances.SceneSwitcher.SetLoadingText(string.Empty);
            }
            await UniTask.Delay(3000);
            if (nextScene is MajScenes scene)
            {
                await MajInstances.SceneSwitcher.SwitchSceneAsync(scene.ToString());
            }
        }

        /// <summary>Extracts one queued archive into a private temporary directory and imports the chart layout it contains.</summary>
        /// <param name="entry">The queued <c>.zip</c> or <c>.adx</c> archive entry.</param>
        /// <param name="deleteSourceAfterImport">Whether the source is a consumed temporary file that is deleted afterwards.</param>
        /// <returns>An operation that completes after the archive contents have been imported.</returns>
        /// <remarks>
        /// The temporary extraction directory is always removed. The source file is deleted only for a consumed
        /// temporary file; a document the user picked is left untouched.
        /// </remarks>
        private static async ValueTask ImportArchiveAsync(FileSystemEntry entry, bool deleteSourceAfterImport)
        {
            var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
            if (extension != ".zip" && extension != ".adx")
            {
                MajDebug.LogError("[ChartImporter] Unsupported extension: " + extension);
                return;
            }
            if (FileSystem.GetEntry(entry.Location) is not { IsDirectory: false })
            {
                MajDebug.LogError("[ChartImporter] File not found: " + entry.Location);
                return;
            }
            var outputDirectory = MajEnv.TempDirectory.CreateDirectory(Guid.NewGuid().ToString());

            try
            {
                await ExtractArchiveAsync(entry, outputDirectory);
                // An archive may hold a single chart, or a collection directory that groups several charts.
                await ImportContainerAsync(outputDirectory, Path.GetFileNameWithoutExtension(entry.Name));
            }
            finally
            {
                TryDeleteDirectory(outputDirectory);
                if (deleteSourceAfterImport)
                {
                    // Only a consumed temporary file is deleted; a document the user picked must survive.
                    TryDeleteFile(entry.Location);
                }
            }
        }

        /// <summary>Imports one queued directory using the same layout rules as an extracted archive.</summary>
        /// <param name="entry">The queued directory entry.</param>
        /// <param name="deleteSourceAfterImport">Whether the source is a consumed temporary copy that is deleted afterwards.</param>
        /// <returns>An operation that completes after the directory contents have been imported.</returns>
        private static async ValueTask ImportDirectoryAsync(FileSystemEntry entry, bool deleteSourceAfterImport)
        {
            var directory = FileSystem.Directory.Open(entry.Location);
            try
            {
                // A queued directory that is a chart itself, instead of a package of charts, keeps its own name.
                await ImportContainerAsync(directory, entry.Name);
            }
            finally
            {
                if (deleteSourceAfterImport)
                {
                    TryDeleteDirectory(directory);
                }
            }
        }

        /// <summary>Imports every chart found in an extracted archive root or in a queued directory.</summary>
        /// <param name="container">The directory holding the import layout, which may belong to any storage backend.</param>
        /// <param name="containerName">The chart directory name used when the container itself is a chart.</param>
        /// <returns>An operation that completes after every detected chart has been copied.</returns>
        /// <remarks>
        /// A container chart and an immediate chart child are imported into the <c>Import</c> collection, while charts grouped
        /// one level deeper are imported into the collection named after their parent.
        /// </remarks>
        private static async ValueTask ImportContainerAsync(StorageDirectory container, string containerName)
        {
            if (IsChartDirectory(container))
            {
                await ImportChartAsync(container, s_importRoot, containerName);
                return;
            }
            foreach (var childEntry in container.EnumerateEntries())
            {
                if (!childEntry.IsDirectory || IsExcluded(childEntry))
                {
                    continue;
                }
                var childDirectory = new StorageDirectory(container.FileSystem, childEntry.Location);
                if (IsChartDirectory(childDirectory))
                {
                    await ImportChartAsync(childDirectory, s_importRoot, childEntry.Name);
                    continue;
                }
                var charts = GetChartDirectories(childDirectory);
                if (charts.Count == 0)
                {
                    MajDebug.LogDebug("[ChartImporter] No chart found in " + childEntry.Location);
                    continue;
                }
                // A named collection is reused when it exists, so a package extends it instead of duplicating it.
                var collectionDirectory = MajEnv.ChartDirectory.CreateDirectory(childEntry.Name);
                foreach (var (chartDirectory, chartName) in charts)
                {
                    await ImportChartAsync(chartDirectory, collectionDirectory, chartName);
                }
            }
        }

        /// <summary>Copies one chart directory into a collection directory under a name that is still available.</summary>
        /// <param name="source">The chart directory to copy.</param>
        /// <param name="destinationRoot">The collection directory receiving the chart through its original backend.</param>
        /// <param name="name">The requested chart directory name.</param>
        /// <returns>An operation that completes after the chart has been copied.</returns>
        private static async ValueTask ImportChartAsync(StorageDirectory source, StorageDirectory destinationRoot, string name)
        {
            var destinationDirectory = CreateUniqueDirectory(destinationRoot, name);
            MajInstances.SceneSwitcher.SetLoadingText($"Importing...\n{name}");
            StorageDirectoryTransfer.Copy(source, destinationDirectory);
            await UniTask.Yield();
        }

        /// <summary>Collects the immediate chart children of a collection directory.</summary>
        /// <param name="collection">The directory that may group several charts.</param>
        /// <returns>The chart directories paired with their authoritative names, or an empty list when none is a chart.</returns>
        private static List<(StorageDirectory Directory, string Name)> GetChartDirectories(StorageDirectory collection)
        {
            var charts = new List<(StorageDirectory Directory, string Name)>();
            foreach (var entry in collection.EnumerateEntries())
            {
                if (!entry.IsDirectory || IsExcluded(entry))
                {
                    continue;
                }
                var directory = new StorageDirectory(collection.FileSystem, entry.Location);
                if (IsChartDirectory(directory))
                {
                    charts.Add((directory, entry.Name));
                }
            }
            return charts;
        }

        /// <summary>Determines whether a directory directly contains a playable chart.</summary>
        /// <param name="directory">The directory to inspect.</param>
        /// <returns>True when the directory holds both the chart definition file and a supported track file.</returns>
        /// <exception cref="DirectoryNotFoundException">The directory does not exist.</exception>
        /// <exception cref="UnauthorizedAccessException">Enumeration was denied.</exception>
        /// <exception cref="IOException">Enumeration failed or the location is not a directory.</exception>
        private static bool IsChartDirectory(StorageDirectory directory)
        {
            var hasChartFile = false;
            var hasTrackFile = false;
            foreach (var entry in directory.EnumerateEntries())
            {
                if (entry.IsDirectory)
                {
                    continue;
                }
                var fileName = entry.Name.ToLowerInvariant();
                if (string.Equals(fileName, SongStorage.ChartFileName, StringComparison.Ordinal))
                {
                    hasChartFile = true;
                }
                else if (Array.IndexOf(SongStorage.SupportedTrackFileNames, fileName) >= 0)
                {
                    hasTrackFile = true;
                }
                if (hasChartFile && hasTrackFile)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Determines whether an entry is ignored while the import layout is inspected.</summary>
        /// <param name="entry">The entry to inspect.</param>
        /// <returns>True for hidden, system and dot-prefixed entries.</returns>
        private static bool IsExcluded(FileSystemEntry entry)
        {
            return entry.IsHidden || entry.IsSystem || entry.Name.StartsWith(".");
        }

        /// <summary>Creates a destination directory without colliding with an existing directory.</summary>
        /// <param name="root">The existing parent directory and its owning backend.</param>
        /// <param name="name">The requested child directory name.</param>
        /// <returns>The created directory, using a <c>name (i)</c> variant when the requested name is occupied.</returns>
        /// <exception cref="ArgumentException">The requested child name is invalid.</exception>
        /// <exception cref="DirectoryNotFoundException">The parent directory no longer exists.</exception>
        /// <exception cref="UnauthorizedAccessException">Querying or creating the destination was denied.</exception>
        /// <exception cref="NotSupportedException">The backend cannot create directories.</exception>
        /// <exception cref="IOException">Querying or creating the destination failed.</exception>
        private static StorageDirectory CreateUniqueDirectory(StorageDirectory root, string name)
        {
            var candidateName = name;
            for (var i = 1; root.FindDirectory(candidateName) is not null; i++)
            {
                candidateName = $"{name} ({i})";
            }
            return root.CreateDirectory(candidateName);
        }

        /// <summary>Extracts one archive into a temporary directory while rejecting entries that escape it.</summary>
        /// <param name="entry">The archive entry to read.</param>
        /// <param name="destination">The existing temporary directory receiving the extracted entries through its backend.</param>
        /// <returns>An operation that completes after every archive entry has been extracted.</returns>
        /// <exception cref="FileNotFoundException">The archive no longer exists.</exception>
        /// <exception cref="UnauthorizedAccessException">Reading the archive or writing the destination was denied.</exception>
        /// <exception cref="IOException">An archive entry escapes the destination directory, or extraction failed.</exception>
        private static async ValueTask ExtractArchiveAsync(FileSystemEntry entry, StorageDirectory destination)
        {
            using var archiveStream = FileSystem.File.Open(entry.Location).OpenRead();
            using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read);
            var archiveEntries = archive.Entries;
            var totalSize = 0L;
            foreach (var archiveEntry in archiveEntries)
            {
                totalSize += archiveEntry.Length;
            }
            var extractedSize = 0L;
            foreach (var archiveEntry in archiveEntries)
            {
                if (string.IsNullOrEmpty(archiveEntry.Name))
                {
                    continue;
                }
                string[] names;
                try
                {
                    // Each entry is walked one child name at a time, so a rooted or traversing entry can never leave the destination.
                    names = FileSystem.Path.Split(archiveEntry.FullName);
                }
                catch (ArgumentException exception)
                {
                    throw new IOException("Zip entry escapes destination: " + archiveEntry.FullName, exception);
                }
                if (names.Length == 0)
                {
                    continue;
                }
                var parent = destination.CreateDirectoryAt(names.AsSpan(0, names.Length - 1));
                var file = FileSystem.File.Create(parent.Location, names[names.Length - 1], overwrite: true);
                using (var entryStream = archiveEntry.Open())
                using (var outputStream = file.OpenWrite())
                {
                    entryStream.CopyTo(outputStream);
                }
                file.SetLastWriteTime(archiveEntry.LastWriteTime.DateTime);
                extractedSize += archiveEntry.Length;
                var percentage = totalSize == 0 ? 100d : extractedSize * 100 / (double)totalSize;
                MajInstances.SceneSwitcher.SetLoadingText($"Extracting...\n{percentage:F2}%");
                await UniTask.Yield();
            }
        }

        /// <summary>Deletes a temporary directory without masking an import failure.</summary>
        /// <param name="directory">The temporary directory to remove.</param>
        private static void TryDeleteDirectory(StorageDirectory directory)
        {
            try
            {
                if (directory.Exists)
                {
                    directory.Delete(recursive: true);
                }
            }
            catch (Exception e)
            {
                MajDebug.LogWarning("[ChartImporter] Failed to clean up " + directory.Location + ": " + e.Message);
            }
        }

        /// <summary>Deletes an imported temporary file without masking an import failure.</summary>
        /// <param name="location">The local path or content URI of the consumed file.</param>
        private static void TryDeleteFile(string location)
        {
            try
            {
                FileSystem.File.Open(location).Delete();
            }
            catch (Exception e)
            {
                MajDebug.LogWarning("[ChartImporter] Failed to delete " + location + ": " + e.Message);
            }
        }

#if ANDROID_RUNTIME
        private static void OnNewIntent(object? sender, Intent? intent)
        {
            if (intent is null)
            {
                return;
            }
            var action = intent.GetAction();
            if (action == ImportArchiveAction)
            {
                // The shortcut only requests the source; the picker itself runs from OnStartAsync/OnUpdate.
                s_pendingShortcut = ShortcutImportKind.Archive;
                return;
            }
            if (action == ImportFolderAction)
            {
                s_pendingShortcut = ShortcutImportKind.Folder;
                return;
            }
            if (action == Intent.ActionSendMultiple)
            {
                using var uriClass = JavaUri.Class;
                using var uris = intent.GetParcelableArrayListExtra(Intent.ExtraStream, uriClass);
                if (uris is null)
                {
                    return;
                }
                var count = uris.Size();
                for (var i = 0; i < count; i++)
                {
                    using var uriReference = uris.Get(i);
                    if (uriReference is null)
                    {
                        continue;
                    }
                    using var uri = uriReference.JavaReference.ToWrapper<JavaUri>(ownsReference: false)
                        ?? throw new InvalidOperationException("The shared item contains no Java URI reference.");
                    var entry = FileSystem.GetEntry(uri.ToString()!);
                    if (entry is null)
                    {
                        MajDebug.LogError(nameof(ChartImporter), $"GetEntry failed for {uri}");
                        continue;
                    }
                    // The shared URI refers to the provider's original file or directory.
                    s_pendingImportTasks.Enqueue(new PendingImport(entry, deleteSourceAfterImport: false));
                }
            }
            else if (action == Intent.ActionSend)
            {
                var uri = intent.GetDataString();
                var entry = FileSystem.GetEntry(uri!);
                if (entry is null)
                {
                    MajDebug.LogError(nameof(ChartImporter), $"GetEntry failed for {uri}");
                    return;
                }

                // The shared URI refers to the provider's original file or directory.
                s_pendingImportTasks.Enqueue(new PendingImport(entry, deleteSourceAfterImport: false));
            }
            else if (action == Intent.ActionView)
            {
                QueueOpenedArchive(intent);
            }
        }

        /// <summary>Queues the archive that another app asked this app to open.</summary>
        /// <param name="intent">The view intent carrying the archive URI.</param>
        /// <remarks>
        /// This can run on Android's UI thread, so the archive is only read once the import starts.
        /// </remarks>
        private static void QueueOpenedArchive(Intent intent)
        {
            if ((intent.GetFlags() & Intent.FlagActivityLaunchedFromHistory) != 0)
            {
                // Returning through Recents redelivers the original intent, whose archive was already imported.
                return;
            }
            var location = intent.GetDataString();
            if (string.IsNullOrEmpty(location))
            {
                MajDebug.LogError(nameof(ChartImporter), "The view intent contains no archive URI");
                return;
            }
            // An intent received before startup finishes is seen again as the activity's current intent.
            if (!s_pendingOpenedArchives.Contains(location))
            {
                s_pendingOpenedArchives.Enqueue(location);
            }
        }

        /// <summary>Imports one archive opened from another app and leaves the original file untouched.</summary>
        /// <param name="location">The file or content URI of the archive.</param>
        /// <returns>An operation that completes after the import, or after its failure has been logged.</returns>
        /// <remarks>
        /// The storage backend only accepts Storage Access Framework documents, while most apps share a file through
        /// their own content provider. A content URI is therefore copied to a temporary directory first.
        /// </remarks>
        private static async ValueTask ImportOpenedArchiveAsync(string location)
        {
            StorageDirectory? copyDirectory = null;
            try
            {
                var source = location;
                if (location.StartsWith("content://", StringComparison.OrdinalIgnoreCase))
                {
                    MajInstances.SceneSwitcher.SetLoadingText("Importing...");
                    await UniTask.Yield();
                    copyDirectory = MajEnv.TempDirectory.CreateDirectory(Guid.NewGuid().ToString());
                    source = AndroidContentArchive.CopyTo(location, copyDirectory);
                }
                var entry = FileSystem.GetEntry(source);
                if (entry is null)
                {
                    MajDebug.LogError(nameof(ChartImporter), $"GetEntry failed for {location}");
                    return;
                }
                await ImportArchiveAsync(entry, deleteSourceAfterImport: false);
            }
            catch (Exception e)
            {
                using var javaException = e as JavaInvocationException;
                MajDebug.LogError(nameof(ChartImporter), $"Import FAILED: {location}\n{e}");
            }
            finally
            {
                if (copyDirectory is not null)
                {
                    TryDeleteDirectory(copyDirectory);
                }
            }
        }

        /// <summary>Shows the picker requested by a launcher shortcut and queues the selected entry for import.</summary>
        /// <remarks>
        /// At most one picker is shown per shortcut activation. A dismissed picker leaves the queue untouched, and a
        /// provider failure is logged instead of propagating into the player loop.
        /// </remarks>
        private static async ValueTask ShowShortcutPickerAsync()
        {
            var kind = s_pendingShortcut;
            s_pendingShortcut = ShortcutImportKind.None;
            if (kind == ShortcutImportKind.None)
            {
                return;
            }
            try
            {
                // The picker cannot filter by extension, so the archive picker lists every file and the existing
                // extension check in ImportArchiveAsync rejects an unsupported selection.
                string? location;
                if (kind == ShortcutImportKind.Archive)
                {
                    var file = await AndroidStorageAccess.PickFileAsync("*/*", writable: false, persistPermission: false);
                    location = file?.Location;
                }
                else
                {
                    var directory = await AndroidStorageAccess.PickDirectoryAsync(writable: false, persistPermission: false);
                    location = directory?.Location;
                }
                if (location is null)
                {
                    // The user dismissed the picker; there is nothing to import.
                    return;
                }
                var entry = FileSystem.GetEntry(location);
                if (entry is null)
                {
                    MajDebug.LogError(nameof(ChartImporter), $"GetEntry failed for {location}");
                    return;
                }
                // The picked document belongs to its provider and must survive the import.
                s_pendingImportTasks.Enqueue(new PendingImport(entry, deleteSourceAfterImport: false));
            }
            catch (Exception e)
            {
                MajDebug.LogError($"[ChartImporter] Shortcut import failed: {e}");
            }
        }
#elif OPENHARMONY_RUNTIME
        /// <summary>Queues every file and folder that the player ability holds for the game.</summary>
        /// <returns>A task that never faults and completes when the ability holds no further request.</returns>
        private static async Task ReceiveImportsAsync()
        {
            while (await ChartImportReceiver.ReceiveAsync() is string path)
            {
                if (path.Length != 0)
                {
                    // The ability hands over a private copy, so the original of the user survives.
                    AddImportTask(path, deleteSourceAfterImport: true);
                }
            }
        }
#endif
    }
}
