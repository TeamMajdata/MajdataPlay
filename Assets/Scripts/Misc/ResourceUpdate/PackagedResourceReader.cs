using System;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;
#if UNITY_OPENHARMONY && !UNITY_EDITOR
using System.IO;
using System.Threading;
using UnityEngine.Networking;
#endif

#nullable enable
namespace MajdataPlay.ResourceUpdate
{
    /// <summary>Reads packaged resources below one packaged root, reusing a single open archive for an Android APK.</summary>
    /// <remarks>
    /// Opening a jar location reads and indexes the entire APK, so reading files one by one repeats that work for every
    /// file. This reader opens the APK on its first read and keeps it until disposal. Native packaged roots are read file
    /// by file. A reader is not thread-safe; each extraction worker owns its own. OpenHarmony reads every file through
    /// UnityWebRequest instead, which only works on the Unity main thread.
    /// </remarks>
    internal sealed class PackagedResourceReader : IDisposable
    {
        /// <summary>The packaged root captured on the Unity main thread.</summary>
        private readonly string _rootLocation;

        /// <summary>Whether the packaged root is a jar location inside an APK.</summary>
        private readonly bool _isArchive;

        /// <summary>The open APK directory, or null until the first archive read succeeds in opening it.</summary>
        private ArchiveDirectoryReader? _archive;

        /// <summary>Initializes a reader without touching storage.</summary>
        /// <param name="rootLocation">The packaged root captured on the Unity main thread.</param>
        public PackagedResourceReader(string rootLocation)
        {
            _rootLocation = rootLocation;
            _isArchive = rootLocation.StartsWith("jar:", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Reads the complete bytes of one packaged resource.</summary>
        /// <param name="relativePath">The portable packaged resource path from a validated manifest.</param>
        /// <param name="data">Receives the packaged bytes, or an empty array after failure.</param>
        /// <returns>Whether the packaged bytes were read; failures are logged.</returns>
        public bool TryReadAllBytes(string relativePath, out byte[] data)
        {
            try
            {
#if UNITY_OPENHARMONY && !UNITY_EDITOR
                data = ReadWithWebRequest(PackagedResources.GetLocation(relativePath, _rootLocation));
#else
                if (_isArchive)
                {
                    _archive ??= FileSystem.Directory.OpenArchiveReader(_rootLocation);
                    data = _archive.ReadAllBytes(relativePath);
                }
                else
                {
                    data = FileSystem.File.Open(PackagedResources.GetLocation(relativePath, _rootLocation)).ReadAllBytes();
                }
#endif
                return true;
            }
            catch (Exception exception)
            {
                MajDebug.LogError(nameof(PackagedResourceReader),$"Failed to read packaged resource: {relativePath}\n{exception}");
                data = Array.Empty<byte>();
                return false;
            }
        }

#if UNITY_OPENHARMONY && !UNITY_EDITOR
        /// <summary>Reads one packaged file with a blocking web request on the Unity main thread.</summary>
        /// <param name="location">The packaged file location below Unity's streaming assets path.</param>
        /// <returns>The packaged bytes.</returns>
        /// <exception cref="IOException">The request failed.</exception>
        private static byte[] ReadWithWebRequest(string location)
        {
            using var request = UnityWebRequest.Get(location);
            var operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                Thread.Sleep(1);
            }
            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new IOException($"Cannot read packaged file '{location}': {request.error}");
            }
            return request.downloadHandler.data ?? Array.Empty<byte>();
        }
#endif

        /// <summary>Closes the APK when it was opened.</summary>
        public void Dispose()
        {
            _archive?.Dispose();
            _archive = null;
        }
    }
}
