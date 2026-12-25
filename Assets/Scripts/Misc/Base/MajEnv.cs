#if GODOT_IOS
using MajdataPlay.Platform.iOS;
#endif
#if GODOT
using Cysharp.Threading.Tasks;
using MajdataPlay.Buffers;
using MajdataPlay.Collections;
using System.Linq;
using System.Net;
using System.Net.Http;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;
using MajdataPlay.Net;
#if !GODOT_SYSTEM_HTTP
using MajdataPlay.Net.Curl;
#endif
using MajdataPlay.Net.Models;
using MajdataPlay.Numerics;
using MajdataPlay.Settings;
using MajdataPlay.Settings.Runtime;
using MajdataPlay.Settings.Sync;
using MajdataPlay.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using SQLite;
using System;
using System.IO;
using System.Text;
using FileSystem = MajdataPlay.IO.Storage.FileSystem;
using SystemInfo = MajdataPlay.GodotPlayer.HostSystemInfo;
#else
using Cysharp.Threading.Tasks;
#if UNITY_STANDALONE
using HidSharp.Platform.Windows;
using HidSharp.Platform.MacOS;
#endif
using MajdataPlay.Buffers;
using MajdataPlay.Collections;
using MajdataPlay.IO.Storage;
using MajdataPlay.Extensions;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using MajdataPlay.Numerics;
using MajdataPlay.Settings;
using MajdataPlay.Settings.Runtime;
using MajdataPlay.Settings.Sync;
using MajdataPlay.Utils;
#if UNITY_ANDROID
using MajdataPlay.Platform.Android;
#elif UNITY_IOS
using MajdataPlay.Platform.iOS;
#endif
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using UnityEngine;
using MajdataPlay.Net.Handlers;
using Random = System.Random;
using UnityEngine.Networking;
using MajdataPlay.Diagnostics;
using SkiaSharp;
using System.Text;
using MajdataPlay.Net.Curl;
using SQLite;

#endif
#nullable enable
namespace MajdataPlay
{
    internal static class MajEnv
    {
        public const int DEFAULT_LAYER = 0;
        public const int HIDDEN_LAYER = 3;
        public const int UI_LAYER = 5;
        public const int HttpBufferSize = 8192;
        public const int HttpRequestMaxRetry = 4;
        public static readonly TimeSpan HttpTimeout = TimeSpan.FromMilliseconds(90_000);
        public static readonly TimeSpan HttpConnectTimeout = TimeSpan.FromMilliseconds(4000);
        public static readonly TimeSpan HttpLowSpeedTimeout = TimeSpan.FromMilliseconds(18_000);
        public const int HttpLowSpeedLimit = 16_0000; // 16KB/s
        public const int HttpMaxCachedConnections = 8;
        public const float FRAME_LENGTH_SEC = 1f / 60;
        public const float FRAME_LENGTH_MSEC = FRAME_LENGTH_SEC * 1000;

        public const int IO_DEVICE_RECONNECT_INTERVAL_MSEC = 2000;
        public const int IO_DEVICE_RECONNECT_MAX_RETRIES = 5;

        public const int ONLINE_RESPONSE_CACHE_TTL_SEC = 30 * 60;

        public static readonly System.Threading.ThreadPriority THREAD_PRIORITY_IO =
            System.Threading.ThreadPriority.AboveNormal;

        public static readonly System.Threading.ThreadPriority THREAD_PRIORITY_MAIN =
            System.Threading.ThreadPriority.Normal;

        public static readonly string[] SupportedVideoFormats = new string[]
        {
            ".webm",
            ".mkv",
            ".mp4",
            ".mov"
        };
        public static readonly string[] SupportedAudioFormats = new string[]
        {
            ".mp3",
            ".opus",
            ".ogg",
            ".aac",
            ".wav"
        };

#if UNITY_ANDROID || GODOT_ANDROID // Android Only (User Agent)
        public const string ProductName = "MajdataPlay Android";
#elif UNITY_IOS || GODOT_IOS // iOS Only (User Agent)
        public const string ProductName = "MajdataPlay iOS";
#elif UNITY_STANDALONE_LINUX // Linux Only (User Agent)
        public const string ProductName = "MajdataPlay Linux";
#elif UNITY_STANDALONE_OSX || GODOT_MACOS // macOS Only (User Agent)
        public const string ProductName = "MajdataPlay macOS";
#elif UNITY_STANDALONE_WIN // Windows Only (User Agent)
        public const string ProductName = "MajdataPlay Windows";
#else
        public const string ProductName = "MajdataPlay Unknown";
#endif
        public static string UserAgent { get; } = $"{ProductName}/{MajInstances.GameVersion.ToString()}";

#if GODOT
        /// <summary>Gets the dedicated Godot application storage set before score initialization.</summary>
        internal static StorageDirectory RootDirectory { get; set; } = null!;

        /// <summary>Gets the native score storage directory.</summary>
        internal static StorageDirectory PersistentDirectory { get; private set; } = null!;

        /// <summary>Gets the native runtime data directory.</summary>
        internal static StorageDirectory RuntimeDirectory { get; private set; } = null!;

        /// <summary>Gets the writable library in the active profile.</summary>
        internal static StorageDirectory ChartDirectory { get; private set; } = null!;

        /// <summary>Gets the additional read-only song roots mounted by the Godot host.</summary>
        internal static StorageDirectory[] MountedLibraries { get; private set; } = Array.Empty<StorageDirectory>();

        /// <summary>Gets the host object and catalog cache.</summary>
        internal static StorageDirectory CacheDirectory { get; private set; } = null!;

        /// <summary>Gets the directory for partial transfers.</summary>
        internal static StorageDirectory TempDirectory { get; private set; } = null!;

        /// <summary>Gets the session cancellation token for storage operations.</summary>
        internal static System.Threading.CancellationToken GlobalCT { get; set; }

        /// <summary>Gets or sets the active application mode.</summary>
        internal static RunningMode Mode { get; set; } = RunningMode.Play;

        /// <summary>Gets the directory used in place of Unity's Resources loader.</summary>
        internal static StorageDirectory ResourcesDirectory { get; private set; } = null!;

        /// <summary>Gets the original StreamingAssets directory.</summary>
        internal static StorageDirectory AssetsDirectory { get; private set; } = null!;

        /// <summary>Gets the immutable streaming resources in the checkout, desktop bundle or mobile cache.</summary>
        internal static StorageDirectory PackagedAssetsDirectory { get; private set; } = null!;

        /// <summary>Initializes the original settings and selection database for the Godot host.</summary>
        /// <param name="assets">The checkout's Unity asset root.</param>
        /// <param name="mobile">Whether the original importer owns a writable extracted directory.</param>
        internal static void InitializeHost(string assets, bool mobile)
        {
            PersistentDirectory = RootDirectory;
            RuntimeDirectory = PersistentDirectory;
            PackagedAssetsDirectory = FileSystem.Directory.Open(assets + "/StreamingAssets");
            AssetsDirectory = mobile
                ? FileSystem.Directory.Open(Path.Combine(RootDirectory.Location, "ExtStreamingAssets"))
                : PackagedAssetsDirectory;
            ResourcesDirectory = FileSystem.Directory.Open(assets + "/Resources");
            ChartDirectory = RootDirectory.CreateDirectory("MaiCharts");
            SkinDirectory = RootDirectory.CreateDirectory("Skins");
            MountedLibraries = new[]
            {
                FileSystem.Directory.Open(Path.GetFullPath(assets + "/../MaiCharts")),
                FileSystem.Directory.Open(assets + "/StreamingAssets/MaiCharts")
            }.Where(library => library.Exists && library.Location != ChartDirectory.Location).ToArray();
            CacheDirectory = RootDirectory.CreateDirectory("Cache");
            TempDirectory = CacheDirectory.CreateDirectory("Temp");
            LogsDirectory = RootDirectory.CreateDirectory("Logs");
            RecordOutputsDirectory = RootDirectory.CreateDirectory("RecordOutputs");
            InitLogger();
            MajDebug.Init();
            MajDebugFFmpegLogSink.Install();
            MajDebugSimaiLogger.Install();
            LogStartupCheck();
            InitSettings();
#if GODOT_IOS
            IOSNativeSettings.Init();
            LogiOSNativeSettings();
            ReadiOSNativeSettings();
#endif
            InitNetwork();
            InitRuntimeConfig();
            InitOnlineEndpoints();
        }

