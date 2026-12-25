#nullable enable
using System;

namespace UnityEngine
{
    /// <summary>Marks the original graphics initialization hook for the engine host.</summary>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    internal sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        /// <summary>Accepts the engine's metadata argument.</summary>
        /// <param name="type">The original attribute argument.</param>
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType type)
        {
        }
    }
}
