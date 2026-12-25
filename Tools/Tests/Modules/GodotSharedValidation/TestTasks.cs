#nullable enable
using Cysharp.Threading.Tasks;
using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;

namespace UnityEngine.TestTools
{
    /// <summary>Supplies the Unity-only scheduling calls used by asynchronous storage tests to UniTask.NetCore.</summary>
    internal static class TestTasks
    {
        /// <summary>Gets or sets the active test context on the Godot thread.</summary>
        internal static SynchronizationContext MainThread { get; set; } = null!;

        /// <summary>Awaits the .NET yield operation used by the original task registration tests.</summary>
        /// <param name="operation">The yield operation queued on the test synchronization context.</param>
        /// <returns>A UniTask with the same completion as the yield.</returns>
        internal static async UniTask ToUniTask(this UniTask.YieldAwaitable operation)
        {
            await operation;
        }

        extension(UniTask)
        {
            /// <summary>Exposes the original asynchronous body to the NUnit iterator command.</summary>
            /// <param name="factory">Factory supplied by the original coroutine test.</param>
            /// <returns>An iterator yielding the task whose completion carries the assertions.</returns>
            public static IEnumerator ToCoroutine(Func<UniTask> factory)
            {
                yield return factory().AsTask();
            }

            /// <summary>Resumes the test on its owning thread after worker I/O.</summary>
            /// <returns>A UniTask context switch.</returns>
            public static SwitchToSynchronizationContextAwaitable SwitchToMainThread()
            {
                return UniTask.SwitchToSynchronizationContext(MainThread);
            }

            /// <summary>Dispatches the source's synchronous scan on a pool thread.</summary>
            /// <param name="work">Blocking scan invoked by the test.</param>
            /// <returns>The actual worker operation.</returns>
            public static Task RunOnThreadPool(Action work)
            {
                return Task.Run(work);
            }
        }
    }
}
