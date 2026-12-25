#if !UNITY_OPENHARMONY || UNITY_EDITOR
#nullable enable
using System;

namespace MajdataPlay.Recording.Android
{
    /// <summary>Reports the latched AVIO write error observed by both the probe and the close operation.</summary>
    internal sealed class SurfaceOutputException : System.IO.IOException
    {
        /// <summary>Creates an output failure for this Surface session.</summary>
        /// <param name="cause">Managed storage error, if the write or seek callback supplied one.</param>
        internal SurfaceOutputException(Exception? cause = null)
            : base($"Writing the hardware video stream failed (native result {AndroidCapturePolicy.SurfaceOutputIo}).", cause)
        {
        }
    }
}
#endif
