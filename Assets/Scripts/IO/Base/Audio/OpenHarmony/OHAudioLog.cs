#if UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.Diagnostics;
using System;
using System.Text;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Moves the messages that the MajAudio library queues into the game's log.</summary>
    internal static class OHAudioLog
    {
        /// <summary>The tag of every message.</summary>
        internal const string Tag = "Audio";

        /// <summary>The prefix that separates this backend from the others.</summary>
        internal const string Prefix = "[MajAudio] ";

        /// <summary>The longest message that is not cut, in bytes including the terminator.</summary>
        private const int MaximumMessageBytes = 1024;

        /// <summary>Logs every queued message. Allocates nothing when none is queued, so it can run every frame.</summary>
        internal static unsafe void Drain()
        {
            var text = stackalloc byte[MaximumMessageBytes];
            var level = OHAudioLogLevel.Debug;
            int length;
            while ((length = OHAudioNative.ReadLog(&level, text, MaximumMessageBytes)) > 0)
            {
                Write(level, Prefix + Encoding.UTF8.GetString(text, Math.Min(length, MaximumMessageBytes - 1)));
            }
        }

        /// <summary>Logs a failed command that playback goes on without, and what the library says about it.</summary>
        /// <param name="result">The result of the command; a success is ignored.</param>
        /// <param name="operation">The name of the command.</param>
        /// <remarks>
        /// A closed engine and an operation that a download cannot perform are normal states, which callers may meet every
        /// frame, so they are not reported.
        /// </remarks>
        internal static void ReportFailure(OHAudioResult result, string operation)
        {
            var isNormal = result is OHAudioResult.Unavailable or OHAudioResult.NotSupported;
            if (result >= OHAudioResult.Ok || isNormal)
            {
                return;
            }
            Drain();
            if (result == OHAudioResult.Busy)
            {
                MajDebug.LogError(Tag, $"{Prefix}{operation} was lost, because the command queue stayed full");
                return;
            }
            MajDebug.LogWarning(Tag, $"{Prefix}{operation} failed: {result}");
        }

        /// <summary>Logs one message at the level the library gave it.</summary>
        /// <param name="level">The severity.</param>
        /// <param name="message">The prefixed text.</param>
        private static void Write(OHAudioLogLevel level, string message)
        {
            switch (level)
            {
                case OHAudioLogLevel.Debug:
                    MajDebug.LogDebug(Tag, message);
                    break;
                case OHAudioLogLevel.Info:
                    MajDebug.LogInfo(Tag, message);
                    break;
                case OHAudioLogLevel.Warning:
                    MajDebug.LogWarning(Tag, message);
                    break;
                default:
                    MajDebug.LogError(Tag, message);
                    break;
            }
        }
    }
}
#endif
