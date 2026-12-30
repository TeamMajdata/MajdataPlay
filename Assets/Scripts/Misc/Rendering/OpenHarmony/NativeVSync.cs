#if UNITY_OPENHARMONY && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.Rendering.OpenHarmony
{
    /// <summary>Declares the functions of the system library <c>libnative_vsync.so</c> that <see cref="RefreshRateKeeper"/> needs.</summary>
    internal static class NativeVSync
    {
        /// <summary>The base name of the library.</summary>
        private const string Library = "native_vsync";

        /// <summary>Receives a requested VSync signal on a thread of the system.</summary>
        /// <param name="timestamp">The time of the signal in nanoseconds.</param>
        /// <param name="data">The pointer that was passed with the request.</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void FrameCallback(long timestamp, IntPtr data);

        /// <summary>Creates a connection to the VSync signal.</summary>
        /// <param name="name">The ASCII name of the connection.</param>
        /// <param name="length">The length of the name.</param>
        /// <returns>The connection, or zero on failure.</returns>
        [DllImport(Library, EntryPoint = "OH_NativeVSync_Create", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr Create([MarshalAs(UnmanagedType.LPStr)] string name, uint length);

        /// <summary>Requests a callback at the next VSync signal.</summary>
        /// <param name="vsync">The connection.</param>
        /// <param name="callback">The callback, which must stay alive.</param>
        /// <param name="data">A pointer for the callback.</param>
        /// <returns>Zero on success.</returns>
        [DllImport(Library, EntryPoint = "OH_NativeVSync_RequestFrame", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int RequestFrame(IntPtr vsync, FrameCallback callback, IntPtr data);

        /// <summary>Tells the system which refresh rate the connection needs. Only exists since API version 20.</summary>
        /// <param name="vsync">The connection.</param>
        /// <param name="range">The rates.</param>
        /// <returns>Zero on success.</returns>
        [DllImport(Library, EntryPoint = "OH_NativeVSync_SetExpectedFrameRateRange", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int SetExpectedFrameRateRange(IntPtr vsync, in NativeVSyncRateRange range);
    }
}
#endif
