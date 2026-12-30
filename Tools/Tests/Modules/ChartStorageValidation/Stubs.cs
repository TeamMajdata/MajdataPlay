#nullable enable
using MajdataPlay.IO.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay
{
    /// <summary>Supplies only the song metadata inspected by the production collection.</summary>
    public interface ISongDetail
    {
        /// <summary>Gets the persisted chart identity used to restore the list selection.</summary>
        string Id { get; }
        /// <summary>Gets the chart identity used by collection lookup.</summary>
        string Hash { get; }
        /// <summary>Gets whether the chart belongs to an online endpoint.</summary>
        bool IsOnline { get; }
        /// <summary>Gets the title used by sorting and filtering.</summary>
        string Title { get; }
        /// <summary>Gets the artist used by filtering.</summary>
        string Artist { get; }
        /// <summary>Gets the description used by filtering.</summary>
        string Description { get; }
        /// <summary>Gets the optional coauthors for keyword searches.</summary>
        ReadOnlySpan<string> CoauthorNames => [];
        /// <summary>Gets the optional tags for keyword searches.</summary>
        ReadOnlySpan<string> Tags => [];
        /// <summary>Gets the designers used by sorting and filtering.</summary>
        ReadOnlySpan<string> Designers { get; }
        /// <summary>Gets the difficulty labels used by sorting and filtering.</summary>
        ReadOnlySpan<string> Levels { get; }
        /// <summary>Gets the timestamp used by time ordering.</summary>
        DateTime Timestamp { get; }
    }

    /// <summary>Supplies the playlist model referenced by the production collection.</summary>
    public sealed class DanInfo
    {
        /// <summary>Gets the playlist display name.</summary>
        public string Name { get; init; } = null!;
        /// <summary>Gets the playlist description.</summary>
        public string Description { get; init; } = string.Empty;
        /// <summary>Gets the playlist chart hashes.</summary>
        public string[] SongHashs { get; init; } = null!;
        /// <summary>Gets whether this model is a playlist rather than a Dan.</summary>
        public bool IsPlayList { get; init; }
        /// <summary>Gets whether game-over is mandatory.</summary>
        public bool IsForceGameover { get; init; }
    }

    /// <summary>Supplies the sort/filter settings inspected by the production collection.</summary>
    public sealed class SongOrder
    {
        /// <summary>Gets the filter text.</summary>
        public string Keyword { get; set; } = string.Empty;
        /// <summary>Gets the sorting mode.</summary>
        public SortType SortBy { get; set; }
    }

    /// <summary>Supplies the root directory and offset unit read by settings storage.</summary>
    internal static class MajEnv
    {
        /// <summary>Gets or sets the case-owned settings directory.</summary>
        public static StorageDirectory RootDirectory { get; set; } = null!;
        /// <summary>Gets or sets the chart root consumed by production root scans.</summary>
        public static StorageDirectory ChartDirectory { get; set; } = null!;
        /// <summary>Gets or sets the ignored cache root.</summary>
        public static StorageDirectory CacheDirectory { get; set; } = null!;
        /// <summary>Gets the runtime data directory, kept below the case-owned cache root by this stub and created on demand like production initialization.</summary>
        public static StorageDirectory RuntimeDirectory
        {
            get
            {
                return CacheDirectory.CreateDirectory("Runtime");
            }
        }
        /// <summary>Gets the supported audio extensions used by the scanner.</summary>
        public static string[] SupportedAudioFormats { get; } = new[] { ".opus", ".mp3", ".ogg", ".aac", ".wav" };
        /// <summary>Gets the supported video extensions used by storage initialization.</summary>
        public static string[] SupportedVideoFormats { get; } = new[] { ".mp4" };
        /// <summary>Gets the runtime selection configuration.</summary>
        public static TestRuntimeConfig RuntimeConfig { get; } = new TestRuntimeConfig();
        /// <summary>Gets or sets the configured offline fixture endpoints.</summary>
        public static Net.ApiEndpoint[] ApiEndpoints { get; set; } = Array.Empty<Net.ApiEndpoint>();
        /// <summary>Gets the offline endpoint service.</summary>
        public static Net.Online Online { get; } = new();
        /// <summary>Gets the application token for the test process.</summary>
        public static CancellationToken GlobalCT => CancellationToken.None;
        /// <summary>Gets the fixture directory used for persistent files.</summary>
        public static StorageDirectory PersistentDirectory => RootDirectory;
        /// <summary>Gets the offline system settings.</summary>
        public static TestSettings SystemSettings { get; } = new();
        /// <summary>Gets the user settings for offset conversion.</summary>
        public static TestSettings UserSettings { get; } = new();
        /// <summary>Defines the production frame duration required for unit conversion.</summary>
        public const float FRAME_LENGTH_SEC = 1f / 60f;
    }

    /// <summary>Supplies the settings sections used by storage.</summary>
    internal sealed class TestSettings
    {
        /// <summary>Gets the network settings containing the online toggle.</summary>
        public TestSettings Network => this;
        /// <summary>Gets the online feature configuration.</summary>
        public TestOnlineSettings Online { get; } = new TestOnlineSettings();
        /// <summary>Gets the judgment settings.</summary>
        public TestJudgeSettings Judge { get; } = new TestJudgeSettings();
    }

    /// <summary>Supplies the offset unit configured for loaded chart settings.</summary>
    internal sealed class TestJudgeSettings
    {
        /// <summary>Gets the fixture's offset unit.</summary>
        public Settings.OffsetUnitOption OffsetUnit { get; } = Settings.OffsetUnitOption.Second;
    }

    /// <summary>Supplies the save event subscribed to by production settings storage.</summary>
    internal static class GameManager
    {
        /// <summary>Runs registered storage saves.</summary>
        public static event EventHandler? OnSave;
        /// <summary>Provides the quit event subscribed to by storage.</summary>
        public static event EventHandler? OnAppQuit;
        /// <summary>Closes subscribed storage resources at the end of the harness.</summary>
        public static void Quit()
        {
            OnAppQuit?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>Invokes the save event synchronously for deterministic assertions.</summary>
        public static void Save()
        {
            OnSave?.Invoke(null, EventArgs.Empty);
        }
    }
}

namespace MajdataPlay.Settings
{
    /// <summary>Supplies the offset units used by production settings storage.</summary>
    internal enum OffsetUnitOption
    {
        /// <summary>Expresses an offset in seconds.</summary>
        Second,
        /// <summary>Expresses an offset in frames.</summary>
        Frame
    }

    /// <summary>Supplies the serializable values accessed by production settings storage.</summary>
    internal sealed class ChartSetting
    {
        /// <summary>Gets the chart identity.</summary>
        public string Hash { get; init; } = string.Empty;
        /// <summary>Gets or sets the offset's unit.</summary>
        public OffsetUnitOption Unit { get; set; }
        /// <summary>Gets or sets the playback offset used to verify repeated saves.</summary>
        public float AudioOffset { get; set; }
    }
}

namespace MajdataPlay.Diagnostics
{
    /// <summary>Supplies the production storage's error sink without Unity logging.</summary>
    internal static partial class MajDebug
    {
        /// <summary>Writes a tagged storage error to the test log.</summary>
        /// <param name="tag">The source component.</param>
        /// <param name="message">The error detail.</param>
        public static void LogError(string tag, object? message)
        {
            LogError($"[{tag}] {message}");
        }

        /// <summary>Suppresses routine storage progress while scanning fixtures.</summary>
        /// <param name="tag">The source component.</param>
        /// <param name="message">The progress detail.</param>
        public static void LogInfo(string tag, object? message)
        {
        }

        /// <summary>Suppresses database diagnostics from fixture setup.</summary>
        /// <param name="tag">The source component.</param>
        /// <param name="message">The diagnostic detail.</param>
        public static void LogDebug(string tag, object? message)
        {
        }

        /// <summary>Reports malformed-data load errors to the validation output.</summary>
        /// <param name="message">The diagnostic context.</param>
        public static void LogError(object? message)
        {
            Console.WriteLine("DIAGNOSTIC " + (message?.ToString() ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault());
        }

        /// <summary>Reports a warning with its production category to the validation output.</summary>
        /// <param name="tag">The component reporting the warning.</param>
        /// <param name="message">The warning context.</param>
        public static void LogWarning(string tag, object? message)
        {
            LogWarning($"[{tag}] {message}");
        }

        /// <summary>Reports an exception with its production category to the validation output.</summary>
        /// <param name="tag">The component reporting the exception.</param>
        /// <param name="exception">The exception reported by storage.</param>
        public static void LogException(string tag, Exception? exception)
        {
            Console.WriteLine("EXCEPTION [" + tag + "] " + exception?.GetType().Name + ": " + exception?.Message);
        }

        /// <summary>Reports unexpected save errors to the validation output.</summary>
        /// <param name="exception">The exception reported by storage.</param>
        public static void LogException(Exception? exception)
        {
            Console.WriteLine("EXCEPTION " + exception?.GetType().Name + ": " + exception?.Message);
        }
    }
}

namespace MajdataPlay.Utils
{
    /// <summary>Supplies deterministic JSON operations at the production storage's serialization boundary.</summary>
    internal static class Serializer
    {
        /// <summary>Provides the narrow serialization surface used by chart settings storage.</summary>
        public static class Json
        {
            /// <summary>Encodes the provided values as JSON text.</summary>
            /// <typeparam name="T">The serializable model type.</typeparam>
            /// <param name="value">The model values to write.</param>
            /// <returns>The encoded JSON text.</returns>
            public static string Serialize<T>(T value)
            {
                return JsonSerializer.Serialize(value);
            }

            /// <summary>Reads JSON from a stream and reports parse failures as a result tuple.</summary>
            /// <typeparam name="T">The expected model type.</typeparam>
            /// <param name="stream">The caller-owned source stream.</param>
            /// <returns>The parse status, parsed value and optional error.</returns>
            public static async Task<(bool, T?, Exception?)> TryDeserializeAsync<T>(Stream stream)
            {
                try
                {
                    var value = await JsonSerializer.DeserializeAsync<T>(stream);
                    return (true, value, null);
                }
                catch (Exception exception)
                {
                    return (false, default, exception);
                }
            }

            /// <summary>Reads JSON text and reports parse failures as a result tuple.</summary>
            /// <typeparam name="T">The expected model type.</typeparam>
            /// <param name="text">The source JSON text.</param>
            /// <returns>The parse status, parsed value and optional error.</returns>
            public static Task<(bool, T?, Exception?)> TryDeserializeAsync<T>(string text)
            {
                try
                {
                    return Task.FromResult<(bool, T?, Exception?)>((true, JsonSerializer.Deserialize<T>(text), null));
                }
                catch (Exception exception)
                {
                    return Task.FromResult<(bool, T?, Exception?)>((false, default, exception));
                }
            }
        }
    }
}

namespace MajdataPlay.Numerics
{
    /// <summary>Supplies the collection's integer clamping boundary.</summary>
    internal static class NumericExtensions
    {
        /// <summary>Clamps the integer to the supplied inclusive bounds.</summary>
        /// <param name="value">The value to clamp.</param>
        /// <param name="minimum">The inclusive lower bound.</param>
        /// <param name="maximum">The inclusive upper bound.</param>
        /// <returns>The clamped integer.</returns>
        public static int Clamp(this int value, int minimum, int maximum)
        {
            return Math.Clamp(value, minimum, maximum);
        }
    }
}

namespace MajdataPlay.Extensions
{
    /// <summary>Supplies the collection utilities used by linked production source.</summary>
    internal static partial class CollectionExtensions
    {
        /// <summary>Checks whether an array contains no entries.</summary>
        /// <typeparam name="T">The element type.</typeparam>
        /// <param name="items">The array to inspect.</param>
        /// <returns>Whether the array is empty.</returns>
        public static bool IsEmpty<T>(this T[] items)
        {
            return items.Length == 0;
        }

        /// <summary>Finds the first array entry matching a predicate.</summary>
        /// <typeparam name="T">The element type.</typeparam>
        /// <param name="items">The array to search.</param>
        /// <param name="predicate">The condition evaluated for each entry.</param>
        /// <returns>The matching index, or minus one.</returns>
        public static int FindIndex<T>(this T[] items, Predicate<T> predicate)
        {
            return Array.FindIndex(items, predicate);
        }

        /// <summary>Checks whether a span contains an entry matching a predicate.</summary>
        /// <typeparam name="T">The element type.</typeparam>
        /// <param name="items">The span to search.</param>
        /// <param name="predicate">The condition evaluated for each entry.</param>
        /// <returns>Whether an entry matches.</returns>
        public static bool Any<T>(this ReadOnlySpan<T> items, Func<T, bool> predicate)
        {
            foreach (var item in items)
            {
                if (predicate(item))
                {
                    return true;
                }
            }
            return false;
        }
    }
}

namespace UnityEngine
{
    /// <summary>Provides the namespace imported by the collection without loading Unity assemblies.</summary>
    internal static class NamespaceMarker
    {
    }
}
