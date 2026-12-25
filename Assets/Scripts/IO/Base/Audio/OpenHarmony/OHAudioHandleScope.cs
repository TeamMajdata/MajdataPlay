#if UNITY_OPENHARMONY || UNITY_EDITOR
using System;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Keeps an <see cref="OHAudioHandle"/> alive for the duration of a native call.</summary>
    internal readonly struct OHAudioHandleScope : IDisposable
    {
        /// <summary>The borrowed handle.</summary>
        private readonly OHAudioHandle _handle;

        /// <summary>Borrows a handle.</summary>
        /// <param name="handle">The handle to keep alive.</param>
        /// <exception cref="ObjectDisposedException">The object has been released.</exception>
        internal OHAudioHandleScope(OHAudioHandle handle)
        {
            var isBorrowed = false;
            handle.DangerousAddRef(ref isBorrowed);
            _handle = handle;
            Pointer = handle.DangerousGetHandle();
        }

        /// <summary>Gets the pointer to pass to the library.</summary>
        internal IntPtr Pointer { get; }

        /// <summary>Ends the borrow and releases the object when it was disposed in the meantime.</summary>
        public void Dispose()
        {
            _handle.DangerousRelease();
        }
    }
}
#endif
