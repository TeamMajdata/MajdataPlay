#nullable enable
#if GODOT_IOS
using MajdataPlay.Import;
using System;
using System.Runtime.InteropServices;

namespace MajdataPlay.GodotPlayer.Platform.IOS
{
    /// <summary>Connects the app delegate's temporary copies to the shared chart importer.</summary>
    internal static class ChartInbox
    {
        /// <summary>Time until the next check for documents opened while playing.</summary>
        private static double s_remaining;

        /// <summary>Removes the oldest pending path from the iOS queue.</summary>
        /// <returns>A malloc-owned UTF-8 path or a null pointer when the queue is empty.</returns>
        [DllImport("__Internal", EntryPoint = "majdata_take_chart", CallingConvention = CallingConvention.Cdecl)]
        private static extern nint Take();

        /// <summary>Checks for new files without crossing the native boundary on every frame.</summary>
        /// <param name="delta">Seconds since the previous Godot frame.</param>
        internal static void Poll(double delta)
        {
            s_remaining -= delta;
            if (s_remaining <= 0)
            {
                s_remaining = 0.5;
                Drain();
            }
        }

        /// <summary>Queues available copies before the initial scan or after an open-in request.</summary>
        internal static unsafe void Drain()
        {
            for (var pointer = Take(); pointer != 0; pointer = Take())
            {
                try
                {
                    if (Marshal.PtrToStringUTF8(pointer) is { } path)
                    {
                        ChartImporter.AddInboxCopy(path);
                    }
                }
                catch (Exception error)
                {
                    Diagnostics.MajDebug.LogException(error);
                }
                finally
                {
                    NativeMemory.Free((void*)pointer);
                }
            }
        }
    }
}
#endif
