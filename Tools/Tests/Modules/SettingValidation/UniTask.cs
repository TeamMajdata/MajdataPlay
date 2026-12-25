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
}
