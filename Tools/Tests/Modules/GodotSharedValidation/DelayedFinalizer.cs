#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Occupies the finalizer thread, as a busy machine can.</summary>
    internal sealed class DelayedFinalizer
    {
        /// <summary>Signals that the finalizer thread is occupied.</summary>
        private static readonly ManualResetEventSlim s_started = new();

        /// <summary>Lets the finalizer thread continue.</summary>
        private static readonly ManualResetEventSlim s_released = new(true);

        /// <summary>Occupies the finalizer thread until the test releases it.</summary>
        ~DelayedFinalizer()
        {
            s_started.Set();
            s_released.Wait();
        }

        /// <summary>Waits until the finalizer thread is occupied.</summary>
        internal static void Block()
        {
            s_started.Reset();
            s_released.Reset();
            Create();
            GC.Collect();
            s_started.Wait();
        }

        /// <summary>Lets the finalizer thread continue.</summary>
        internal static void Release()
        {
            s_released.Set();
        }

        /// <summary>Lets the finalizer thread continue while the caller waits for it.</summary>
        /// <param name="delay">The time before the release.</param>
        internal static void ReleaseAfter(TimeSpan delay)
        {
            var thread = new Thread(() =>
            {
                Thread.Sleep(delay);
                Release();
            });
            thread.IsBackground = true;
            thread.Start();
        }

        /// <summary>Creates an instance that becomes unreachable at once.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Create()
        {
            _ = new DelayedFinalizer();
        }
    }
}
