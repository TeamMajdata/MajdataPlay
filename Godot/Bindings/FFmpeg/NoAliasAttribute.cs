#nullable enable
using System;

namespace Unity.Burst
{
    /// <summary>Retains the non-overlap annotation on borrowed input buffers.</summary>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    internal sealed class NoAliasAttribute : Attribute
    {
    }
}