        /// <summary>Writes the same settings files and selection as the Unity save event.</summary>
        internal static void SaveHostSettings()
        {
            OnSave(null, null);
            ChartSettingStorage.Save();
            GameManager.PublishSave();
        }
#else
        internal static HardwareEncoder HWEncoder { get; set; } = HardwareEncoder.None;
        internal static RunningMode Mode { get; set; } = RunningMode.Play;
#if UNITY_EDITOR
        public static bool IsEditor { get; } = true;
#else
        public static bool IsEditor { get; } = false;
#endif

        /// <summary>Gets the application data root, initialized before game services start.</summary>
        /// <remarks>
        /// Children are resolved through this handle, never by combining <see cref="StorageDirectory.Location"/> with
        /// <see cref="Path"/>, so the root may later point at an opaque provider location such as an Android SAF tree.
        /// </remarks>
        public static StorageDirectory RootDirectory { get; private set; } = null!;
        /// <summary>Gets the persistent application data directory, which is always a native path.</summary>
        /// <remarks>
        /// Data which native libraries open by filename, such as the SQLite score database, lives here. On Windows, Linux
        /// and macOS it is <see cref="RootDirectory"/>; on Android and iOS it is the application-private persistent data
        /// directory, which stays native even when <see cref="RootDirectory"/> points at an Android SAF tree.
        /// </remarks>
        public static StorageDirectory PersistentDirectory { get; private set; } = null!;
        /// <summary>Gets the packaged or extracted streaming assets directory without creating it.</summary>
        public static StorageDirectory AssetsDirectory { get; private set; } = null!;
        /// <summary>Gets the local cache directory.</summary>
        public static StorageDirectory CacheDirectory { get; private set; } = null!;
        /// <summary>Gets the runtime data directory under <see cref="PersistentDirectory"/>, which holds the runtime configuration and favorites database.</summary>
        public static StorageDirectory RuntimeDirectory { get; private set; } = null!;
        /// <summary>Gets the temporary extraction directory under the cache root.</summary>
        public static StorageDirectory TempDirectory { get; private set; } = null!;
        /// <summary>Gets the chart collection root.</summary>
        public static StorageDirectory ChartDirectory { get; private set; } = null!;
#endif
        /// <summary>Gets the user settings file, settings.json, which is created with default settings on first startup.</summary>
        public static StorageFile UserSettingsPath { get; private set; } = null!;
        /// <summary>Gets the system settings file, system-settings.json, which is created on first startup from defaults or from the system settings of an older settings.json.</summary>
        public static StorageFile SystemSettingsPath { get; private set; } = null!;
        /// <summary>Gets the custom skin directory.</summary>
        public static StorageDirectory SkinDirectory { get; private set; } = null!;
        /// <summary>Gets the runtime log directory.</summary>
        public static StorageDirectory LogsDirectory { get; private set; } = null!;
        /// <summary>Finds the language resources directory inside the streaming assets, or null while it is absent.</summary>
        /// <exception cref="UnauthorizedAccessException">Querying the streaming assets was denied.</exception>
        /// <exception cref="IOException">Querying the streaming assets failed.</exception>
        public static StorageDirectory? LangDirectory
        {
            get
            {
                return AssetsDirectory.Exists ? AssetsDirectory.FindDirectory("Langs") : null;
            }
        }
        /// <summary>Gets the current runtime log file, created when the logger starts.</summary>
        public static StorageFile LogPath { get; private set; } = null!;
        /// <summary>Gets the directory receiving recorded audio and video files.</summary>
        public static StorageDirectory RecordOutputsDirectory { get; private set; } = null!;
#if !GODOT
        public static bool IsLowMemoryDevice { get; private set; }
#endif
        public static Random Randomizer
        {
            get
            {
                if (s_randomizer is null)
                {
                    s_randomizer = new();
                }
                return s_randomizer;
            }
        }
#if !GODOT
        public static Thread MainThread { get; } = Thread.CurrentThread;
        public static Process GameProcess { get; } = Process.GetCurrentProcess();
#endif

#if !GODOT_SYSTEM_HTTP
        private static readonly CurlHttpMessageHandler s_httpClientHandler = new CurlHttpMessageHandler()
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            Proxy = WebRequest.GetSystemWebProxy(),
            UseProxy = true,
            CookieContainer = null,
            ConnectTimeout = HttpConnectTimeout,
            LowSpeedTimeout = HttpLowSpeedTimeout,
            LowSpeedLimit = HttpLowSpeedLimit,
            MaxConnectionsPerServer = 64,
            MaxCachedConnections = HttpMaxCachedConnections,
            PreferredHttpVersion = CurlHttpVersions.Http3
        };
        /// <summary>Gets the public HTTP client used by direct file streams and external services.</summary>
        public static HttpClient SharedHttpClient { get; private set; } = CreateHttpClient(s_httpClientHandler);
#else
        /// <summary>Shares proxy settings with the account-scoped transports.</summary>
        private static readonly SocketsHttpHandler s_httpClientHandler = CreateHandler(null);

        /// <summary>Gets the transport for downloads without an account cookie container.</summary>
        public static HttpClient SharedHttpClient { get; private set; } = CreateHttpClient(s_httpClientHandler);

        /// <summary>Creates an independent HTTP channel with the cookie scope supplied by OnlineSessions.</summary>
        /// <param name="cookies">Account scope, or null for public resources.</param>
        /// <returns>The platform transport used by the original MajdataNet client.</returns>
        private static SocketsHttpHandler CreateHandler(CookieContainer? cookies)
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                ConnectTimeout = HttpConnectTimeout,
                MaxConnectionsPerServer = HttpMaxCachedConnections,
                UseCookies = cookies != null
            };
            if (cookies != null)
            {
                handler.CookieContainer = cookies;
                handler.UseProxy = s_httpClientHandler.UseProxy;
                handler.Proxy = s_httpClientHandler.Proxy;
            }
            return handler;
        }
#endif

        /// <summary>Gets the registry of independent MajdataNET sessions.</summary>
        public static OnlineSessions Online { get; private set; } = CreateOnlineSessions();

        /// <summary>Creates an empty registry borrowing the game's libcurl transport.</summary>
        /// <returns>A disposable set of independent endpoint sessions.</returns>
        internal static OnlineSessions CreateOnlineSessions()
        {
#if GODOT_SYSTEM_HTTP
            return new OnlineSessions(CreateHandler);
#else
            return new OnlineSessions(s_httpClientHandler.CreateSessionHandler);
#endif
        }

        /// <summary>Creates an HTTP channel with the game identity and an optional game timeout.</summary>
        /// <param name="handler">The transport used by this client.</param>
        /// <param name="disposeHandler">Whether this client owns the handler.</param>
        /// <param name="useGameTimeout">Whether to apply <see cref="HttpTimeout"/> or keep the framework default for diagnostics.</param>
        /// <returns>A client using the platform-specific <see cref="UserAgent"/>.</returns>
        /// <exception cref="ArgumentNullException">The handler is null.</exception>
        /// <exception cref="FormatException">The configured user agent is not a valid HTTP User-Agent value.</exception>
        internal static HttpClient CreateHttpClient(HttpMessageHandler handler, bool disposeHandler = true, bool useGameTimeout = true)
        {
            var client = new HttpClient(handler, disposeHandler);
            if (useGameTimeout)
            {
                client.Timeout = HttpTimeout;
            }
            client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            return client;
        }

        /// <summary>Gets the user settings stored in settings.json, which are meant to follow the player.</summary>
        public static UserSetting UserSettings { get; private set; } = new();
        /// <summary>Gets the system settings stored in system-settings.json, which describe this device and stay local.</summary>
        public static SystemSetting SystemSettings { get; private set; } = new();
        public static RuntimeConfig RuntimeConfig { get; private set; } = new();
        public static ApiEndpoint[] ApiEndpoints { get; private set; } = Array.Empty<ApiEndpoint>();

        /// <summary>Gets where <see cref="UserSettings"/> came from and where the next save writes them.</summary>
        internal static UserSettingSource ActiveUserSettingSource { get; private set; } = UserSettingSource.Local;
        /// <summary>Gets the account that owns <see cref="UserSettings"/>, or null while the local copy is in use.</summary>
        internal static ApiEndpoint? UserSettingOwner { get; private set; }

#if !GODOT
        public static CancellationToken GlobalCT
        {
            get { return s_globalCTS.Token; }
        }

