#nullable enable
#if (UNITY_ANDROID || GODOT_ANDROID) && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;

namespace MajdataPlay.IO.Android
{
    /// <summary>Owns an Android BASS device tap and a bounded queue of original mixer blocks.</summary>
    /// <remarks>The recorder gate serializes all callers. The mixer uses neither that gate nor managed code.</remarks>
    internal sealed class AndroidBassCapture : IDisposable
    {
        /// <summary>Native library linked to the same Android BASS library as the game.</summary>
        private const string Library = "MajBassCapture";
        /// <summary>Owns the native probe and queue until the callback has been removed.</summary>
        private IntPtr _tap;

        /// <summary>Allocates the queue and starts the silent device latency probe.</summary>
        /// <param name="channel">Device output stream owned by the audio manager.</param>
        /// <param name="rate">Sample rate in hertz.</param>
        /// <param name="frameBytes">Number of bytes in a complete source frame.</param>
        /// <param name="frames">Queue capacity requested in source frames.</param>
        /// <exception cref="InvalidOperationException">The queue or the probe could not be created.</exception>
        internal AndroidBassCapture(int channel, int rate, int frameBytes, int frames)
        {
            _tap = MajBassOpen(channel, rate, frameBytes, frames);
            if (_tap == IntPtr.Zero)
            {
                throw new InvalidOperationException("Could not create the Android BASS output tap.");
            }
        }

        /// <summary>Gets source frames dropped by the native queue since the most recent start.</summary>
        internal long DroppedFrames => MajBassDropped(_tap);

        /// <summary>Starts sampling the output and latency on the same device callback.</summary>
        /// <exception cref="InvalidOperationException">BASS did not accept the recording DSP.</exception>
        internal void Start()
        {
            if (MajBassStart(_tap) == 0)
            {
                throw new InvalidOperationException("Could not attach the Android BASS recording DSP.");
            }
        }

        /// <summary>Stops new blocks while leaving queued samples available for the final drain.</summary>
        /// <exception cref="InvalidOperationException">BASS could not detach the recording DSP.</exception>
        internal void Stop()
        {
            if (MajBassStop(_tap) == 0)
            {
                throw new InvalidOperationException("Could not detach the Android BASS recording DSP.");
            }
        }

        /// <summary>Borrows the front sample block until the corresponding call to <see cref="Release"/>.</summary>
        /// <param name="data">Pointer to consecutive interleaved samples.</param>
        /// <param name="bytes">Source byte count.</param>
        /// <param name="time">Callback time in seconds since the tap started.</param>
        /// <param name="latency">Output latency of this block in seconds, or a negative value if unavailable.</param>
        /// <returns>True when a complete block is available.</returns>
        /// <exception cref="InvalidOperationException">The output device removed the active DSP.</exception>
        internal bool TryBorrow(out IntPtr data, out int bytes, out double time, out double latency)
        {
            data = MajBassFront(_tap, out bytes, out time, out latency);
            if (bytes < 0)
            {
                throw new InvalidOperationException("The BASS device removed its recording DSP.");
            }
            return data != IntPtr.Zero;
        }

        /// <summary>Checks whether subsequent callbacks caught up after a late block.</summary>
        /// <param name="deadline">Latest acceptable elapsed time for the head block in seconds.</param>
        /// <returns>The head time estimated from up to three more blocks, or a negative value while pending.</returns>
        internal double ConfirmTime(double deadline)
        {
            return MajBassConfirmTime(_tap, deadline);
        }

        /// <summary>Returns the borrowed samples to the mixer after the recorder has copied them.</summary>
        internal void Release()
        {
            MajBassPop(_tap);
        }

        /// <summary>Detaches the DSP before freeing any memory visible to the mixer.</summary>
        /// <exception cref="InvalidOperationException">BASS could not release the recording DSP.</exception>
        public void Dispose()
        {
            if (_tap != IntPtr.Zero && MajBassClose(_tap) == 0)
            {
                throw new InvalidOperationException("Could not release the Android BASS recording DSP.");
            }
            _tap = IntPtr.Zero;
        }

        /// <summary>Allocates one native queue and probe.</summary>
        /// <param name="channel">Device stream handle.</param>
        /// <param name="rate">Device sample rate.</param>
        /// <param name="frameBytes">Interleaved byte width.</param>
        /// <param name="frames">Requested storage in frames.</param>
        /// <returns>An owned tap or zero on setup failure.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr MajBassOpen(int channel, int rate, int frameBytes, int frames);

        /// <summary>Resets the queue and attaches the native DSP.</summary>
        /// <param name="tap">Live tap handle.</param>
        /// <returns>One on success, zero on failure.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int MajBassStart(IntPtr tap);

        /// <summary>Detaches the native DSP.</summary>
        /// <param name="tap">Live tap handle.</param>
        /// <returns>One on success, zero on failure.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int MajBassStop(IntPtr tap);

        /// <summary>Reads the queue overflow counter.</summary>
        /// <param name="tap">Live tap handle.</param>
        /// <returns>The number of dropped source frames.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern uint MajBassDropped(IntPtr tap);

        /// <summary>Peeks at one device block without waiting for the producer.</summary>
        /// <param name="tap">Live tap handle.</param>
        /// <param name="bytes">Source byte count, or a negative value on device loss.</param>
        /// <param name="time">Elapsed callback time in seconds.</param>
        /// <param name="latency">Device latency in seconds.</param>
        /// <returns>A borrowed pointer or zero when empty.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr MajBassFront(IntPtr tap, out int bytes, out double time, out double latency);

        /// <summary>Looks ahead without consuming the current block or waiting on the mixer.</summary>
        /// <param name="tap">Live tap handle with a borrowed head.</param>
        /// <param name="deadline">Head time in seconds beyond which the output may have stalled.</param>
        /// <returns>The earliest projected head time, or a negative value to try again later.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern double MajBassConfirmTime(IntPtr tap, double deadline);

        /// <summary>Consumes the current block.</summary>
        /// <param name="tap">Live tap handle with a borrowed block.</param>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern void MajBassPop(IntPtr tap);

        /// <summary>Frees the native probe and queue once the mixer no longer owns them.</summary>
        /// <param name="tap">Live tap handle.</param>
        /// <returns>One on success, zero if the DSP could not be released.</returns>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int MajBassClose(IntPtr tap);
    }
}
#endif
