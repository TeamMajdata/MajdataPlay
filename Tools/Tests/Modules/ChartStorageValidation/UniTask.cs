#nullable enable
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Cysharp.Threading.Tasks
{
    /// <summary>Adapts the storage task signatures to the shared standalone async builder.</summary>
    [AsyncMethodBuilder(typeof(UniTaskMethodBuilder))]
    public readonly struct UniTask
    {
        /// <summary>Holds the favorite write observer until its continuation finishes.</summary>
        private readonly Task _task;

        /// <summary>Wraps the task produced by the builder.</summary>
        /// <param name="task">The asynchronous operation.</param>
        internal UniTask(Task task)
        {
            _task = task;
        }

        /// <summary>Completes immediately because this console process has no Unity main thread.</summary>
        /// <returns>A completed task.</returns>
        public static Task SwitchToThreadPool()
        {
            return Task.CompletedTask;
        }

        /// <summary>Observes the production write observer synchronously in this test process.</summary>
        public void Forget()
        {
            _task.GetAwaiter().GetResult();
        }
    }
}
