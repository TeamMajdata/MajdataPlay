using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Policy;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#nullable enable
namespace MajdataPlay.Settings
{
    internal static class ChartSettingStorage
    {
        static bool _isInited = false;

        readonly static Dictionary<string, ChartSetting> _storage = new(1024);
        /// <summary>Defines the chart-settings filename relative to the application storage root.</summary>
        private const string StorageFileName = "ChartSetting.db";
        /// <summary>Retains the directory and backend selected when chart settings initialize.</summary>
        private static StorageDirectory? s_storageDirectory;

        static SpinLock _lock = new();
        
        public static async ValueTask InitAsync()
        {
            if(_isInited)
            {
                return;
            }
            try
            {
                var storageDirectory = s_storageDirectory ??= MajEnv.RootDirectory;
                await UniTask.SwitchToThreadPool();
                GameManager.OnSave += OnSave;
                var storageFile = storageDirectory.FindFile(StorageFileName);
                if (storageFile is null)
                {
                    return;
                }
                using var fileStream = storageFile.OpenRead();
                var (isSuccess, data, exception) = await Serializer.Json.TryDeserializeAsync<ChartSetting[]>(fileStream);
                if (!isSuccess)
                {
                    var lastWriteTime = storageFile.Entry?.LastWriteTimeUtc;
                    var backupFile = storageFile.CopyTo(storageDirectory, $"{StorageFileName}.{DateTime.Now:yyyy-MM-dd-HH-mm-ss}.bak");
                    if (lastWriteTime is DateTime timestamp)
                    {
                        backupFile.SetLastWriteTime(timestamp);
                    }
                    MajDebug.LogError($"Failed to load chart settings\nPath: {storageFile.Location}\nException: {exception}");
                }
                else
                {
                    for (var i = 0; i < data.Length; i++)
                    {
                        var setting = data[i];
                        if(string.IsNullOrEmpty(setting.Hash) || _storage.TryGetValue(setting.Hash, out _))
                        {
                            continue;
                        }
                        if (setting.Unit != MajEnv.UserSettings.Judge.OffsetUnit)
                        {
                            if(setting.Unit == OffsetUnitOption.Second) // Second => Frame
                            {
                                setting.AudioOffset /= MajEnv.FRAME_LENGTH_SEC;
                            }
                            else if(setting.Unit == OffsetUnitOption.Frame) // Frame => Second
                            {
                                setting.AudioOffset *= MajEnv.FRAME_LENGTH_SEC;
                            }
                            setting.Unit = MajEnv.UserSettings.Judge.OffsetUnit;
                        }
                        _storage.Add(setting.Hash, setting);
                    }
                }
            }
            finally
            {
                _isInited = true;
            }
        }
        public static ChartSetting GetSetting(ISongDetail chartInfo)
        {
            return GetSetting(chartInfo.Hash);
        }

        /// <summary>Gets the settings for a chart, creating them on first use.</summary>
        /// <param name="hash">The chart hash used to store the settings.</param>
        /// <returns>The existing or newly created settings.</returns>
        /// <exception cref="ArgumentNullException">The chart hash is null.</exception>
        public static ChartSetting GetSetting(string hash)
        {
            return FindSetting(hash, createIfMissing: true)!;
        }

        /// <summary>Looks up a chart without adding an entry for every song the player previews.</summary>
        /// <param name="hash">The chart hash used by gameplay and the settings menu.</param>
        /// <param name="createIfMissing">Whether to add default settings for a previously unseen chart.</param>
        /// <returns>The chart settings, or null when no entry exists and creation was not requested.</returns>
        /// <exception cref="ArgumentNullException">The chart hash is null.</exception>
        internal static ChartSetting? FindSetting(string hash, bool createIfMissing = false)
        {
            ref var @lock = ref _lock;
            var isLocked = false;

            try
            {
                @lock.Enter(ref isLocked);

                if (!_storage.TryGetValue(hash, out var setting))
                {
                    if (!createIfMissing)
                    {
                        return null;
                    }
                    setting = new()
                    {
                        Hash = hash,
                        Unit = MajEnv.UserSettings.Judge.OffsetUnit
                    };
                    _storage.Add(hash, setting);
                }
                return setting;
            }
            finally
            {
                if(isLocked)
                {
                    @lock.Exit();
                }
            }
        }
        public static void ConvertUnitToFrame()
        {
            ref var @lock = ref _lock;
            var isLocked = false;
            try
            {
                @lock.Enter(ref isLocked);
                foreach(var setting in _storage.Values)
                {
                    if (setting.Unit != OffsetUnitOption.Frame)
                    {
                        setting.Unit = OffsetUnitOption.Frame;
                        setting.AudioOffset /= MajEnv.FRAME_LENGTH_SEC;
                    }
                }
            }
            finally
            {
                if (isLocked)
                {
                    @lock.Exit();
                }
            }
        }
        public static void ConvertUnitToSecond()
        {
            ref var @lock = ref _lock;
            var isLocked = false;
            try
            {
                @lock.Enter(ref isLocked);
                foreach(var setting in _storage.Values)
                {
                    if (setting.Unit != OffsetUnitOption.Second)
                    {
                        setting.Unit = OffsetUnitOption.Second;
                        setting.AudioOffset *= MajEnv.FRAME_LENGTH_SEC;
                    }
                }
            }
            finally
            {
                if (isLocked)
                {
                    @lock.Exit();
                }
            }
        }
        /// <summary>Writes the chart settings to disk now, without waiting for the next global save.</summary>
        public static void Save()
        {
            OnSave(null, null);
        }

        static void OnSave(object? sender, EventArgs? args)
        {
            if (!_isInited)
            {
                return;
            }
            ref var @lock = ref _lock;
            var isLocked = false;
            try
            {
                @lock.Enter(ref isLocked);
                var json = Serializer.Json.Serialize(_storage.Values);
                var storageDirectory = s_storageDirectory!;
                var storageFile = storageDirectory.FindFile(StorageFileName)
                    ?? storageDirectory.CreateFile(StorageFileName, "application/json");
                storageFile.WriteAllText(json);
            }
            catch(Exception e)
            {
                MajDebug.LogException(e);
            }
            finally
            {
                if (isLocked)
                {
                    @lock.Exit();
                }
            }
        }
    }
}
