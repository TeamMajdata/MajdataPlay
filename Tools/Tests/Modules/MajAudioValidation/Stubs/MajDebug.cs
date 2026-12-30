using System;
using System.Collections.Concurrent;
using System.Linq;

namespace MajdataPlay.Diagnostics
{
    /// <summary>Test double for the game's logger that keeps the messages, so checks can look for them.</summary>
    internal static class MajDebug
    {
        /// <summary>The messages since the last <see cref="Clear"/>, each as its level, tag and text.</summary>
        private static readonly ConcurrentQueue<string> s_messages = new ConcurrentQueue<string>();

        /// <summary>Gets a copy of the messages since the last <see cref="Clear"/>.</summary>
        internal static string[] Messages => s_messages.ToArray();

        /// <summary>Counts the messages that contain a text.</summary>
        /// <param name="text">The text to look for.</param>
        /// <returns>The number of messages.</returns>
        internal static int Count(string text)
        {
            return s_messages.Count(message => message.Contains(text, StringComparison.Ordinal));
        }

        /// <summary>Forgets every message.</summary>
        internal static void Clear()
        {
            s_messages.Clear();
        }

        /// <summary>Keeps a debug message.</summary>
        /// <param name="tag">The log category.</param>
        /// <param name="message">The text.</param>
        internal static void LogDebug(string tag, string message)
        {
            s_messages.Enqueue($"Debug {tag}: {message}");
        }

        /// <summary>Keeps an informational message.</summary>
        /// <param name="tag">The log category.</param>
        /// <param name="message">The text.</param>
        internal static void LogInfo(string tag, string message)
        {
            s_messages.Enqueue($"Info {tag}: {message}");
        }

        /// <summary>Keeps a warning.</summary>
        /// <param name="tag">The log category.</param>
        /// <param name="message">The text.</param>
        internal static void LogWarning(string tag, string message)
        {
            s_messages.Enqueue($"Warning {tag}: {message}");
        }

        /// <summary>Keeps an error.</summary>
        /// <param name="tag">The log category.</param>
        /// <param name="message">The text.</param>
        internal static void LogError(string tag, string message)
        {
            s_messages.Enqueue($"Error {tag}: {message}");
        }
    }
}
