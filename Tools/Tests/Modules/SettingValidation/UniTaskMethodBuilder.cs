using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

#nullable enable
namespace Cysharp.Threading.Tasks
{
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