#endif
        public static JsonSerializerSettings UserJsonReaderOption { get; } = new()
        {
            Formatting = Formatting.Indented,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            ContractResolver = new SettingContractResolver(),
            Converters =
            {
                new StringEnumConverter()
            }
        };

        /// <summary>The reader options of the settings documents, which keep date-like strings such as passwords as they were written.</summary>
        private static readonly JsonSerializerSettings s_settingsDocumentOption = new()
        {
            DateParseHandling = DateParseHandling.None
        };

        /// <summary>The user settings file name inside <see cref="RootDirectory"/>.</summary>
        private const string UserSettingsFileName = "settings.json";
        /// <summary>The system settings file name inside <see cref="RootDirectory"/>.</summary>
        private const string SystemSettingsFileName = "system-settings.json";
        /// <summary>The suffix of the temporary sibling a settings file is written to before it replaces the live file.</summary>
        private const string SettingsTempSuffix = ".tmp";
        /// <summary>The name of <see cref="RuntimeDirectory"/> inside <see cref="PersistentDirectory"/>, and of the legacy runtime directory inside <see cref="CacheDirectory"/>.</summary>
        private const string RuntimeDirectoryName = "Runtime";
        /// <summary>The legacy runtime configuration file name inside <see cref="RuntimeDirectory"/>, imported into the runtime database.</summary>
        private const string RuntimeConfigFileName = "config.json";
        /// <summary>The legacy machine description file name inside <see cref="RootDirectory"/>, imported into <see cref="OnlineOptions.Machine"/>.</summary>
        private const string MachineDescriptionFileName = "machine_description.json";
        /// <summary>The JSON path of <see cref="OnlineOptions.Machine"/> inside system-settings.json.</summary>
        private const string MachineSettingPath = nameof(SystemSetting.Network) + "." + nameof(NetworkOptions.Online) + "." + nameof(OnlineOptions.Machine);
        /// <summary>The current runtime log file name inside <see cref="LogsDirectory"/>.</summary>
        private const string LogFileName = "MajPlayRuntime.log";
        /// <summary>The rotated previous runtime log file name inside <see cref="LogsDirectory"/>.</summary>
        private const string OldLogFileName = "MajPlayRuntime.log.old";
        /// <summary>The content type requested for JSON files created on a provider.</summary>
        private const string JsonMimeType = "application/json";

        #region Init core
        [ThreadStatic]
        private static Random? s_randomizer;
#if !GODOT
        private static readonly CancellationTokenSource s_globalCTS = new();
#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Records that environment initialization must wait for the Android permission response.</summary>
        private static bool s_deferAndroidInitialization;
#endif


        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ChangedSynchronizationContext()
        {
#if !UNITY_EDITOR
            SynchronizationContext.SetSynchronizationContext(new UniTaskSynchronizationContext());
#endif
        }
        /// <summary>Initializes the environment before scene services can read its directories or settings.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void Init()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            s_deferAndroidInitialization = AndroidStorageStartup.SupportsLegacyStorage(AndroidRuntime.SdkVersion, AndroidRuntime.TargetSdkVersion)
                && !AndroidStorageStartup.HasPermissions();
            if (s_deferAndroidInitialization)
            {
                return;
            }
#endif
            InitCore();
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Suspends the loaded first scene before Awake while legacy storage permissions are requested.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InitAndroidStorage()
        {
            if (s_deferAndroidInitialization)
            {
                s_deferAndroidInitialization = false;
                AndroidStorageStartup.Begin(InitCore, AndroidStorageStartup.RequestPermissionsAsync);
            }
        }
#endif

        /// <summary>Initializes paths and dependent services after the Android permission decision is available.</summary>
        private static void InitCore()
        {
            InitPath();
            InitDirectories();
            InitLogger();
            MajDebugSimaiLogger.Install();
            MigrateLegacyRuntimeDirectory();
            InitRuntimeEnvironment();
            InitSettings();
            ReadiOSNativeSettings();
            InitNetwork();
            InitRuntimeConfig();
            InitOnlineEndpoints();
            InitOthers();
        }

        /// <summary>Resolves the platform's root, persistent, streaming assets, and cache directories, creating the writable roots.</summary>
        /// <remarks>
        /// Only Unity application paths are combined with <see cref="Path"/>; every child of a resolved handle is
        /// created or found through that handle so the layout survives a provider-backed root.
        /// </remarks>
        /// <exception cref="NotImplementedException">The current platform has no application path layout.</exception>
        /// <exception cref="UnauthorizedAccessException">Creating a writable root was denied.</exception>
        /// <exception cref="IOException">Resolving or creating a writable root failed.</exception>
        private static void InitPath()
        {
#if UNITY_STANDALONE || UNITY_EDITOR
            RootDirectory = FileSystem.Directory.Open(Path.Combine(Application.dataPath, ".."));
            PersistentDirectory = RootDirectory;
            AssetsDirectory = FileSystem.Directory.Open(Application.streamingAssetsPath);
            CacheDirectory = RootDirectory.CreateDirectory("Cache");
#elif UNITY_ANDROID
            // The persistent directory stays native whatever the root is, so native libraries always have a filename to open.
            PersistentDirectory = FileSystem.Directory.Open(Application.persistentDataPath);
            if (AndroidStorageStartup.SupportsLegacyStorage(AndroidRuntime.SdkVersion, AndroidRuntime.TargetSdkVersion)
                && AndroidStorageStartup.HasPermissions())
            {
                // Permission requests finish before this step, so every dependent handle uses the final root.
                const string legacyRootPath = "/sdcard/Documents/MajdataPlay";
                RootDirectory = FileSystem.Directory.Create(legacyRootPath);
                if (RootDirectory.FindFile(".nomedia") is null)
                {
                    try
                    {
                        RootDirectory.CreateFile(".nomedia");
                        MajDebug.LogDebug("Created .nomedia flag file");
                    }
                    catch (Exception e)
                    {
                        MajDebug.LogError("Failed to create .nomedia flag file");
                        MajDebug.LogException(e);
                    }
                }
                else
                {
                    MajDebug.LogDebug(".nomedia flag file exists");
                }
                AssetsDirectory = FileSystem.Directory.Open(Path.Combine(legacyRootPath, "ExtStreamingAssets"));
            }
            else
            {
                RootDirectory = PersistentDirectory;
                AssetsDirectory = FileSystem.Directory.Open(Path.Combine(Application.persistentDataPath, "ExtStreamingAssets"));
            }
            CacheDirectory = FileSystem.Directory.Create(Application.temporaryCachePath);
#elif UNITY_IOS
            PersistentDirectory = FileSystem.Directory.Open(Application.persistentDataPath);
            RootDirectory = PersistentDirectory;
            AssetsDirectory = FileSystem.Directory.Open(Path.Combine(Application.persistentDataPath, "ExtStreamingAssets"));
            CacheDirectory = FileSystem.Directory.Create(Application.temporaryCachePath);
#else
            throw new NotImplementedException();
#endif
            MajDebug.LogInfo(nameof(MajEnv), $"[Path]Root      : {RootDirectory.Location}");
            MajDebug.LogInfo(nameof(MajEnv), $"[Path]Persistent: {PersistentDirectory.Location}");
            MajDebug.LogInfo(nameof(MajEnv), $"[Path]Assets    : {AssetsDirectory.Location}");
            MajDebug.LogInfo(nameof(MajEnv), $"[Path]Cache     : {CacheDirectory.Location}");
        }
        /// <summary>Creates the writable application directories through their parent handles, leaving missing streaming assets untouched.</summary>
        /// <exception cref="UnauthorizedAccessException">Creating an application directory was denied.</exception>
        /// <exception cref="NotSupportedException">The root's backend cannot create directories.</exception>
        /// <exception cref="IOException">A file occupies an application directory name or creation failed.</exception>
        private static void InitDirectories()
        {
            RuntimeDirectory = PersistentDirectory.CreateDirectory(RuntimeDirectoryName);
            CacheDirectory.CreateDirectory("Net");
            TempDirectory = CacheDirectory.CreateDirectory("Temp");
            ChartDirectory = RootDirectory.CreateDirectory("MaiCharts");
            SkinDirectory = RootDirectory.CreateDirectory("Skins");
            LogsDirectory = RootDirectory.CreateDirectory("Logs");
            RecordOutputsDirectory = RootDirectory.CreateDirectory("RecordOutputs");
        }
