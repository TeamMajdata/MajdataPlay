#nullable enable
using System;

namespace MajdataPlay.IO
{
    /// <summary>
    /// Registers an Android USB controller profile from its vendor folder: the assembly names a factory type, which
    /// <see cref="AndroidUsbProfileRegistry"/> instantiates when the controller feature is first enabled. Profiles are
    /// ordered by ascending <see cref="Priority"/>, then by their ordinal identifier. The factory type must implement
    /// <see cref="IAndroidUsbControllerProfileFactory"/> and carry a preserved parameterless constructor, so IL2CPP
    /// stripping keeps it although nothing references it directly.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
#if UNITY_5_3_OR_NEWER
    [UnityEngine.Scripting.Preserve]
#endif
    internal sealed class AndroidUsbProfileAttribute : Attribute
    {
        /// <summary>Registers a profile factory.</summary>
        /// <param name="factoryType">The factory type, implementing <see cref="IAndroidUsbControllerProfileFactory"/>.</param>
        /// <param name="priority">The matching priority; lower values are matched first.</param>
        /// <exception cref="ArgumentNullException"><paramref name="factoryType"/> is null.</exception>
        public AndroidUsbProfileAttribute(Type factoryType, int priority)
        {
            FactoryType = factoryType ?? throw new ArgumentNullException(nameof(factoryType));
            Priority = priority;
        }

        /// <summary>Gets the factory type.</summary>
        public Type FactoryType { get; }
        /// <summary>Gets the matching priority; lower values are matched first.</summary>
        public int Priority { get; }
    }
}
