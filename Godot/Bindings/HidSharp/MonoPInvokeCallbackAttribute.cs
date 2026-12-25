#nullable enable
using System;

namespace AOT
{
    /// <summary>Retains the delegate metadata on HidSharp callbacks outside Unity's IL2CPP host.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class MonoPInvokeCallbackAttribute : Attribute
    {
        /// <summary>Gets the unmanaged callback delegate type.</summary>
        internal Type DelegateType { get; }

        /// <summary>Records the signature supplied by HidSharp.</summary>
        /// <param name="delegateType">Callback delegate type.</param>
        internal MonoPInvokeCallbackAttribute(Type delegateType)
        {
            DelegateType = delegateType;
        }
    }
}

// WinHidManager imports this namespace without using any of its types.
namespace UnityEngine.XR
{
}
