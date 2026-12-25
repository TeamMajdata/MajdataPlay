#nullable enable
using MajdataPlay.GodotPlayer;
using MajdataPlay.Tests;
using Nito.AsyncEx;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using NUnit.Framework.Internal.Commands;
using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;

namespace UnityEngine.TestTools
{
    /// <summary>Drives the fixture iterator on the current thread and propagates every awaited assertion to NUnit.</summary>
    internal sealed class CoroutineCommand : DelegatingTestCommand
    {
        /// <summary>Wraps the method within the normal NUnit lifecycle.</summary>
        /// <param name="command">The command for a parameterless Unity coroutine test.</param>
        internal CoroutineCommand(TestCommand command) : base(command)
        {
        }

        /// <summary>Waits for the original asynchronous assertions and device polling iterators.</summary>
        /// <param name="iterator">The coroutine or a nested wait provided by the fixture.</param>
        /// <returns>Completion of the iterator and its nested asynchronous operations.</returns>
        /// <exception cref="NotSupportedException">The coroutine yielded a Unity player loop operation.</exception>
        private static async Task CompleteAsync(IEnumerator iterator)
        {
            try
            {
                while (iterator.MoveNext())
                {
                    switch (iterator.Current)
                    {
                        case Task step:
                            await step;
                            break;
                        case IEnumerator child:
                            await CompleteAsync(child);
                            break;
                        case null:
                            // The device fixtures wait on their own monotonic deadline while a worker runs.
                            await Task.Delay(1);
                            break;
                        default:
                            throw new NotSupportedException("The test needs a Unity player loop.");
                    }
                }
            }
            finally
            {
                (iterator as IDisposable)?.Dispose();
            }
        }

        /// <inheritdoc/>
        public override TestResult Execute(TestExecutionContext context)
        {
            AsyncContext.Run(async () =>
            {
                TestTasks.MainThread = SynchronizationContext.Current!;
                var original = PlayerSession.MainThread;
                PrivateMember.SetStaticProperty(typeof(PlayerSession), nameof(PlayerSession.MainThread), TestTasks.MainThread);
                try
                {
                    var iterator = (IEnumerator)Test.Method!.Invoke(context.TestObject, Test.Arguments)!;
                    await CompleteAsync(iterator);
                }
                finally
                {
                    PrivateMember.SetStaticProperty(typeof(PlayerSession), nameof(PlayerSession.MainThread), original);
                }
            });
            context.CurrentResult.SetResult(ResultState.Success);
            return context.CurrentResult;
        }
    }
}