#endif
        /// <summary>Rotates the previous runtime log and directs log output to a new log file in <see cref="LogsDirectory"/>.</summary>
        /// <exception cref="UnauthorizedAccessException">Rotating or creating the log file was denied.</exception>
        /// <exception cref="NotSupportedException">The log directory's backend cannot rename or create files.</exception>
        /// <exception cref="IOException">The log file could not be rotated, created, or opened.</exception>
        private static void InitLogger()
        {
            LogsDirectory.FindFile(OldLogFileName)?.Delete();
            LogsDirectory.FindFile(LogFileName)?.Rename(OldLogFileName);
            LogPath = LogsDirectory.CreateFile(LogFileName, "text/plain");
            // The facade's append stream keeps the file readable by other processes while the game runs.
            var fileWriter = new StreamWriter(FileSystem.File.OpenWrite(LogPath.Location, append: true), Encoding.UTF8);
            fileWriter.AutoFlush = true;

            MajDebug.SetLogWriter(fileWriter);
        }
#if !GODOT
        /// <summary>
        /// Moves the runtime data left in the legacy <c>{CacheDirectory}/Runtime</c> directory into <see cref="RuntimeDirectory"/>,
        /// then deletes the legacy directory.
        /// </summary>
        /// <remarks>
        /// Entries already present in <see cref="RuntimeDirectory"/> are kept and the legacy copies discarded. A failure is
        /// logged and leaves the legacy directory in place, so the next startup retries the remaining entries.
        /// </remarks>
        private static void MigrateLegacyRuntimeDirectory()
        {
            try
            {
                var legacyDirectory = CacheDirectory.FindDirectory(RuntimeDirectoryName);
                if (legacyDirectory is null)
                {
                    return;
                }

                MergeDirectory(legacyDirectory, RuntimeDirectory);
                legacyDirectory.Delete(recursive: true);
                MajDebug.LogInfo(nameof(MajEnv), $"Migrated the legacy runtime directory \"{legacyDirectory.Location}\" to \"{RuntimeDirectory.Location}\"");
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(MajEnv), "Failed to migrate the legacy runtime directory");
                MajDebug.LogException(e);
            }
        }
        /// <summary>Copies every file and subdirectory of a directory into another, keeping entries the destination already has.</summary>
        /// <param name="source">The existing directory whose contents are copied.</param>
        /// <param name="destination">The existing directory receiving the contents.</param>
        /// <exception cref="DirectoryNotFoundException">The source or destination directory does not exist.</exception>
        /// <exception cref="UnauthorizedAccessException">Enumerating, creating, or copying an entry was denied.</exception>
        /// <exception cref="NotSupportedException">A backend cannot create directories or files.</exception>
        /// <exception cref="IOException">Enumerating, creating, or copying an entry failed, or an entry kind conflicts.</exception>
        private static void MergeDirectory(StorageDirectory source, StorageDirectory destination)
        {
            foreach (var entry in source.EnumerateEntries())
            {
                if (entry.IsDirectory)
                {
                    var sourceChild = new StorageDirectory(source.FileSystem, entry.Location);
                    MergeDirectory(sourceChild, destination.CreateDirectory(entry.Name));
                }
                else if (destination.FindEntry(entry.Name) is null)
                {
                    new StorageFile(source.FileSystem, entry.Location).CopyTo(destination, entry.Name);
                }
            }
        }
        /// <summary>Configures the shared HTTP and thread defaults, registers the save and quit handlers and logs the startup check.</summary>
        private static void InitRuntimeEnvironment()
        {
            SharedHttpClient.Timeout = HttpTimeout;
            MainThread.Priority = THREAD_PRIORITY_MAIN;

            IsLowMemoryDevice = SystemInfo.systemMemorySize < 4096;

            UnityWebRequestFactory.Timeout = HttpTimeout;
            UnityWebRequestFactory.UserAgent = UserAgent;

            GameManager.OnAppQuit += OnApplicationQuit;
            GameManager.OnSave += OnSave;

            LogStartupCheck();
            LogiOSNativeSettings();

#if !UNITY_EDITOR
            if(MainThread.Name is not null)
            {
                MainThread.Name = "MajdataPlay MainThread";
            }
#endif
        }
