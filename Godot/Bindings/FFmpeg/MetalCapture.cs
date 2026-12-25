#nullable enable
using FFmpeg.AutoGen;
using System;
using System.Threading;

namespace MajdataPlay.FFmpeg.Internal
{
    /// <summary>Stands in for the camera capture that MajFFmpeg schedules through Unity's Metal render events.</summary>
    /// <remarks>Godot recordings never request Metal input, so the encoder only receives CPU frames and no ticket exists.</remarks>
    internal static unsafe class MetalCapture
    {
        /// <summary>Rejects a surface wait.</summary>
        /// <param name="ticket">Unused reservation.</param>
        /// <param name="token">Unused cancellation.</param>
        /// <returns>This method does not return.</returns>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        internal static bool WaitForGpu(IntPtr ticket, CancellationToken token)
        {
            throw new NotSupportedException("Metal reservations require Unity's render events.");
        }

        /// <summary>Rejects a surface copy.</summary>
        /// <param name="ticket">Unused reservation.</param>
        /// <param name="width">Unused frame width.</param>
        /// <param name="height">Unused frame height.</param>
        /// <param name="destination">Unused encoder frame.</param>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        internal static void CopyTo(IntPtr ticket, int width, int height, AVFrame* destination)
        {
            throw new NotSupportedException("Metal reservations require Unity's render events.");
        }

        /// <summary>Accepts the release of a reservation that was never created.</summary>
        /// <param name="ticket">Unused reservation.</param>
        internal static void Release(IntPtr ticket)
        {
        }
    }
}
