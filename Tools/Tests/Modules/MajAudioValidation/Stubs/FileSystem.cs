namespace MajdataPlay.IO.Storage
{
    /// <summary>Test double for the game's storage, which only has to read whole local files here.</summary>
    internal static class FileSystem
    {
        /// <summary>Groups the file functions like the production class.</summary>
        internal static class File
        {
            /// <summary>References a local file.</summary>
            /// <param name="path">The path of the file.</param>
            /// <returns>The reference.</returns>
            internal static StoredFile Open(string path)
            {
                return new StoredFile(path);
            }
        }
    }
}
