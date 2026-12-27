#if UNITY_OPENHARMONY && !UNITY_EDITOR
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;
using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Recording.OpenHarmony
{
    /// <summary>Moves finished recordings into the gallery album that carries the name of the application.</summary>
    /// <remarks>
    /// The system asks the user before every save. The object behind the calls is <c>RecordingGallery.ets</c>, which the player
    /// ability registers on the UI thread; its names and states must stay equal to the ones here.
    /// </remarks>
    internal static class RecordingGallery
    {
        /// <summary>The name under which the player ability registers the object.</summary>
        private const string InstanceName = "MajdataPlayRecordingGallery";
        /// <summary>The state while the user decides or the video is being copied.</summary>
        private const string PendingState = "pending";
        /// <summary>The state after the video was copied.</summary>
        private const string SavedState = "saved";
        /// <summary>Sets how often the state is read, because every read waits for the UI thread.</summary>
        private const int PollIntervalMilliseconds = 250;

        /// <summary>Offers a recording to the gallery and deletes the original once the gallery holds a copy.</summary>
        /// <param name="directory">The directory that contains the recording.</param>
        /// <param name="fileName">The file name of the recording.</param>
        /// <returns>A task that never faults: a recording that the gallery did not take stays in the directory.</returns>
        /// <remarks>Call it on the Unity main thread, the only one that may call ArkTS.</remarks>
        public static async Task MoveToGalleryAsync(StorageDirectory directory, string fileName)
        {
            try
            {
                var file = directory.FindFile(fileName);
                if (file is null)
                {
                    MajDebug.LogError(nameof(RecordingGallery), $"The recording {fileName} does not exist");
                    return;
                }

                var state = await SaveAsync(file.Location, fileName);
                if (state != SavedState)
                {
                    MajDebug.LogWarning(nameof(RecordingGallery), $"The gallery did not take {fileName} ({state}), it stays in {directory.Location}");
                    return;
                }
                file.Delete();
                MajDebug.LogInfo(nameof(RecordingGallery), $"Moved {fileName} to the gallery");
            }
            catch (Exception error)
            {
                MajDebug.LogError(nameof(RecordingGallery), $"Cannot move {fileName} to the gallery, it stays in {directory.Location}: {error}");
            }
        }

        /// <summary>Starts a save on the UI thread and waits for its outcome.</summary>
        /// <param name="path">The full path of the recording.</param>
        /// <param name="fileName">The file name of the recording.</param>
        /// <returns>The final state.</returns>
        /// <exception cref="InvalidOperationException">Another recording is still being saved.</exception>
        private static async Task<string> SaveAsync(string path, string fileName)
        {
            var title = GalleryTitle.FromFileName(fileName);
            var extension = Path.GetExtension(fileName).TrimStart('.');
            var isStarted = OpenHarmonyJSClass.CallOnUIThread<bool>(InstanceName, "startSave", path, title, extension);
            if (!isStarted)
            {
                throw new InvalidOperationException("Another recording is still being saved.");
            }

            var state = PendingState;
            while (state == PendingState)
            {
                await Task.Delay(PollIntervalMilliseconds);
                state = OpenHarmonyJSClass.CallOnUIThread<string>(InstanceName, "getState");
            }
            return state;
        }
    }
}
#endif
