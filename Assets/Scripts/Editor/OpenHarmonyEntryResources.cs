#if UNITY_OPENHARMONY // Only the Tuanjie editor with OpenHarmony as the active build target defines this
using System.IO;
using UnityEditor.Build;
using UnityEditor.OpenHarmony;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Editor
{
    /// <summary>Adds the shortcuts, their icons and the <c>.adx</c> file type to the generated OpenHarmony project.</summary>
    /// <remarks>
    /// The engine copies scripts and <c>module.json5</c> from <c>Assets/Plugins/OpenHarmony</c>, but no resources. The entry
    /// module needs them, because <c>module.json5</c> belongs to it and refers to the shortcuts.
    /// </remarks>
    internal sealed class OpenHarmonyEntryResources : IPostGenerateOpenHarmonyProject
    {
        /// <summary>The resources in the layout of the entry module; Unity ignores directories that end in a tilde.</summary>
        private const string SourceDirectory = "Assets/Plugins/OpenHarmony/EntryResources~";
        /// <summary>The name of the module that contains the player ability.</summary>
        private const string EntryModuleName = "entry";

        /// <summary>Gets the position among the callbacks, which does not matter here.</summary>
        public int callbackOrder => 0;

        /// <summary>Copies the resources before the project is built or exported.</summary>
        /// <param name="path">The directory of the engine's library module, which is next to the entry module.</param>
        /// <exception cref="BuildFailedException">The generated project has no entry module at the expected place.</exception>
        /// <exception cref="IOException">A resource could not be copied.</exception>
        public void OnPostGenerateOpenHarmonyProject(string path)
        {
            var projectDirectory = Path.GetDirectoryName(Path.GetFullPath(path).TrimEnd('/', '\\'))!;
            var moduleDirectory = Path.Combine(projectDirectory, EntryModuleName, "src", "main");
            if (!Directory.Exists(moduleDirectory))
            {
                throw new BuildFailedException($"The entry module was not found at {moduleDirectory}, the library module is {path}");
            }

            var targetDirectory = Path.Combine(moduleDirectory, "resources");
            foreach (var source in Directory.GetFiles(SourceDirectory, "*", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(source).StartsWith("."))
                {
                    // Files such as .DS_Store would stop the resource compiler.
                    continue;
                }
                var target = Path.Combine(targetDirectory, Path.GetRelativePath(SourceDirectory, source));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target, overwrite: true);
            }
            Debug.Log($"[{nameof(OpenHarmonyEntryResources)}]Copied the resources to {targetDirectory}");
        }
    }
}
#endif