#endif
        /// <summary>Logs the device, the process and the version of this session.</summary>
        private static void LogStartupCheck()
        {
            var s = "\n";
            s += $"################ MajdataPlay Startup Check ################\n";
            s += $"     OS       : {SystemInfo.operatingSystem}\n";
            s += $"     Model    : {SystemInfo.deviceModel} - {SystemInfo.deviceType}\n";
            s += $"     Processor: {SystemInfo.processorType}\n";
            s += $"     Memory   : {SystemInfo.systemMemorySize} MB\n";
#if GODOT
            // Godot does not report the size of the graphics memory.
            s += $"     Graphices: {SystemInfo.graphicsDeviceName} - {SystemInfo.graphicsDeviceType}\n";
#else
            s +=
                $"     Graphices: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB) - {SystemInfo.graphicsDeviceType}\n";
#endif
            s += $"################     Startup Check  End    ################";
            MajDebug.LogInfo(s);
#if GODOT
            MajDebug.LogInfo($"PID: {Environment.ProcessId}");
#else
            MajDebug.LogInfo($"PID: {MajEnv.GameProcess.Id}");
#endif
            MajDebug.LogInfo($"Version: {MajInstances.GameVersion}");
        }
        /// <summary>Logs the settings of the iOS settings app with masked credentials. Other systems have none.</summary>
        private static void LogiOSNativeSettings()
        {
            // Check iOS Native Settings
#if UNITY_IOS || GODOT_IOS
            static string MaskSetting(string? value)
            {
                return string.IsNullOrEmpty(value) ? "<empty>" : "***";
            }
            MajDebug.LogInfo($"""

                             ===== Majdata iOS Settings Debug =====
    
                             Inited:           {IOSNativeSettings.Inited}
                             AppVersion:       {IOSNativeSettings.AppVersion}

                             Online:           {IOSNativeSettings.Online}

                             DebugLogLevel:    {IOSNativeSettings.DebugLogLevel}
                             DebugNoCache:     {IOSNativeSettings.DebugNoCache}
                             DebugNoteFolding: {IOSNativeSettings.DebugNoteFolding}

                             MajnetEnabled:    {IOSNativeSettings.MajnetEnabled}
                             MajnetApi:        {IOSNativeSettings.MajnetApi}
                             MajnetUsername:   {MaskSetting(IOSNativeSettings.MajnetUsername)}
                             MajnetPassword:   {MaskSetting(IOSNativeSettings.MajnetPassword)}
                             MajnetAutoLogin:  {IOSNativeSettings.MajnetAutoLogin}

                             CustomEnabled:    {IOSNativeSettings.CustomEnabled}
                             CustomName:       {IOSNativeSettings.CustomName}
                             CustomApi:        {IOSNativeSettings.CustomApi}
                             CustomUsername:   {MaskSetting(IOSNativeSettings.CustomUsername)}
                             CustomPassword:   {MaskSetting(IOSNativeSettings.CustomPassword)}
                             CustomAutoLogin:  {IOSNativeSettings.CustomAutoLogin}

                             ===============================
                             """
                             );
#endif
        }
        /// <summary>
        /// Loads the user and system settings from <see cref="RootDirectory"/>, upgrading files written by older versions,
        /// backing up unreadable files and writing a missing file with the loaded settings.
        /// </summary>
        /// <remarks>
        /// An unreadable file falls back to the defaults of its settings. The system settings of an older settings.json
        /// are moved to system-settings.json, which is written at once; settings.json itself keeps its legacy layout until
        /// the next save. A legacy machine_description.json is imported into the system settings by
        /// <see cref="ImportLegacyMachineDescription"/>.
        /// </remarks>
        /// <exception cref="UnauthorizedAccessException">Reading or creating a settings file was denied.</exception>
        /// <exception cref="IOException">A settings file could not be read, created, or written.</exception>
        private static void InitSettings()
        {
            var serializer = JsonSerializer.CreateDefault(UserJsonReaderOption);
            var userFile = RootDirectory.FindFile(UserSettingsFileName);
            var systemFile = RootDirectory.FindFile(SystemSettingsFileName);
            var userDocument = ReadSettingsDocument(userFile, UserSettingsFileName);
            var systemDocument = ReadSettingsDocument(systemFile, SystemSettingsFileName);
            try
            {
                SettingMigration.Migrate(userDocument, systemDocument, serializer);
            }
            catch (JsonException e)
            {
                // Only legacy values of settings.json are converted, so system-settings.json is read again without them.
                MajDebug.LogError(nameof(MajEnv), $"Failed to upgrade {UserSettingsFileName}\nException: {e}");
                BackUpSettingsFile(userFile, UserSettingsFileName);
                userDocument = new JObject();
                systemDocument = ReadSettingsDocument(systemFile, SystemSettingsFileName);
                SettingMigration.Migrate(userDocument, systemDocument, serializer);
            }

            UserSettings = ReadSettings<UserSetting>(userDocument, serializer, userFile, UserSettingsFileName);
            // Before system-settings.json exists, its settings can only come from an older settings.json.
            var sourceFile = systemFile ?? userFile;
            var sourceName = systemFile is not null ? SystemSettingsFileName : UserSettingsFileName;
            SystemSettings = ReadSettings<SystemSetting>(systemDocument, serializer, sourceFile, sourceName);
            UserSettingsPath = userFile ?? CreateSettingsFile(UserSettingsFileName, UserSettings);
            SystemSettingsPath = systemFile ?? CreateSettingsFile(SystemSettingsFileName, SystemSettings);

#if UNITY_STANDALONE
            var inputDevice = SystemSettings.IO.InputDevice;
            inputDevice.ButtonRing.PollingRateMs = Math.Max(0, inputDevice.ButtonRing.PollingRateMs);
            inputDevice.TouchPanel.PollingRateMs = Math.Max(0, inputDevice.TouchPanel.PollingRateMs);
            inputDevice.ButtonRing.DebounceThresholdMs = Math.Max(0, inputDevice.ButtonRing.DebounceThresholdMs);
            inputDevice.TouchPanel.DebounceThresholdMs = Math.Max(0, inputDevice.TouchPanel.DebounceThresholdMs);
#endif
            SanitizeUserSettings(UserSettings);
            ImportLegacyMachineDescription(systemDocument);

            MajDebug.MinLogLevel = SystemSettings.Debug.DebugLevel;
        }

        /// <summary>Imports a legacy machine_description.json into <see cref="OnlineOptions.Machine"/> of <see cref="SystemSettings"/>.</summary>
        /// <remarks>
        /// The file is only imported while system-settings.json holds no machine description, which the current layout
        /// always writes. The imported settings are written to system-settings.json at once and the file is renamed to
        /// machine_description.json.bak, so system-settings.json stays the only source afterwards. An unreadable file is
        /// logged and left in place, and the default machine description is kept.
        /// </remarks>
        /// <param name="systemDocument">The upgraded document of system-settings.json that <see cref="SystemSettings"/> was read from.</param>
        /// <exception cref="UnauthorizedAccessException">Reading the file or writing system-settings.json was denied.</exception>
        /// <exception cref="IOException">The file could not be read, or system-settings.json could not be written.</exception>
        private static void ImportLegacyMachineDescription(JObject systemDocument)
        {
            var legacyFile = RootDirectory.FindFile(MachineDescriptionFileName);
            if (legacyFile is null || systemDocument.SelectToken(MachineSettingPath) is not null)
            {
                return;
            }
            var json = legacyFile.ReadAllText();
            if (!Serializer.Json.TryDeserialize(json, out MachineInfo? machine, out var e, UserJsonReaderOption) || machine is null)
            {
                MajDebug.LogError(nameof(MajEnv), $"Failed to read the machine description from {MachineDescriptionFileName}\nException: {e}");
                return;
            }
            SystemSettings.Network.Online.Machine = machine;
            SystemSettingsPath = WriteSettingsFile(SystemSettingsFileName, Serializer.Json.Serialize(SystemSettings, UserJsonReaderOption));
            BackupLegacyMachineDescription(legacyFile);
        }

        /// <summary>Renames an imported legacy machine_description.json to machine_description.json.bak, replacing an older backup.</summary>
        /// <param name="legacyFile">The imported legacy machine description file.</param>
        /// <remarks>A failure is logged only; system-settings.json already holds the machine description, so the file is no longer read.</remarks>
        private static void BackupLegacyMachineDescription(StorageFile legacyFile)
        {
            try
            {
                var backupName = MachineDescriptionFileName + ".bak";
                RootDirectory.FindFile(backupName)?.Delete();
                legacyFile.Rename(backupName);
                MajDebug.LogInfo(nameof(MajEnv), $"Migrated the machine description from {MachineDescriptionFileName} to {SystemSettingsFileName}, old file backed up.");
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(MajEnv), $"Failed to back up the legacy machine description file: {e.Message}");
            }
        }

        /// <summary>Reads the JSON document of a settings file, backing up a file that does not hold a JSON object.</summary>
        /// <param name="file">The settings file, or null when it does not exist.</param>
        /// <param name="fileName">The name of the settings file.</param>
        /// <returns>The root object of the file; empty when the file does not exist or is unreadable.</returns>
        /// <exception cref="UnauthorizedAccessException">Reading the file was denied.</exception>
        /// <exception cref="IOException">The file could not be read.</exception>
        private static JObject ReadSettingsDocument(StorageFile? file, string fileName)
        {
            if (file is null)
            {
                return new JObject();
            }
            Exception? error = null;
            try
            {
                var document = ParseSettingsDocument(file.ReadAllText(), fileName);
                if (document is not null)
                {
                    return document;
                }
            }
            catch (JsonException e)
            {
                error = e;
            }
            MajDebug.LogError(nameof(MajEnv), $"Failed to read settings from {fileName}\nException: {error}");
            BackUpSettingsFile(file, fileName);
            return new JObject();
        }

        /// <summary>Deserializes the document of a settings file, backing up the file it came from when it cannot be read.</summary>
        /// <typeparam name="T">The settings type of the document.</typeparam>
        /// <param name="document">The upgraded root object of the document.</param>
        /// <param name="serializer">The serializer configured like <see cref="UserJsonReaderOption"/>.</param>
        /// <param name="source">The file the document was read from, or null when it was not read from a file.</param>
        /// <param name="sourceName">The name of <paramref name="source"/>.</param>
        /// <returns>The settings, or defaults when the document holds a value that cannot be read.</returns>
        private static T ReadSettings<T>(JObject document, JsonSerializer serializer, StorageFile? source, string sourceName) where T : class, new()
        {
            try
            {
                return document.ToObject<T>(serializer) ?? new T();
            }
            catch (JsonException e)
            {
                MajDebug.LogError(nameof(MajEnv), $"Failed to read {typeof(T).Name} from {sourceName}\nException: {e}");
                BackUpSettingsFile(source, sourceName);
                return new T();
            }
        }

        /// <summary>Copies a settings file next to itself under the first free <c>.bak</c> name, keeping older backups.</summary>
        /// <param name="file">The settings file, or null when there is nothing to back up.</param>
        /// <param name="fileName">The name of the settings file.</param>
        private static void BackUpSettingsFile(StorageFile? file, string fileName)
        {
            if (file is null)
            {
                return;
            }
            var bakFileName = $"{fileName}.bak";
            while (RootDirectory.FindFile(bakFileName) is not null)
            {
                bakFileName = $"{bakFileName}.bak";
            }

            try
            {
                file.CopyTo(RootDirectory, bakFileName, overwrite: true);
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(MajEnv), $"Failed to back up {fileName}: {e.Message}");
            }
        }

        /// <summary>Creates a settings file in <see cref="RootDirectory"/> holding the given settings.</summary>
        /// <param name="name">The settings file name.</param>
        /// <param name="settings">The settings to write.</param>
        /// <returns>The created file.</returns>
        /// <exception cref="UnauthorizedAccessException">Creating or writing the file was denied.</exception>
        /// <exception cref="IOException">The file could not be created or written.</exception>
        private static StorageFile CreateSettingsFile(string name, object settings)
        {
            return WriteSettingsFile(name, Serializer.Json.Serialize(settings, UserJsonReaderOption));
        }

        /// <summary>Parses the text of a settings file into its JSON document.</summary>
        /// <param name="json">The text of the settings file.</param>
        /// <param name="fileName">The settings file name, used in error messages.</param>
        /// <returns>The root object, or null when the text is empty or the JSON literal null.</returns>
        /// <exception cref="JsonException">The text is not a JSON object.</exception>
        private static JObject? ParseSettingsDocument(string json, string fileName)
        {
            var document = Serializer.Json.Deserialize<JToken>(json, s_settingsDocumentOption);
            if (document is null || document.Type == JTokenType.Null)
            {
                return null;
            }
            if (document is not JObject root)
            {
                throw new JsonSerializationException($"{fileName} holds a {document.Type} instead of an object");
            }
            return root;
        }

        /// <summary>Deserializes the texts of settings.json and system-settings.json, upgrading documents written by older versions to the current layouts first.</summary>
        /// <remarks>The legacy keys are migrated by <see cref="SettingMigration"/>; the files themselves are rewritten by the next save.</remarks>
        /// <param name="userJson">The text of settings.json, or null when the file does not exist.</param>
        /// <param name="systemJson">The text of system-settings.json, or null when the file does not exist.</param>
        /// <returns>
        /// The user and system settings; defaults for a file that does not exist, and null for a text that is empty or
        /// the JSON literal null.
        /// </returns>
        /// <exception cref="JsonException">A text is not a JSON object, or holds a value that cannot be read.</exception>
        public static (UserSetting? User, SystemSetting? System) DeserializeSettings(string? userJson, string? systemJson)
        {
            var userDocument = userJson is null ? new JObject() : ParseSettingsDocument(userJson, UserSettingsFileName);
            var systemDocument = systemJson is null ? new JObject() : ParseSettingsDocument(systemJson, SystemSettingsFileName);
            // CreateDefault matches the serializer JsonConvert uses, so the documents read like the file texts.
            var serializer = JsonSerializer.CreateDefault(UserJsonReaderOption);
            SettingMigration.Migrate(userDocument ?? new JObject(), systemDocument ?? new JObject(), serializer);
            return (userDocument?.ToObject<UserSetting>(serializer), systemDocument?.ToObject<SystemSetting>(serializer));
        }
