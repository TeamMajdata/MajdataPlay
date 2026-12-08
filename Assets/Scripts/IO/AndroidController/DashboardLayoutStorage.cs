#nullable enable
using System;
using System.Text;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO.Storage;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Persists the phone dashboard's versioned layout and draft document under the persistent data directory. Java owns
    /// the document's format; Unity loads it into the session at start and saves every change Java reports, writing a
    /// temporary sibling first and then replacing the live file, so an interrupted save never leaves a truncated layout.
    /// </summary>
    internal sealed class DashboardLayoutStorage
    {
        /// <summary>The directory name inside the persistent data directory.</summary>
        public const string DirectoryName = "AndroidController";
        /// <summary>The layout document file name.</summary>
        public const string FileName = "dashboard-layout.json";
        /// <summary>The suffix of the temporary sibling written before the live file is replaced.</summary>
        private const string TempSuffix = ".tmp";
        /// <summary>The MIME type of the layout document.</summary>
        private const string JsonMimeType = "application/json";

        /// <summary>The persistent data directory.</summary>
        private readonly StorageDirectory _root;

        /// <summary>Creates the storage.</summary>
        /// <param name="root">The persistent data directory that holds <see cref="DirectoryName"/>.</param>
        /// <exception cref="ArgumentNullException"><paramref name="root"/> is null.</exception>
        public DashboardLayoutStorage(StorageDirectory root)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
        }

        /// <summary>Reads the saved layout document.</summary>
        /// <returns>The document, or null when none was saved or it cannot be read.</returns>
        public string? Load()
        {
            try
            {
                var file = _root.FindDirectory(DirectoryName)?.FindFile(FileName);
                if (file is null)
                {
                    return null;
                }
                var text = file.ReadAllText(Encoding.UTF8);
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(DashboardLayoutStorage), "Dashboard layout unreadable, using the default: " + e.Message);
                return null;
            }
        }

        /// <summary>Saves a layout document through a temporary sibling.</summary>
        /// <param name="json">The document to save.</param>
        /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
        /// <exception cref="UnauthorizedAccessException">Creating, writing or replacing the file was denied.</exception>
        /// <exception cref="NotSupportedException">The storage backend cannot create, move or replace the file.</exception>
        /// <exception cref="Exception">An I/O failure: the storage backend could not create, write or replace the file.</exception>
        public void Save(string json)
        {
            if (json is null)
            {
                throw new ArgumentNullException(nameof(json));
            }
            var directory = _root.FindDirectory(DirectoryName) ?? _root.CreateDirectory(DirectoryName);
            var tempName = FileName + TempSuffix;
            directory.FindFile(tempName)?.Delete();
            var temp = directory.CreateFile(tempName, JsonMimeType);
            try
            {
                temp.WriteAllText(json, new UTF8Encoding(false));
                var live = directory.FindFile(FileName);
                if (live is null)
                {
                    FileSystem.File.Move(temp.Location, directory.Location, FileName);
                }
                else
                {
                    FileSystem.File.Replace(temp.Location, live.Location);
                }
            }
            catch
            {
                try
                {
                    temp.Delete();
                }
                catch (Exception e)
                {
                    MajDebug.LogWarning(nameof(DashboardLayoutStorage), "Temporary layout file not deleted: " + e.Message);
                }
                throw;
            }
        }
    }
}
