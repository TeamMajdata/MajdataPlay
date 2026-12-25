#nullable enable
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>
    /// Accepts the Unity inspector annotations on shared fields through using aliases. The converted scene host
    /// repeats their effect in its exported properties.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
    internal sealed class InspectorAttribute : Attribute
    {
        /// <summary>Accepts the arguments of any aliased annotation.</summary>
        /// <param name="arguments">The former name or the range of the source annotation.</param>
        public InspectorAttribute(params object[] arguments)
        {
        }
    }
}