#if !GODOT || GODOT_IOS
        private static void ReadiOSNativeSettings()
        {
#if UNITY_IOS || GODOT_IOS
            if (IOSNativeSettings.DebugNoCache)
            {
                TryDeleteDirectory(CacheDirectory.FindDirectory("Net"));
                TryDeleteDirectory(CacheDirectory.FindDirectory("View"));
                TryDeleteDirectory(CacheDirectory.FindDirectory(ObjectStore.DirectoryName));
                MajDebug.LogInfo($"[MajEnv][Init]iOS setting 'no_cache' is enabled. Cleared cache folders: Net, View, {ObjectStore.DirectoryName}.");
            }
            else
            {
                MajDebug.LogInfo("[MajEnv][Init]iOS setting 'no_cache' is disabled.");
            }
            if (Enum.TryParse<LogLevel>(IOSNativeSettings.DebugLogLevel, false, out var logLevel))
            {
                SystemSettings.Debug.DebugLevel = logLevel;
            }

            SystemSettings.Common.NoteFolding = IOSNativeSettings.DebugNoteFolding;
            SystemSettings.Network.Online.Enable = IOSNativeSettings.Online;

            MajDebug.MinLogLevel = SystemSettings.Debug.DebugLevel;
#endif
        }
#endif
        private static void InitNetwork()
        {
            if(SystemSettings.Network.Proxy.Enable)
            {
                if(!string.IsNullOrEmpty(SystemSettings.Network.Proxy.Url))
                {
                    if(!Uri.TryCreate(SystemSettings.Network.Proxy.Url, UriKind.Absolute, out var proxyUri))
                    {
                        MajDebug.LogError("Invalid proxy URL.");
                        return;
                    }
                    switch (proxyUri.Scheme)
                    {
                        case "http":
                        case "https":
                            break;
                        default:
                            MajDebug.LogError($"Unsupported proxy scheme: {proxyUri.Scheme}");
                            return;
                    }
                    var proxy = new WebProxy(proxyUri);
                    if(!string.IsNullOrEmpty(proxyUri.UserInfo))
                    {
                        var parts = proxyUri.UserInfo.Split(":", 2);
                        var username = parts[0];
                        var password = parts.Length > 1 ? parts[1] : string.Empty;

                        if(!string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(password))
                        {
                            proxy.Credentials = new NetworkCredential(username, password);
                        }
                        else
                        {
                            MajDebug.LogWarning("Invalid proxy credentials.");
                        }
                    }
                    s_httpClientHandler.Proxy = proxy;
                }
            }
            else
            {
                s_httpClientHandler.UseProxy = false;
                //_httpClientHandler.Proxy = null;
            }
        }
        private static void InitOnlineEndpoints()
        {
#if !GODOT
            UnityWebRequest.ClearCookieCache();
#endif
            using (var buffer = new PooledList<ApiEndpoint>())
            {
                using var apiEndpoints = new PooledList<ApiEndpoint>();
                apiEndpoints.AddRange(SystemSettings.Network.Online.ApiEndpoints.AsSpan());

#if (UNITY_IOS || GODOT_IOS) && !UNITY_EDITOR
                if (IOSNativeSettings.MajnetEnabled)
                {
                    var apiUri = default(Uri);
                    var isValid = Uri.TryCreate(IOSNativeSettings.MajnetApi, UriKind.Absolute, out apiUri);

                    if (isValid)
                    {
                        var i = apiEndpoints.AsSpan().FindIndex(x => x.Url.OriginalString == IOSNativeSettings.MajnetApi);
                        if(i != -1)
                        {
                            apiEndpoints.RemoveAt(i);
                        }
                        apiEndpoints.Add(new ApiEndpoint()
                        {
                            Name = "MajdataNET",
                            Url = apiUri!,
                            Username = IOSNativeSettings.MajnetUsername,
                            Password = IOSNativeSettings.MajnetPassword,
                            AutoLogin = IOSNativeSettings.MajnetAutoLogin,
                        });
                    }
                    else
                    {
                        MajDebug.LogWarning($"[iOSNativeSettings]Invalid uri: {IOSNativeSettings.MajnetApi}, ignored.");
                    }
                }
                if (IOSNativeSettings.CustomEnabled)
                {
                    var apiUri = default(Uri);
                    var isValid = Uri.TryCreate(IOSNativeSettings.CustomApi, UriKind.Absolute, out apiUri);

                    if (isValid)
                    {
                        apiEndpoints.Add(new ApiEndpoint()
                        {
                            Name = IOSNativeSettings.CustomName ?? "Custom Api",
                            Url = apiUri!,
                            Username = IOSNativeSettings.CustomUsername,
                            Password = IOSNativeSettings.CustomPassword,
                            AutoLogin = IOSNativeSettings.CustomAutoLogin,
                        });
                    }
                    else
                    {
                        MajDebug.LogWarning($"[iOSNativeSettings]Invalid uri: {IOSNativeSettings.MajnetApi}, ignored.");
                    }
                }
#endif
                for (var i = 0; i < apiEndpoints.Count; i++)
                {
                    var apiEndpoint = apiEndpoints[i];
                    var uri = apiEndpoint.Url;
                    if (uri is null || string.IsNullOrEmpty(apiEndpoint.Name))
                    {
                        continue;
                    }

                    var isHttpRoot = uri.IsAbsoluteUri
                        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
                    var hasCleanRoot = isHttpRoot && uri.UserInfo.Length == 0
                        && uri.Query.Length == 0 && uri.Fragment.Length == 0;
                    if (!hasCleanRoot)
                    {
                        MajDebug.LogWarning("Network", "[Online] Ignored an invalid API root. Use an HTTP or HTTPS directory without credentials, query or fragment.");
                        continue;
                    }
                    if (uri.OriginalString.LastOrDefault() != '/')
                    {
                        apiEndpoint = new()
                        {
                            Name = apiEndpoint.Name,
                            Url = new Uri(uri.OriginalString + "/"),
                            Username = apiEndpoint.Username,
                            Password = apiEndpoint.Password,
                            AutoLogin = apiEndpoint.AutoLogin,
                        };
                    }

                    buffer.Add(apiEndpoint);
                }

                Online.Reset();
                ApiEndpoints = buffer.GroupBy(x => x.Url)
                                     .Select(x => x.FirstOrDefault())
                                     .Where(x => x is not null)
                                     .ToArray();
            }
        }
        /// <summary>Loads <see cref="RuntimeConfig"/> from the runtime database, importing a legacy config.json the first time.</summary>
        /// <remarks>
        /// An unreadable stored configuration is replaced by defaults in memory and overwritten by the next save. An
        /// imported config.json is renamed to config.json.bak, so the database stays the only source afterwards.
        /// </remarks>
        /// <exception cref="UnauthorizedAccessException">Creating the runtime database file or reading config.json was denied.</exception>
        /// <exception cref="IOException">Creating the runtime database file or reading config.json failed.</exception>
        /// <exception cref="SQLiteException">The runtime database could not be opened, queried or written.</exception>
        private static void InitRuntimeConfig()
        {
            var database = MajDatabase.Runtime;
            // Creating the table also adds the columns of fields introduced after the table was first created.
            database.Write(static connection => connection.CreateTable<ListConfigRecord>());
            ListConfigRecord? record;
            try
            {
                record = database.Read(static connection => connection.Find<ListConfigRecord>(ListConfigRecord.SingletonId));
            }
            catch (Exception e) when (e is FormatException or SQLiteException)
            {
                // A value that cannot be converted back, such as a malformed GUID, is reset by the next save.
                MajDebug.LogError(nameof(MajEnv), $"Failed to read runtime config from {MajDatabase.RuntimeDatabaseFileName}\nException: {e}");
                RuntimeConfig = new();
                return;
            }
            if (record is not null)
            {
                RuntimeConfig = record.ToRuntimeConfig();
                return;
            }

            var legacyFile = RuntimeDirectory.FindFile(RuntimeConfigFileName);
            RuntimeConfig = legacyFile is null
                ? new()
                : DeserializeLegacyRuntimeConfig(legacyFile);
            WriteRuntimeConfig(database, RuntimeConfig);
            if (legacyFile is not null)
            {
                BackupLegacyRuntimeConfig(legacyFile);
            }
        }
        /// <summary>Deserializes a legacy config.json, falling back to defaults when it cannot be read.</summary>
        /// <param name="legacyFile">The legacy configuration file.</param>
        /// <returns>The stored configuration, or a default configuration when the document is unreadable.</returns>
        /// <exception cref="UnauthorizedAccessException">Reading the file was denied.</exception>
        /// <exception cref="IOException">Reading the file failed.</exception>
        private static RuntimeConfig DeserializeLegacyRuntimeConfig(StorageFile legacyFile)
        {
            var json = legacyFile.ReadAllText();
            if (!Serializer.Json.TryDeserialize(json, out RuntimeConfig? config, out var e, UserJsonReaderOption) || config is null)
            {
                MajDebug.LogError(nameof(MajEnv), $"Failed to read runtime config from {legacyFile.Location}\nException: {e}");
                return new();
            }
            return config;
        }
        /// <summary>Renames an imported legacy config.json to config.json.bak, replacing an older backup.</summary>
        /// <param name="legacyFile">The imported legacy configuration file.</param>
        /// <remarks>A failure is logged only; the database already holds the configuration, so the file is no longer read.</remarks>
        private static void BackupLegacyRuntimeConfig(StorageFile legacyFile)
        {
            try
            {
                var backupName = RuntimeConfigFileName + ".bak";
                RuntimeDirectory.FindFile(backupName)?.Delete();
                legacyFile.Rename(backupName);
                MajDebug.LogInfo(nameof(MajEnv), "Migrated the runtime config from config.json to the runtime database, old file backed up.");
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(MajEnv), $"Failed to back up the legacy runtime config file: {e.Message}");
            }
        }
        /// <summary>Stores the persisted fields of a runtime configuration, replacing the previously stored ones.</summary>
        /// <param name="database">The runtime database.</param>
        /// <param name="config">The runtime configuration to store.</param>
        /// <remarks>The table is created when missing, so a save never depends on <see cref="InitRuntimeConfig"/> having run.</remarks>
        /// <exception cref="ObjectDisposedException">The runtime database has been closed.</exception>
        /// <exception cref="SQLiteException">The configuration could not be written.</exception>
        private static void WriteRuntimeConfig(MajDatabaseHandle database, RuntimeConfig config)
        {
            var record = ListConfigRecord.FromRuntimeConfig(config);
            database.Write(connection =>
            {
                connection.CreateTable<ListConfigRecord>();
                connection.InsertOrReplace(record);
            });
        }
        private static void InitOthers()
        {

        }
        #endregion

