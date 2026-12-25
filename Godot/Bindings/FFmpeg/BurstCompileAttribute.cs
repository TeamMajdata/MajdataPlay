#nullable enable
using System;

namespace Unity.Burst
{
    /// <summary>Marks the methods that use the managed .NET JIT in this build.</summary>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    internal sealed class BurstCompileAttribute : Attribute
    {
    }
}
