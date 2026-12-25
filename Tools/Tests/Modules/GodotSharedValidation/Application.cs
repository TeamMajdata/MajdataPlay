#nullable enable
using Godot;

namespace UnityEngine
{
    /// <summary>Directs the original test fixture's temporary directories to the test runner output.</summary>
    internal static class Application
    {
        /// <summary>Gets the checkout assets that contain the original native decoder plugins.</summary>
        internal static string dataPath => (ProjectSettings.GlobalizePath("res://") + "../../../../Assets").SimplifyPath();

        /// <summary>Gets the writable directory reserved for the test runner.</summary>
        internal static string temporaryCachePath => ProjectSettings.GlobalizePath("res://.godot/fixtures");
    }
}
