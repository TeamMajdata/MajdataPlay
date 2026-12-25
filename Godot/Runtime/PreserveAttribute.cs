#nullable enable
using System;

namespace UnityEngine.Scripting
{
    /// <summary>Accepts Unity's linker annotations on shared types. Godot preserves the host assembly by its project settings.</summary>
    public class PreserveAttribute : Attribute
    {
    }
}
