#nullable enable
namespace UnityEngine
{
    /// <summary>Android-only entry point for the existing generated Java library.</summary>
    public static class Application
    {
        /// <summary>This compatibility assembly is included in Android exports only.</summary>
        public static RuntimePlatform platform => RuntimePlatform.Android;
    }
}
