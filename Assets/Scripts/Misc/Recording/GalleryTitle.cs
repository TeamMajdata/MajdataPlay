using System;

#nullable enable
namespace MajdataPlay.Recording
{
    /// <summary>Creates titles that the HarmonyOS gallery accepts.</summary>
    internal static class GalleryTitle
    {
        /// <summary>The characters that the gallery rejects in a title.</summary>
        private const string InvalidCharacters = "\\/:*?\"'`<>|{}[]";

        /// <summary>Removes the extension of a file name and replaces every rejected character by an underscore.</summary>
        /// <param name="fileName">The file name with its extension.</param>
        /// <returns>The title, as long as the file name without its extension.</returns>
        public static string FromFileName(string fileName)
        {
            // Path would treat rejected characters such as ':' as separators on some platforms.
            var extensionStart = fileName.LastIndexOf('.');
            var length = extensionStart < 0 ? fileName.Length : extensionStart;
            var characters = fileName.ToCharArray(0, length);
            for (var i = 0; i < characters.Length; i++)
            {
                if (InvalidCharacters.IndexOf(characters[i], StringComparison.Ordinal) >= 0)
                {
                    characters[i] = '_';
                }
            }
            return new string(characters);
        }
    }
}
