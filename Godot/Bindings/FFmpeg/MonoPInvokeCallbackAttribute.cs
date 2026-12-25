#nullable enable
using System;

namespace AOT
{
    /// <summary>Preserves the source callback signature when binding FFmpeg delegates.</summary>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    internal sealed class MonoPInvokeCallbackAttribute : Attribute
    {
        /// <summary>Accepts the engine's metadata argument.</summary>
        /// <param name="type">The original attribute argument.</param>
        public MonoPInvokeCallbackAttribute(Type type)
        {
        }
    }
}
