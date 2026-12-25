#nullable enable
using Godot;
using System;
using System.Threading;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Counts the engine errors that contain a given message.</summary>
    internal sealed partial class ErrorCounter : Logger
    {
        /// <summary>The text of the observed error.</summary>
        private readonly string _message;

        /// <summary>The number of matching errors.</summary>
        private int _count;

        /// <summary>Gets the number of matching errors reported so far.</summary>
        internal int Count => Volatile.Read(ref _count);

        /// <summary>Selects the error to observe.</summary>
        /// <param name="message">A part of the message or its rationale.</param>
        internal ErrorCounter(string message)
        {
            _message = message;
        }

        /// <inheritdoc/>
        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify,
            int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if (code.Contains(_message, StringComparison.Ordinal) || rationale.Contains(_message, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _count);
            }
        }
    }
}
