#nullable enable
using Godot;
using MajdataPlay.Diagnostics;
using System;
using System.Text;
using UnityEngine;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Forwards Godot's errors to MajDebug, as Application.logMessageReceivedThreaded does in Unity.</summary>
    /// <remarks>
    /// Godot calls a logger from the thread that raised the error. The source queue accepts any thread, and it marks these
    /// entries as already printed, so writing them never raises another engine message.
    /// </remarks>
    internal sealed partial class EngineLogger : Logger
    {
        /// <summary>Set while this thread forwards an error, so that a failure of the forwarding cannot call it again.</summary>
        [ThreadStatic]
        private static bool s_isForwarding;

        /// <summary>The registered logger, or null when it is not installed.</summary>
        private static EngineLogger? s_instance;

        /// <summary>Starts forwarding engine errors. Further calls have no effect.</summary>
        internal static void Install()
        {
            if (s_instance != null)
            {
                return;
            }
            s_instance = new EngineLogger();
            OS.AddLogger(s_instance);
        }

        /// <summary>Stops forwarding before the log queue loses its writer.</summary>
        internal static void Uninstall()
        {
            if (s_instance == null)
            {
                return;
            }
            OS.RemoveLogger(s_instance);
            s_instance.Dispose();
            s_instance = null;
        }

        /// <inheritdoc/>
        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify,
            int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if (s_isForwarding)
            {
                return;
            }
            s_isForwarding = true;
            try
            {
                var type = (ErrorType)errorType == ErrorType.Warning ? LogType.Warning : LogType.Error;
                var message = string.IsNullOrEmpty(rationale) ? code : rationale;
                MajDebug.OnEngineMessageReceived(message, FormatLocation(function, file, line, scriptBacktraces), type);
            }
            catch (Exception error)
            {
                // An exception must not cross into the engine code that raised the error.
                MajDebug.LogException(nameof(EngineLogger), error);
            }
            finally
            {
                s_isForwarding = false;
            }
        }

        /// <summary>Writes the reported location and the script frames below it.</summary>
        /// <param name="function">The function that reported the error.</param>
        /// <param name="file">The source file of that function.</param>
        /// <param name="line">The line inside the file.</param>
        /// <param name="backtraces">The frames of each script language, which hold no variable values.</param>
        /// <returns>One line for each frame.</returns>
        private static string FormatLocation(string function, string file, int line, Godot.Collections.Array<ScriptBacktrace> backtraces)
        {
            var builder = new StringBuilder();
            builder.Append($"   at {function} ({file}:{line})");
            foreach (var backtrace in backtraces)
            {
                for (var i = 0; i < backtrace.GetFrameCount(); i++)
                {
                    builder.AppendLine();
                    builder.Append($"   at {backtrace.GetFrameFunction(i)} ({backtrace.GetFrameFile(i)}:{backtrace.GetFrameLine(i)})");
                }
            }
            return builder.ToString();
        }
    }
}
