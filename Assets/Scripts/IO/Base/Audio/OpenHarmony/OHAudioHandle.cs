#if UNITY_OPENHARMONY || UNITY_EDITOR
using System;
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Owns one object of the MajAudio library and keeps it alive while any thread uses it.</summary>
    /// <remarks>
    /// Every native call borrows the pointer. Disposal, from any thread or from the finalizer, forbids new borrows and
    /// releases the object when the last borrow ends, so it never races with a call that is still running.
    /// </remarks>
    internal abstract class OHAudioHandle : SafeHandle
    {
        /// <summary>Takes ownership of an object.</summary>
        /// <param name="pointer">The pointer that the library returned.</param>
        protected OHAudioHandle(IntPtr pointer) : base(IntPtr.Zero, true)
        {
            SetHandle(pointer);
        }

        /// <inheritdoc/>
        public sealed override bool IsInvalid => handle == IntPtr.Zero;

        /// <summary>Keeps the object alive for a native call.</summary>
        /// <returns>The scope that holds the pointer; dispose it after the call.</returns>
        /// <exception cref="ObjectDisposedException">The object has been released.</exception>
        internal OHAudioHandleScope Borrow()
        {
            return new OHAudioHandleScope(this);
        }
    }
}
#endif
