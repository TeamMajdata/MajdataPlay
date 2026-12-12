#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Cysharp.Threading.Tasks
{
    /// <summary>Adapts completed framework tasks to the production async signature without simulating Unity frames.</summary>
    [AsyncMethodBuilder(typeof(UniTaskMethodBuilder))]
    public readonly struct UniTask
    {
        /// <summary>Stores the completed or cancelled operation represented by this test adapter.</summary>
        private readonly Task? _task;

        /// <summary>Wraps a framework task returned by the test async builder.</summary>
        /// <param name="task">The operation to expose to production callers.</param>
        internal UniTask(Task task)
        {
            _task = task;
        }

        /// <summary>Returns an already completed thread-switch task for these sequential storage cases.</summary>
        /// <param name="cancellationToken">Cancels the no-op thread-switch boundary.</param>
        /// <returns>A completed task.</returns>
        public static Task SwitchToThreadPool(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        /// <summary>Completes a frame delay immediately while respecting an already cancelled token.</summary>
        /// <param name="frames">The production delay length; frame advancement is outside this harness.</param>
        /// <param name="cancellationToken">The cancellation state supplied by production initialization.</param>
        /// <returns>A completed or cancelled operation.</returns>
        public static UniTask DelayFrame(int frames, CancellationToken cancellationToken = default)
        {
            return new UniTask(cancellationToken.IsCancellationRequested
                ? Task.FromCanceled(cancellationToken) : Task.CompletedTask);
        }

        /// <summary>Exposes the framework awaiter to production async methods.</summary>
        /// <returns>The awaiter for this operation, or a completed default operation.</returns>
        public TaskAwaiter GetAwaiter()
        {
            return (_task ?? Task.CompletedTask).GetAwaiter();
        }

        /// <summary>Observes test failures while treating lifecycle cancellation as normal completion.</summary>
        public void Forget()
        {
            var task = _task ?? Task.CompletedTask;
            if (!task.IsCanceled)
            {
                task.GetAwaiter().GetResult();
            }
        }
    }

    /// <summary>Forwards the production task-like method signature to the framework async builder.</summary>
    public struct UniTaskMethodBuilder
    {
        /// <summary>Runs the actual C# state machine for this standalone adapter.</summary>
        private AsyncTaskMethodBuilder _builder;

        /// <summary>Creates a framework-backed builder.</summary>
        /// <returns>A builder ready to start its async state machine.</returns>
        public static UniTaskMethodBuilder Create()
        {
            return new UniTaskMethodBuilder { _builder = AsyncTaskMethodBuilder.Create() };
        }

        /// <summary>Gets the operation returned to the production caller.</summary>
        public UniTask Task => new UniTask(_builder.Task);

        /// <summary>Starts the generated state machine.</summary>
        /// <typeparam name="T">The compiler-generated state machine type.</typeparam>
        /// <param name="state">The state machine to start.</param>
        public void Start<T>(ref T state) where T : IAsyncStateMachine
        {
            _builder.Start(ref state);
        }

        /// <summary>Associates the generated state machine with the framework builder.</summary>
        /// <param name="state">The state machine being associated.</param>
        public void SetStateMachine(IAsyncStateMachine state)
        {
            _builder.SetStateMachine(state);
        }

        /// <summary>Completes the operation successfully.</summary>
        public void SetResult()
        {
            _builder.SetResult();
        }

        /// <summary>Records a failure for the caller's Forget observation.</summary>
        /// <param name="error">The exception raised by production initialization.</param>
        public void SetException(Exception error)
        {
            _builder.SetException(error);
        }

        /// <summary>Schedules a safe awaiter continuation through the framework builder.</summary>
        /// <typeparam name="TA">The awaiter type.</typeparam>
        /// <typeparam name="TS">The state machine type.</typeparam>
        /// <param name="awaiter">The operation being awaited.</param>
        /// <param name="state">The state machine to continue.</param>
        public void AwaitOnCompleted<TA, TS>(ref TA awaiter, ref TS state)
            where TA : INotifyCompletion where TS : IAsyncStateMachine
        {
            _builder.AwaitOnCompleted(ref awaiter, ref state);
        }

        /// <summary>Schedules a critical awaiter continuation through the framework builder.</summary>
        /// <typeparam name="TA">The awaiter type.</typeparam>
        /// <typeparam name="TS">The state machine type.</typeparam>
        /// <param name="awaiter">The operation being awaited.</param>
        /// <param name="state">The state machine to continue.</param>
        public void AwaitUnsafeOnCompleted<TA, TS>(ref TA awaiter, ref TS state)
            where TA : ICriticalNotifyCompletion where TS : IAsyncStateMachine
        {
            _builder.AwaitUnsafeOnCompleted(ref awaiter, ref state);
        }
    }
}
