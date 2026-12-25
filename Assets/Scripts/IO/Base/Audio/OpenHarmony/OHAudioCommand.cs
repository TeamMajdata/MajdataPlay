#if UNITY_OPENHARMONY || UNITY_EDITOR
using System;
using System.Threading;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Hands commands to the audio thread and waits while its queue is full, so that no start or pause gets lost.</summary>
    internal static class OHAudioCommand
    {
        /// <summary>The number of milliseconds to wait for space in the queue.</summary>
        /// <remarks>
        /// A callback empties the queue every few milliseconds. When the device has stopped calling, the library does it itself
        /// after 100 ms, so a queue that is full for longer will not recover.
        /// </remarks>
        private const int MaximumWaits = 200;

        /// <summary>Submits a command, again while the queue is full. Allocates nothing when the delegate is static.</summary>
        /// <typeparam name="T">The type of the argument.</typeparam>
        /// <param name="target">The object that receives the command, borrowed by the caller.</param>
        /// <param name="argument">The argument of the command.</param>
        /// <param name="command">The library function.</param>
        /// <returns>The result of the last attempt; busy when the command was lost.</returns>
        internal static OHAudioResult Submit<T>(IntPtr target, T argument, Func<IntPtr, T, OHAudioResult> command)
        {
            var result = command(target, argument);
            for (var waits = 0; result == OHAudioResult.Busy && waits < MaximumWaits; waits++)
            {
                Thread.Sleep(1);
                result = command(target, argument);
            }
            return result;
        }
    }
}
#endif
