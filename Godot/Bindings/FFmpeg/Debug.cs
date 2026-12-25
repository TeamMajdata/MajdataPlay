#nullable enable
global using HideInCallstack = System.Diagnostics.StackTraceHiddenAttribute;
using System;

namespace UnityEngine
{
    /// <summary>Adapts the Unity logger entry points used by MajDebug and MajFFmpeg.</summary>
    internal sealed class Debug
    {
        /// <summary>The fallback sink used until the MajDebug host has been installed.</summary>
        internal static Debug unityLogger { get; } = new();

        /// <summary>Writes the first diagnostic line to the process console. The complete trace stays in MajDebug.</summary>
        /// <param name="type">Severity assigned by the original writer.</param>
        /// <param name="message">Formatted log entry.</param>
        internal void Log(LogType type, string message)
        {
            var end = message.IndexOf('\n');
            var target = type == LogType.Error ? Console.Error : Console.Out;
            target.WriteLine(end < 0 ? message.AsSpan() : message.AsSpan(0, end).TrimEnd());
        }

        /// <summary>Writes tagged diagnostics during native library initialization.</summary>
        /// <param name="type">Severity assigned by the original writer.</param>
        /// <param name="tag">Origin of the message.</param>
        /// <param name="message">Diagnostic emitted before the host sink is available.</param>
        internal void Log(LogType type, string tag, string message)
        {
            Log(type, $"[{tag}] {message}");
        }
    }
}