#if !GODOT || GODOT_IOS
        /// <summary>Attempts to remove an optional cache directory and logs deletion failures.</summary>
        /// <param name="directory">The cache directory, or null when it is absent.</param>
        private static void TryDeleteDirectory(StorageDirectory? directory)
        {
            if (directory is null || !directory.Exists)
            {
                return;
            }

            try
            {
                directory.Delete(recursive: true);
            }
            catch (Exception e)
            {
                MajDebug.LogWarning($"Failed to clear cache folder: {directory.Location}");
                MajDebug.LogException(e);
            }
        }

#endif
#if !GODOT
        private static void OnApplicationQuit(object? sender, EventArgs? e)
        {
            GameManager.OnAppQuit -= OnApplicationQuit;
            GameManager.OnSave -= OnSave;
            // The final save only queued its upload, so give it a bounded chance to reach the account before the process ends.
            UserSettingSync.FlushOnQuit();
            s_globalCTS.Cancel();
            Online.Dispose();
            SharedHttpClient.Dispose();
#if UNITY_STANDALONE_WIN
            WinHidManager.QuitThisBs();
#elif UNITY_STANDALONE_OSX
            MacHidManager.QuitThisBs();
#endif
        }
#endif
        private static void OnSave(object? sender, EventArgs? e)
        {
            //var listConfig = RuntimeConfig.List;
            //listConfig.SelectedSongIndex = SongStorage.WorkingCollection.Index;
            //listConfig.SelectedDir = SongStorage.CollectionIndex;

            var systemJson = Serializer.Json.Serialize(SystemSettings, UserJsonReaderOption);

            // system-settings.json describes this device, so it stays local whatever copy the user settings come from.
            // It is written first: settings.json may still hold the legacy system settings until it is rewritten.
            SystemSettingsPath = WriteSettingsFile(SystemSettingsFileName, systemJson);

            switch (ActiveUserSettingSource)
            {
                case UserSettingSource.Remote:
                    // The account owns the settings, so the local file keeps the content of the last local session.
                    UserSettingSync.QueuePush(SerializeUserSettings());
                    break;
                case UserSettingSource.Local:
                    UserSettingsPath = WriteSettingsFile(UserSettingsFileName, Serializer.Json.Serialize(UserSettings, UserJsonReaderOption));
                    break;
                case UserSettingSource.Switching:
                    // A switch owns both copies until it completes, so a save during it must not pick a destination.
                    break;
            }

            WriteRuntimeConfig(MajDatabase.Runtime, RuntimeConfig);

            MajDebug.FlushLog();
        }

        /// <summary>Writes a settings file through a temporary sibling so an interrupted save never leaves a truncated file.</summary>
        /// <param name="name">The settings file name inside <see cref="RootDirectory"/>.</param>
        /// <param name="text">The UTF-8 text to write without a byte order mark.</param>
        /// <returns>The live settings file holding <paramref name="text"/>.</returns>
        /// <remarks>
        /// The text is written to <c>name.tmp</c>, flushed to the disk, and only then made the live file in one backend
        /// operation. A local backend replaces an existing file atomically, so a reader always sees either the previous
        /// document or the new one, never a partially written file. A provider backend without atomic replacement streams
        /// the text into the live file instead, which can still leave partial content there. A failed write leaves the live
        /// file untouched and removes the temporary file.
        /// </remarks>
        /// <exception cref="UnauthorizedAccessException">Creating, writing, or replacing the file was denied.</exception>
        /// <exception cref="NotSupportedException">The backend cannot create, move, or replace the file.</exception>
        /// <exception cref="IOException">The file could not be created, written, or replaced.</exception>
        private static StorageFile WriteSettingsFile(string name, string text)
        {
            var tempName = name + SettingsTempSuffix;
            // A temporary file left behind by an interrupted save never holds the live settings.
            RootDirectory.FindFile(tempName)?.Delete();
            var temp = RootDirectory.CreateFile(tempName, JsonMimeType);
            try
            {
                WriteText(temp, text);
                var live = RootDirectory.FindFile(name);
                if (live is null)
                {
                    return FileSystem.File.Move(temp.Location, RootDirectory.Location, name);
                }
                return FileSystem.File.Replace(temp.Location, live.Location);
            }
            catch
            {
                TryDeleteFile(temp);
                throw;
            }
        }

        /// <summary>Deletes a temporary file whose content was abandoned, logging instead of rethrowing a failure.</summary>
        /// <param name="file">The temporary file to delete; an already missing file is ignored.</param>
        private static void TryDeleteFile(StorageFile file)
        {
            try
            {
                file.Delete();
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(MajEnv), $"Failed to delete the temporary file {file.Location}: {e.Message}");
            }
        }

        /// <summary>Replaces an existing configuration file's content through one storage output stream.</summary>
        /// <param name="file">The existing configuration file on any backend.</param>
        /// <param name="text">The UTF-8 text to write without a byte order mark.</param>
        /// <exception cref="UnauthorizedAccessException">Writing the configuration was denied.</exception>
        /// <exception cref="FileNotFoundException">The provider configuration file no longer exists.</exception>
        /// <exception cref="IOException">The configuration could not be opened or written.</exception>
        private static void WriteText(StorageFile file, string text)
        {
            using var stream = FileSystem.File.OpenWrite(file.Location, overwrite: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(text);
            writer.Flush();
            // The text must reach the disk before the replacement publishes it, so a power loss cannot publish an empty file.
            if (stream is FileStream fileStream)
            {
                fileStream.Flush(flushToDisk: true);
            }
        }

        /// <summary>Gets the endpoint that stores the user settings of an account.</summary>
        /// <returns>
        /// The first configured endpoint, or null when none is configured. Only that endpoint exchanges user settings, so
        /// the mirrors of a server never receive them.
        /// </returns>
        internal static ApiEndpoint? GetUserSettingEndpoint()
        {
            return ApiEndpoints is { Length: > 0 } endpoints ? endpoints[0] : null;
        }

        /// <summary>Changes where saves write the user settings without replacing the settings in memory.</summary>
        /// <param name="source">The copy the settings came from.</param>
        /// <param name="owner">The account owning the settings while <paramref name="source"/> is remote.</param>
        internal static void SetUserSettingSource(UserSettingSource source, ApiEndpoint? owner)
        {
            ActiveUserSettingSource = source;
            UserSettingOwner = owner;
        }

        /// <summary>Replaces the user settings in memory and points saves at the copy they came from.</summary>
        /// <param name="settings">The user settings to use.</param>
        /// <param name="source">The copy the settings came from.</param>
        /// <param name="owner">The account owning the settings while <paramref name="source"/> is remote.</param>
        /// <returns>A task that completes when the loaded sound effects and skin reflect the new settings.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="settings"/> is null.</exception>
        internal static async UniTask ApplyUserSettingsAsync(UserSetting settings, UserSettingSource source, ApiEndpoint? owner)
        {
            if (settings is null)
            {
                throw new ArgumentNullException(nameof(settings));
            }
#if GODOT
            if (Godot.OS.GetThreadCallerId() != Godot.OS.GetMainThreadId())
            {
                await UniTask.SwitchToSynchronizationContext(GodotPlayer.PlayerSession.MainThread);
            }
#else
            await UniTask.SwitchToMainThread();
#endif
            SanitizeUserSettings(settings);
            UserSettings = settings;
            SetUserSettingSource(source, owner);

            var audio = MajInstances.AudioManager;
            if (audio != null)
            {
                audio.ReadVolumeFromSettings();
            }
            var skins = MajInstances.SkinManager;
            if (skins != null)
            {
                await skins.ApplySkinFromSettingsAsync(settings.Display.Skin);
            }
        }

        /// <summary>Returns to the local user settings after an account is left, so the account copy never reaches settings.json.</summary>
        /// <returns>A task that completes when the local settings are active again.</returns>
        internal static UniTask RestoreLocalUserSettingsAsync()
        {
            return ApplyUserSettingsAsync(ReadLocalUserSettings(), UserSettingSource.Local, null);
        }

        /// <summary>Serializes the user settings in the layout the game stores.</summary>
        /// <returns>
        /// The settings document, which holds the user categories only. The categories describing the device live in
        /// system-settings.json and therefore never appear in it.
        /// </returns>
        internal static string SerializeUserSettings()
        {
            return Serializer.Json.Serialize(UserSettings, UserJsonReaderOption);
        }

        /// <summary>Reads a user settings document of an account, upgrading the layout of older versions first.</summary>
        /// <param name="json">The document text received from the account.</param>
        /// <param name="settings">The settings the document holds, or null when it holds none.</param>
        /// <returns>Whether the document holds settings, holds none, or cannot be read.</returns>
        internal static UserSettingReadResult ReadUserSettings(string json, out UserSetting? settings)
        {
            settings = null;
            if (string.IsNullOrWhiteSpace(json) || IsEmptySettingsDocument(json))
            {
                return UserSettingReadResult.Empty;
            }
            try
            {
                // The document of an account holds user settings only, so the system document stays empty.
                var (user, _) = DeserializeSettings(json, null);
                if (user is null)
                {
                    return UserSettingReadResult.Empty;
                }
                settings = user;
                return UserSettingReadResult.Ok;
            }
            catch (Exception e)
            {
                MajDebug.LogError(nameof(MajEnv), $"Failed to read the user settings of the account\nException: {e}");
                return UserSettingReadResult.Invalid;
            }
        }

        /// <summary>Checks whether a document holds no settings, which distinguishes an unused account from default settings.</summary>
        /// <param name="json">The document text.</param>
        /// <returns>True when the text is empty, the JSON literal null, or an object without members.</returns>
        private static bool IsEmptySettingsDocument(string json)
        {
            try
            {
                var document = Serializer.Json.Deserialize<JToken>(json, s_settingsDocumentOption);
                if (document is null || document.Type == JTokenType.Null)
                {
                    return true;
                }
                return document is JObject root && !root.HasValues;
            }
            catch (JsonException)
            {
                // Unreadable text is reported by the caller as an invalid document.
                return false;
            }
        }

        /// <summary>Reads the user settings from settings.json without creating or writing the file.</summary>
        /// <returns>The stored settings, defaults when the file holds none, and defaults when it cannot be read.</returns>
        private static UserSetting ReadLocalUserSettings()
        {
            var file = RootDirectory.FindFile(UserSettingsFileName);
            if (file is null)
            {
                return new UserSetting();
            }
            if (ReadUserSettings(file.ReadAllText(), out var settings) is UserSettingReadResult.Ok && settings is not null)
            {
                return settings;
            }
            MajDebug.LogWarning(nameof(MajEnv), $"Failed to read {UserSettingsFileName} after leaving the account; the local defaults are used.");
            return new UserSetting();
        }

        /// <summary>Keeps the values of the user settings that the game can only use within a range.</summary>
        /// <param name="settings">The user settings to correct in place.</param>
        private static void SanitizeUserSettings(UserSetting settings)
        {
            settings.Judge.InnerJudgeDistance = settings.Judge.InnerJudgeDistance.Clamp(0, 1);
            settings.Judge.OuterJudgeDistance = settings.Judge.OuterJudgeDistance.Clamp(0, 1);
        }

        /// <summary>Represents the single row holding the persisted <see cref="ListConfig"/> fields in the runtime database.</summary>
        /// <remarks>Only the fields that config.json persisted are stored; the session-only fields keep their defaults.</remarks>
        [Table("ListConfig")]
        private sealed class ListConfigRecord
        {
            /// <summary>The primary key of the only row of the table.</summary>
            public const int SingletonId = 0;

            /// <summary>Gets or sets the row identifier, which is always <see cref="SingletonId"/>.</summary>
            [PrimaryKey]
            public int Id { get; set; } = SingletonId;
            /// <summary>Gets or sets the identifier of the selected chart collection.</summary>
            public Guid SelectedDirGuid { get; set; } = Guid.Empty;
            /// <summary>Gets or sets the <see cref="ISongDetail.Id"/> of the selected chart, or null when the column was never written.</summary>
            public string? SelectedSongId { get; set; } = string.Empty;
            /// <summary>Gets or sets the selected difficulty.</summary>
            public ChartLevel SelectedDiff { get; set; } = ChartLevel.Easy;

            /// <summary>Creates a row from the persisted fields of a runtime configuration.</summary>
            /// <param name="config">The runtime configuration to store.</param>
            /// <returns>The row holding the persisted fields.</returns>
            public static ListConfigRecord FromRuntimeConfig(RuntimeConfig config)
            {
                var list = config.List;
                return new ListConfigRecord
                {
                    SelectedDirGuid = list.SelectedDirGuid,
                    SelectedSongId = list.SelectedSongId,
                    SelectedDiff = list.SelectedDiff,
                };
            }

            /// <summary>Creates a runtime configuration from the stored fields, leaving the session-only fields at their defaults.</summary>
            /// <returns>The runtime configuration.</returns>
            public RuntimeConfig ToRuntimeConfig()
            {
                return new RuntimeConfig
                {
                    List = new ListConfig
                    {
                        SelectedDirGuid = SelectedDirGuid,
                        SelectedSongId = SelectedSongId ?? string.Empty,
                        SelectedDiff = SelectedDiff,
                    },
                };
            }
        }
    }
}
