#if UNITY_ANDROID
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;
using MajdataPlay.Platform.Android;
using MajdataPlay.Platform.Android.Runtime;
using MajdataPlay.Platform.Android.Runtime.Bindings.Android.Provider;
using MajdataPlay.Platform.Android.Runtime.Bindings.Net.Majdata.Majdataplay;
using System;
using System.IO;
using JavaUri = MajdataPlay.Platform.Android.Runtime.Bindings.Android.Net.Uri;

#nullable enable
namespace MajdataPlay.Import
{
    /// <summary>Copies archives offered by any Android content provider to local storage.</summary>
    internal static class AndroidContentArchive
    {
        /// <summary>Matches the success code of FileIOKit.java.</summary>
        private const int CopySucceeded = 0;

        /// <summary>Copies one archive into a local directory under the name reported by its provider.</summary>
        /// <param name="contentUri">The content URI that this app was granted read access to.</param>
        /// <param name="destination">The existing local directory receiving the copy.</param>
        /// <returns>The local path of the copy.</returns>
        /// <exception cref="IOException">The URI is invalid, or the provider or the local storage failed.</exception>
        /// <exception cref="JavaInvocationException">The provider denied access.</exception>
        /// <exception cref="PlatformNotSupportedException">Execution is outside an Android player.</exception>
        public static string CopyTo(string contentUri, StorageDirectory destination)
        {
            using var uri = JavaUri.Parse(contentUri)
                ?? throw new IOException("The archive URI is invalid.");
            var name = ArchiveFileName.FromDisplayName(GetDisplayName(uri));
            var path = Path.Combine(destination.Location, name);
            var result = FileIOKit.CopyContentToFile(uri, path);
            if (result != CopySucceeded)
            {
                throw new IOException($"Copying the opened archive failed with code {result}.");
            }
            return path;
        }

        /// <summary>Asks a provider for the display name of a file.</summary>
        /// <param name="uri">The content URI of the file.</param>
        /// <returns>The display name, or the last URI segment when the provider reports none.</returns>
        private static string? GetDisplayName(JavaUri uri)
        {
            try
            {
                using var activity = AndroidRuntime.CurrentActivity;
                using var resolver = activity.GetContentResolver();
                var column = OpenableColumns.DisplayName;
                using var cursor = resolver?.Query(uri, new[] { column! }, null, null, null);
                if (cursor is not null)
                {
                    try
                    {
                        var index = cursor.GetColumnIndex(column);
                        if (index >= 0 && cursor.MoveToFirst())
                        {
                            var name = cursor.GetString(index);
                            if (!string.IsNullOrEmpty(name))
                            {
                                return name;
                            }
                        }
                    }
                    finally
                    {
                        cursor.Close();
                    }
                }
            }
            catch (Exception e)
            {
                // The name is only cosmetic; the copy reports an unreadable source itself.
                using var javaException = e as JavaInvocationException;
                MajDebug.LogWarning(nameof(ChartImporter), $"Cannot query the archive name: {e.Message}");
            }
            return uri.GetLastPathSegment();
        }
    }
}
#endif
