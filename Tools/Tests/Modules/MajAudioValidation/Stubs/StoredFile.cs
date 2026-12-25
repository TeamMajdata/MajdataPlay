using System.IO;
using System.Threading.Tasks;

namespace MajdataPlay.IO.Storage
{
    /// <summary>Test double for a file of the game's storage.</summary>
    internal sealed class StoredFile
    {
        /// <summary>The path of the file.</summary>
        private readonly string _path;

        /// <summary>References a local file.</summary>
        /// <param name="path">The path of the file.</param>
        internal StoredFile(string path)
        {
            _path = path;
        }

        /// <summary>Reads the file.</summary>
        /// <returns>Its bytes.</returns>
        /// <exception cref="IOException">The file cannot be read.</exception>
        internal byte[] ReadAllBytes()
        {
            return File.ReadAllBytes(_path);
        }

        /// <summary>Reads the file asynchronously.</summary>
        /// <returns>Its bytes.</returns>
        /// <exception cref="IOException">The file cannot be read.</exception>
        internal Task<byte[]> ReadAllBytesAsync()
        {
            return File.ReadAllBytesAsync(_path);
        }
    }
}
